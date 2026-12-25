# Order MCP player: source-only local adapter

The current room service is still the authority for room seats, version checks,
planning deadlines, card/scenario validation, simultaneous submissions, and the
visible transcript. The adapter passes the same `Rooms` instance to the SDK
rather than creating a second game. No production route or K3s deployment is
changed by these files.

## Contract

- Official Python MCP SDK, stateful Streamable HTTP `/mcp` and JSON responses.
  No legacy `/sse` or `/messages/` routes. Local host validation and Origin
  rejection are enabled. The factory does not start a listener; the optional
  `serve_player.py` private entry point starts only two loopback listeners in
  one process, sharing exactly one `Rooms` instance.
- `list_rooms`, `get_rules`, `get_join_challenge`, `join_room`, `get_match`,
  `submit_turn`, `get_result` are the only tools. There is no shell, generic network or admin
  interface. The room bearer stays in the adapter; MCP clients cannot read it or
  specify another seat's token. Public directory excludes private rooms.
- One ordinary second-player seat per SDK session. Own room state is retrieved
  through the existing authenticated room methods. Unrevealed opponent cards
  remain hidden until both commitments or shared timeout; the server still
  permits identical retry of a committed turn, rejecting altered retries.
- The agent calls `get_join_challenge` and gives the challenge to the human
  room host. The host's existing authenticated room API explicitly issues a
  one-time grant for that challenge and guest seat. The adapter binds the grant
  to its own SDK session; a different session cannot spend it. Only a host
  bearer can issue or revoke grants. Invalid/unknown/occupied private rooms all
  produce the same invalid-grant error for an unapproved MCP caller. Grant
  validation and consumption are atomic with normal seat allocation. Wrong
  versions do not consume a grant; a successful join (human or agent) does.
- Room service bounds are retained; an MCP session has a 120-second idle timeout,
  a 30-minute maximum age, 30 tool requests per 10 seconds, 32 concurrent SDK and
  local player sessions, and a request body limit of 128 KiB. No background
  moves, no new room creation and no player-claimed physics result.

## Private package and tests

`Dockerfile.player` is a separate staging recipe: an immutable official Python
3.13-slim OCI index digest, a fully pinned transitive wheel-hash lock, only the
three application source files, an unprivileged numeric user, no public bind or
published port. `Dockerfile.player.dockerignore` restricts its build context.
The existing K3s manifest, image and public room server remain unchanged.

The lock was generated from official PyPI (Python 3.13, universal wheel
resolution):

```
uv --no-config pip compile requirements-mcp.txt --python-version 3.13 \
  --universal --generate-hashes --no-build --default-index https://pypi.org/simple \
  --output-file requirements-mcp.lock.txt
```

In an isolated Python 3.13 environment install the hashed lock, then run the
suite (no production network, no real user room):

```
python -m pip --isolated install --require-hashes --only-binary=:all: \
  --index-url https://pypi.org/simple -r requirements-mcp.lock.txt
python -m unittest -v test_server test_mcp_player test_packaged_player
```

The package test starts `serve_player.py` in a subprocess with two ephemeral
loopback ports; both sockets are acquired before either starts. The synthetic
human uses the actual WebGL room HTTP API with its bearer and WebGL Origin;
the official MCP client uses the same in-memory `Rooms` singleton. It tests
initialize/tools/list/tools/call, explicit owner-issued grant, hidden turns,
identical transcript, denied Host/Origin, no legacy endpoints, graceful
shutdown and conflicting port failure. The other tests cover ownership,
revocation/expiry/replay, session bounds, malformed card, wrong seat/revision,
private room visibility and simultaneous deadline.

For a private container verification when a Docker daemon is available, from
this backend directory (no port publishing or public ingress):

```
docker build -f Dockerfile.player -t order-player-private:local .
docker run --rm --network none --read-only --tmpfs /tmp \
  --mount type=bind,src="$PWD",dst=/tests,readonly \
  -e PYTHONPATH=/app:/tests --entrypoint python3 order-player-private:local \
  -B -m unittest -v test_server test_mcp_player test_packaged_player
```

The local process and hashed lock have passed on Python 3.13. The image has not
been built or run in a Linux container in this source-only phase; the Mac had
no Docker daemon. The process defaults to room HTTP `127.0.0.1:8080` and MCP
`127.0.0.1:8081/mcp`; there is deliberately no host-binding override or ingress.

## Gate before publication

The waiting host's Unity HUD has a «Пригласить ИИ» panel:
paste the agent's `get_join_challenge` value, then explicitly click «Разрешить
одному ИИ занять место». The existing authenticated room request issues a grant;
only the waiting host can see, copy or revoke it. The countdown is calculated
from the server's response, and the named clipboard button copies the distinct
share envelope `ORDER-AI-GRANT:<room code>:<grant>` (never the host bearer).
The AI uses the room code and grant parts in its ordinary `join_room` tool.
The host can revoke an unused grant; leaving without revocation still leaves its
short server-side expiration. Actual local WebGL acceptance on `7a4d6fe` passed
normal clipboard paste (`Cmd+V` in the isolated Mac browser), grant, copy,
revoke, second grant, SDK join and a matching two-card transcript. Ordinary
key typing did not fill the IMGUI challenge field in that browser test;
the cause could not be isolated in the source-only Unity input path.

The WebGL panel now explicitly labels the paste shortcuts and adds a local
«Ввести код» button opening a normal browser-native input prompt. This is a
user-gesture fallback for typing or pasting, not automatic clipboard access:
only an exact 43-character ASCII challenge may be returned, cancel/invalid
input preserves the previous value, and a separate explicit «Разрешить» click
is still required. The JS allocation/string-return path follows Unity's
[documented browser scripting interop](https://docs.unity3d.com/cn/2023.2/Manual/webgl-interactingwithbrowserscripting.html).
Its pure C# contract and JS prompt behavior are tested; this new fallback has
not yet been exercised in an actual WebGL build. The already proven IMGUI
paste field remains available. The HTTP contract is:

- `POST /v1/rooms/{code}/mcp-grant` with the existing host bearer and body
  `{confirm: true, side: 1, sessionChallenge: <challenge>}`. Response 201 contains
  a one-time grant plus `serverTimeUnixMs` and `expiresUnixMs` (120 seconds).
- `POST /v1/rooms/{code}/mcp-grant-revoke` with the host bearer cancels an unused
  grant. A subsequent issuance invalidates an earlier one.
- MCP `join_room` accepts the grant, room code and compatible versions, not a
  token or user-selected session challenge. The server consumes the grant
  atomically with joining the ordinary second seat.

The existing deployment is the single `order-game/order-room` pod, with
`server.py` in a ConfigMap and a stdlib Python image on port 8080. Do not start a
second authority or deploy the private loopback image as if it were production.
After isolated image and browser acceptance, intentionally connect the tested
shared-process SDK ASGI application to the live singleton under an approved
production Host/Origin/auth configuration and edge limits. Keep the existing
room API reachable; scope any new HTTPS route to `/mcp` only. The default local
entry point cannot make this production configuration change. A fixed pod
transport candidate is described in `MCP_PLAYER_DEPLOYMENT.md`. The private
real WebGL/SDK acceptance described above verified the transcript and actual
browser physics replay, not a remote public endpoint or independent agent
physics. The new browser prompt requires a future real WebGL gesture check;
`OnlineAiInviteSmoke` also checks the Unity JsonUtility contract when that
acceptance build is run. Before public deployment, verify the genuine remote
SDK path and a deterministic independent physics preview/replay or headless engine. This adapter
exposes only peer agreement and the transcript, never claims server-authoritative
physics. Do not publish an unauthenticated MCP endpoint or skip the human confirmation UI. Additional tools (`create_room`, physics preview) remain
roadmap items rather than silently broadening this local surface.

The production-candidate Host/Origin checks are covered by `test_pod_player.py` over ephemeral loopback ports. This test does not bind a real pod/network listener or alter current deployment.
