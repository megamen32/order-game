"""Local Streamable HTTP player adapter for the Order room service.

No public deployment entry point is provided. A host must pass the *same* Rooms
instance used by its regular HTTP room service; owner grants are issued there.
"""
from collections import deque
from dataclasses import dataclass, field
from secrets import token_urlsafe
from threading import RLock
from time import monotonic
from weakref import WeakKeyDictionary

from mcp.server.fastmcp import Context, FastMCP
from mcp.server.transport_security import TransportSecuritySettings

from server import (CREATORS, KINDS, MODIFIERS, MAX_BODY, MCP_GRANT_TTL_SECONDS,
                    PROTOCOL, ROOM_RE, TURN_SECONDS, Rooms)

MAX_SESSIONS = 32
SESSION_IDLE_SECONDS = 120
SESSION_MAX_AGE_SECONDS = 30 * 60
MAX_REQUESTS = 30
REQUEST_WINDOW_SECONDS = 10


@dataclass
class _Player:
    created: float
    touched: float
    requests: deque = field(default_factory=deque)
    challenge: str = field(default_factory=lambda: token_urlsafe(32))
    room_code: str = ''
    token: str = ''
    side: int = 0


class _Players:
    """One private seat per SDK session; tokens never leave this boundary."""
    def __init__(self, rooms: Rooms, clock=monotonic):
        self.rooms = rooms
        self.clock = clock
        self.lock = RLock()
        # When the SDK closes a session its seat credentials become unreachable.
        self.sessions = WeakKeyDictionary()

    def _player(self, session):
        now = self.clock()
        player = self.sessions.get(session)
        if player is None:
            if len(self.sessions) >= MAX_SESSIONS:
                raise ValueError('player session capacity reached')
            player = _Player(now, now)
            self.sessions[session] = player
        if now - player.created >= SESSION_MAX_AGE_SECONDS or now - player.touched >= SESSION_IDLE_SECONDS:
            player.token = ''
            raise ValueError('player session expired; reconnect')
        while player.requests and now - player.requests[0] >= REQUEST_WINDOW_SECONDS:
            player.requests.popleft()
        if len(player.requests) >= MAX_REQUESTS:
            raise ValueError('player request rate exceeded')
        player.requests.append(now)
        player.touched = now
        return player

    def list_rooms(self, session, version):
        with self.lock:
            self._player(session)
            return {'rooms': self.rooms.list_open(version)}

    def rules(self, session):
        with self.lock:
            self._player(session)
            return {
                'protocol': PROTOCOL,
                'planningSeconds': TURN_SECONDS,
                'ownerGrantSeconds': MCP_GRANT_TTL_SECONDS,
                'cardKinds': sorted(KINDS),
                'cardModifiers': sorted(MODIFIERS),
                'scenarioVersion': 1,
                'maxRows': 8,
                'maxCardsPerRow': 64,
                'maxCardsTotal': 128,
                'creatorKinds': sorted(CREATORS),
                'maxFunctionNodes': 48,
                'maxAbsScalar': 100000,
                'maxScenarioBytes': MAX_BODY - 4096,
                'scenario': 'JSON string with engineVersion, physicsVersion, tick=0 and rows. '
                            'Each row identity is [your side, contiguous slot starting at 0], max 8 rows. '
                            'A nonempty row begins with exactly one creator. Cards are validated by the room service.',
                'resultAuthority': 'The server validates and reveals the common transcript, not Unity physics.',
            }

    def join_challenge(self, session):
        with self.lock:
            player = self._player(session)
            if player.room_code:
                raise ValueError('this session already owns one room seat')
            return {'sessionChallenge': player.challenge, 'side': 1,
                    'ownerGrantSeconds': MCP_GRANT_TTL_SECONDS}

    def join(self, session, room_code, consent_grant, version):
        with self.lock:
            player = self._player(session)
            if player.room_code:
                raise ValueError('this session already owns one room seat')
            if not ROOM_RE.fullmatch(room_code) or not 1 <= len(consent_grant) <= 256:
                raise ValueError('invalid join request')
            # The ordinary room host issues and consumes the grant through
            # server-owned authenticated state; no MCP caller can self-attest.
            joined = self.rooms.join_mcp(room_code, version, consent_grant, player.challenge)
            player.room_code, player.token, player.side = room_code, joined['token'], joined['side']
            return {'side': player.side, 'state': joined['state']}

    def _seat(self, session):
        player = self._player(session)
        if not player.token:
            raise ValueError('join a room with owner consent first')
        return player

    def get_match(self, session):
        with self.lock:
            player = self._seat(session)
            return {'side': player.side, 'state': self.rooms.get(player.room_code, player.token)}

    def submit(self, session, revision, scenario):
        with self.lock:
            player = self._seat(session)
            state = self.rooms.submit(player.room_code, player.token, {'revision': revision, 'scenario': scenario})
            return {'side': player.side, 'state': state}

    def result(self, session):
        state = self.get_match(session)['state']
        return {'status': state['status'], 'transcriptHash': state['transcriptHash'],
                'resultState': state['resultState'], 'result': state['result'], 'serverAuthoritative': False}


def create_player_mcp(rooms: Rooms) -> FastMCP:
    """Build a local-only, stateful SDK Streamable HTTP application.

    A join requires a room-host-issued, one-time grant for the exact SDK
    session challenge. This source adapter does not provide production ingress
    or a WebGL confirmation UI.
    """
    players = _Players(rooms)
    mcp = FastMCP(
        'order-player',
        instructions='Play one ordinary room seat with a room-bound owner consent grant. No admin tools.',
        host='127.0.0.1', streamable_http_path='/mcp', json_response=True,
        stateless_http=False, max_request_body_size=MAX_BODY,
        session_idle_timeout=SESSION_IDLE_SECONDS, max_sessions=MAX_SESSIONS,
        transport_security=TransportSecuritySettings(
            enable_dns_rebinding_protection=True,
            allowed_hosts=['127.0.0.1:*', 'localhost:*', '[::1]:*'],
            allowed_origins=[],
        ),
    )

    def version(protocol, engine_version, physics_version):
        return {'protocol': protocol, 'engineVersion': engine_version, 'physicsVersion': physics_version}

    @mcp.tool()
    def list_rooms(protocol: int, engine_version: str, physics_version: str, ctx: Context) -> dict:
        """List only public waiting rooms compatible with the specified rules."""
        return players.list_rooms(ctx.session, version(protocol, engine_version, physics_version))

    @mcp.tool()
    def get_rules(ctx: Context) -> dict:
        """Get server-validated card types, scenario bounds and planning time."""
        return players.rules(ctx.session)

    @mcp.tool()
    def get_join_challenge(ctx: Context) -> dict:
        """Obtain the session challenge to show the human room host for explicit approval."""
        return players.join_challenge(ctx.session)

    @mcp.tool()
    def join_room(room_code: str, consent_grant: str, protocol: int, engine_version: str, physics_version: str, ctx: Context) -> dict:
        """Join one existing room as the ordinary second player with a trusted owner grant."""
        return players.join(ctx.session, room_code, consent_grant, version(protocol, engine_version, physics_version))

    @mcp.tool()
    def get_match(ctx: Context) -> dict:
        """Read only the state permitted to your own seat; turns are hidden until both commit."""
        return players.get_match(ctx.session)

    @mcp.tool()
    def submit_turn(revision: int, scenario: str, ctx: Context) -> dict:
        """Commit a legal scenario using the same revision, deadline and card validator as WebGL."""
        return players.submit(ctx.session, revision, scenario)

    @mcp.tool()
    def get_result(ctx: Context) -> dict:
        """Read transcript hash and peer agreement, not server-authoritative physics."""
        return players.result(ctx.session)

    return mcp
