"""Order room service: server owns seats, deadlines and the immutable turn log."""
from dataclasses import dataclass, replace
from hashlib import sha256
from hmac import compare_digest
from http.server import ThreadingHTTPServer, BaseHTTPRequestHandler
import json
from collections import Counter
import math
import re
import secrets
import threading
import time
import unicodedata
from urllib.parse import urlsplit, parse_qs

PROTOCOL = 2
CANONICAL_ROOM_HOST = "order.bezrabotnyi.com"
APPROVED_BROWSER_ORIGIN = "https://spellduel.bezrabotnyi.com"
POD_ROOM_HOSTS = (CANONICAL_ROOM_HOST, CANONICAL_ROOM_HOST + ":443")
TURN_SECONDS = 60
IDLE_TTL = 30 * 60
MAX_ROOMS = 128
MAX_BODY = 128 * 1024
MCP_GRANT_TTL_SECONDS = 120
TOKEN_RE = re.compile(r"^[A-Za-z0-9_-]{43}$")
ROOM_RE = re.compile(r"^[A-F0-9]{10}$")
VERS_RE = re.compile(r"^[A-Za-z0-9.\-]{1,32}$")
KINDS = frozenset("CreateCube Push Shrink Spin CreateSphere Grow Compress Heavier Lighter Split Pause Attract Freeze Link RepulseArea Anchor Reflect Repel Function Fire Chill CreateWater CreateIce".split())
# Keep the draw pool exactly in the client's canonical Shelf order.
SHELF = tuple("CreateCube CreateSphere Push Split Compress Grow Shrink Heavier Lighter Spin Pause Attract Freeze Link RepulseArea Anchor Reflect Repel Fire Chill CreateWater CreateIce".split())
STARTING_HAND_SIZE = 7
CARD_MODES = ("all", "random")
MODIFIERS = frozenset("None AimAtVial AxisX AxisY AxisZ".split())
CREATORS = frozenset(("CreateCube","CreateSphere","CreateWater","CreateIce"))

class RequestError(Exception):
    def __init__(self, status, message):
        super().__init__(message)
        self.status, self.message = status, message

def wall_ms():
    return int(time.time() * 1000)

def digest(value):
    return sha256(value.encode("ascii")).digest()

def canonical(value):
    return json.dumps(value, ensure_ascii=False, separators=(",",":"), sort_keys=True, allow_nan=False)

def bounded_scalar(value):
    return type(value) in (int,float) and math.isfinite(value) and abs(value) <= 100000

def validate_card(card, node=False):
    if not isinstance(card, dict) or card.get("kind") not in KINDS or card.get("modifier") not in MODIFIERS:
        raise RequestError(422,"invalid card type")
    for key in ("parameters","direction","spawnEuler","waveCenter"):
        value = card.get(key, [])
        if not isinstance(value,list) or len(value) > 4 or not all(bounded_scalar(x) for x in value):
            raise RequestError(422,"invalid card parameters")
    for key in ("pauseTicks","duration","radius","linkSlot","linkRestLength","repeat"):
        if key in card and not bounded_scalar(card[key]):
            raise RequestError(422,"invalid card scalar")
    if len(card.get("functionName") or "") > 80:
        raise RequestError(422,"invalid function name")
    nodes = card.get("functionNodes") or []
    if not isinstance(nodes,list) or (node and nodes) or len(nodes) > 48:
        raise RequestError(422,"invalid function body")
    if nodes and card["kind"] != "Function":
        raise RequestError(422,"unexpected function body")
    for i,n in enumerate(nodes):
        validate_card(n,True)
        parent=n.get("parent")
        if type(parent) is not int or not -1 <= parent < i:
            raise RequestError(422,"invalid function parent")
def validate_scenario(text, side, engine, physics):
    if not isinstance(text,str) or not text or len(text.encode("utf-8")) > MAX_BODY - 4096:
        raise RequestError(422,"scenario too large or missing")
    try:
        doc=json.loads(text)
    except (ValueError,RecursionError):
        raise RequestError(422,"invalid scenario JSON")
    if (not isinstance(doc,dict) or doc.get("version")!=1 or doc.get("engineVersion")!=engine
        or doc.get("physicsVersion")!=physics or doc.get("tick",0)!=0 or doc.get("hasLoopRegion",False)):
        raise RequestError(422,"incompatible scenario")
    rows=doc.get("rows")
    if not isinstance(rows,list) or not 1<=len(rows)<=8:
        raise RequestError(422,"invalid row count")
    slots=set();total=0
    for row in rows:
        if not isinstance(row,dict):
            raise RequestError(422,"invalid row")
        identity=row.get("identity")
        if (not isinstance(identity,list) or len(identity)!=2 or identity[0]!=side
            or type(identity[1]) is not int or not 0<=identity[1]<8 or identity[1] in slots):
            raise RequestError(422,"row must belong to submitting player")
        slots.add(identity[1])
        cards=row.get("cards")
        if not isinstance(cards,list) or len(cards)>64:
            raise RequestError(422,"invalid card count")
        total+=len(cards)
        if total>128:
            raise RequestError(422,"too many cards")
        for c in cards:
            validate_card(c)
        if cards and (cards[0]["kind"] not in CREATORS or sum(c["kind"] in CREATORS for c in cards)!=1):
            raise RequestError(422,"one creator per row")
    if slots != set(range(len(rows))):
        raise RequestError(422,"row slots must be contiguous")
    try:
        return canonical(doc)
    except (TypeError,ValueError,RecursionError):
        raise RequestError(422,"invalid scenario")

def card_mode(data):
    mode=data.get("cardMode","all")
    if mode not in CARD_MODES:
        raise RequestError(422,"unsupported card mode")
    return mode

def deal_starting_hand():
    # Two creators permit offence and defence, plus one push and pause;
    # the remaining three come from the same shelf pool as local play.
    return tuple([secrets.choice(SHELF[:2]) for _ in range(2)]+
                 ["Push","Pause"]+[secrets.choice(SHELF[2:]) for _ in range(STARTING_HAND_SIZE-4)])

def expanded_card_counts(card):
    # The wire format flattens nested function bodies into parent-indexed nodes.
    # Work in counts instead of materializing potentially repeated trees.
    nodes=card.get("functionNodes") or []
    children={i:[] for i in range(-1,len(nodes))}
    for i,node in enumerate(nodes):
        p=node["parent"]
        if p>=0 and nodes[p]["kind"]!="Function":
            raise RequestError(422,"invalid function parent")
        children[p].append(i)
    def expand(c,index,depth):
        body=children.get(index,[])
        if c["kind"]!="Function":
            if body or c.get("repeat",0)!=0:
                raise RequestError(422,"invalid function body")
            return Counter({c["kind"]:1})
        repeat=c.get("repeat")
        if type(repeat) is not int or not 0<=repeat<=8 or depth>=3 or not body:
            raise RequestError(422,"invalid function repeat or depth")
        one=Counter()
        for i in body:
            one.update(expand(nodes[i],i,depth+1))
        if sum(one.values())*repeat>128:
            raise RequestError(422,"expanded row too large")
        return Counter({k:v*repeat for k,v in one.items()})
    return expand(card,-1,0)

def validate_hand(scenario,hand):
    stock=Counter(hand); used=Counter()
    for row in json.loads(scenario)["rows"]:
        for card in row["cards"]:
            used.update(expanded_card_counts(card))
    if any(n>stock[k] for k,n in used.items()):
        raise RequestError(422,"card not in hand")

def empty_scenario(side,engine,physics):
    return canonical(dict(version=1,title="Online",engineVersion=engine,physicsVersion=physics,tick=0,
                          hasLoopRegion=False,loopInTick=-1,loopOutTick=-1,rows=[dict(identity=[side,0],cards=[])]))

@dataclass(frozen=True)
class McpGrant:
    token_hash: bytes
    session_hash: bytes
    side: int
    expires: int

@dataclass(frozen=True)
class Room:
    code: str
    engine: str
    physics: str
    seats: tuple
    turns: tuple
    outcomes: tuple
    status: str
    revision: int
    deadline: int
    touched: int
    listed: bool = False
    name: str = ""
    mcp_grant: McpGrant | None = None
    mode: str = "all"
    hands: tuple = ((),())

def public(room,viewer=None):
    finished=room.status=="finished"
    transcript=sha256((room.turns[0]+"\n"+room.turns[1]).encode("utf-8")).hexdigest() if room.status=="finished" else ""
    agreement=""
    if all(room.outcomes):
        agreement="agreed" if room.outcomes[0]==room.outcomes[1] else "different"
    state=dict(code=room.code,status=room.status,revision=room.revision,activeSide=0,
                blueReady=bool(room.turns[0]),amberReady=bool(room.turns[1]),
                deadlineUnixMs=room.deadline,serverTimeUnixMs=wall_ms(),
                blue=room.turns[0] if finished else "",amber=room.turns[1] if finished else "",
                transcriptHash=transcript,resultState=agreement,
                result=room.outcomes[0] if agreement=="agreed" else "",cardMode=room.mode)
    if viewer in (0,1) and room.mode=="random":
        state["hand"]=list(room.hands[viewer])
    return state

def finish_turn(room,index,scenario,now):
    turns=list(room.turns);turns[index]=scenario
    finished=bool(turns[0] and turns[1])
    return replace(room,turns=tuple(turns),status="finished" if finished else "planning",
                   revision=room.revision+1,deadline=0 if finished else room.deadline,touched=now)

def advance(room,now):
    if room.status=="planning" and now>=room.deadline:
        deadline=room.deadline
        for index in range(2):
            if not room.turns[index]:
                room=finish_turn(room,index,empty_scenario((-1,1)[index],room.engine,room.physics),deadline)
    return room

class Rooms:
    def __init__(self,clock=wall_ms):
        self.clock=clock;self.lock=threading.Lock();self.rooms={}
        self._draining=False
    def _cleanup(self,now):
        self.rooms={k:v for k,v in self.rooms.items() if now-v.touched<IDLE_TTL*1000}
    def _maintenance_status_locked(self):
        # Internal only: use the same idle retention/deadline rules as normal
        # requests. Never touch a retained room or emit codes, seats or turns.
        now=self.clock();self._cleanup(now)
        counts=dict(waiting=0,planning=0,finished=0)
        for room in self.rooms.values():
            counts[advance(room,now).status]+=1
        retained=len(self.rooms)
        return dict(draining=self._draining,retained=retained,**counts,
                    ready_for_restart=self._draining and retained==0)
    def maintenance_status(self):
        with self.lock:
            return self._maintenance_status_locked()
    def set_draining(self,enabled):
        # A future local operator integration can call this on this very
        # instance. There is deliberately no HTTP or MCP admin route.
        if type(enabled) is not bool:
            raise TypeError("maintenance drain flag must be boolean")
        with self.lock:
            self._draining=enabled
            return self._maintenance_status_locked()
    def _versions(self,data):
        if data.get("protocol")!=PROTOCOL or not all(isinstance(data.get(k),str) and VERS_RE.fullmatch(data[k]) for k in ("engineVersion","physicsVersion")):
            raise RequestError(422,"unsupported protocol or physics")
        return data["engineVersion"],data["physicsVersion"]
    def _load(self,code,now):
        if not ROOM_RE.fullmatch(code):
            raise RequestError(404,"room not found")
        room=self.rooms.get(code)
        if room is None:
            raise RequestError(404,"room not found")
        room=advance(room,now);self.rooms[code]=room
        return room
    def _auth(self,room,token):
        if not isinstance(token,str) or not TOKEN_RE.fullmatch(token):
            raise RequestError(401,"authorization required")
        h=digest(token)
        for i,seat in enumerate(room.seats):
            if seat and compare_digest(h,seat):
                return i
        raise RequestError(403,"not a room player")
    def list_open(self,data):
        versions=self._versions(data); mode=card_mode(data)
        with self.lock:
            now=self.clock();self._cleanup(now)
            # This public directory intentionally carries no seat secret, hand, turn, or result.
            entries=(r for r in self.rooms.values() if r.listed and r.status=="waiting" and (r.engine,r.physics)==versions and r.mode==mode)
            return [dict(code=r.code,name=r.name,players=1,capacity=2) for r in sorted(entries,key=lambda r:(-r.touched,r.code))]
    def create(self,data):
        engine,physics=self._versions(data); mode=card_mode(data)
        listed=data.get("isPublic",True)
        name=data.get("roomName","")
        if type(listed) is not bool or not isinstance(name,str) or len(name)>40 or any(unicodedata.category(c).startswith("C") for c in name):
            raise RequestError(422,"invalid room visibility or name")
        name=name.strip() or "Дуэль"
        with self.lock:
            now=self.clock();self._cleanup(now)
            if self._draining:
                raise RequestError(503,"room creation paused for maintenance")
            if len(self.rooms)>=MAX_ROOMS:
                raise RequestError(503,"room capacity reached")
            code=secrets.token_hex(5).upper()
            while code in self.rooms:
                code=secrets.token_hex(5).upper()
            token=secrets.token_urlsafe(32)
            hands=(deal_starting_hand(),deal_starting_hand()) if mode=="random" else ((),())
            room=Room(code,engine,physics,(digest(token),b""),("",""),("",""),"waiting",1,0,now,listed,name if listed else "",mode=mode,hands=hands)
            self.rooms[code]=room
            return dict(token=token,side=-1,state=public(room,0))
    def _join_waiting(self,room,versions,now,mode):
        # Called only under self.lock. Both human and MCP guests occupy exactly
        # the same second seat and invalidate any outstanding guest grant.
        if versions!=(room.engine,room.physics) or room.status!="waiting" or mode!=room.mode:
            raise RequestError(409,"room full, physics or card mode mismatch")
        token=secrets.token_urlsafe(32)
        room=replace(room,seats=(room.seats[0],digest(token)),status="planning",
                     revision=room.revision+1,deadline=now+TURN_SECONDS*1000,
                     touched=now,mcp_grant=None)
        self.rooms[room.code]=room
        return dict(token=token,side=1,state=public(room,1))
    def join(self,code,data):
        versions=self._versions(data); mode=card_mode(data)
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            return self._join_waiting(room,versions,now,mode)
    def _mcp_owner(self,room,token):
        if self._auth(room,token)!=0:
            raise RequestError(403,"only the room host may grant the guest seat")
    def issue_mcp_grant(self,code,token,data):
        # The actual host must explicitly consent to this particular session
        # challenge and right seat. Only its existing room bearer can issue it.
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            self._mcp_owner(room,token)
            challenge=data.get("sessionChallenge")
            if (data.get("confirm") is not True or type(data.get("side")) is not int or
                data["side"]!=1 or not isinstance(challenge,str) or not TOKEN_RE.fullmatch(challenge)):
                raise RequestError(422,"explicit host consent, guest side and session challenge required")
            if room.status!="waiting":
                raise RequestError(409,"room is not waiting for a guest")
            if room.mode!="all":
                raise RequestError(409,"MCP guest does not support random cards")
            grant=secrets.token_urlsafe(32)
            expiry=now+MCP_GRANT_TTL_SECONDS*1000
            self.rooms[code]=replace(room,mcp_grant=McpGrant(digest(grant),digest(challenge),1,expiry),touched=now)
            return dict(grant=grant,roomCode=code,side=1,serverTimeUnixMs=now,expiresUnixMs=expiry)
    def revoke_mcp_grant(self,code,token):
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            self._mcp_owner(room,token)
            self.rooms[code]=replace(room,mcp_grant=None,touched=now)
            return dict(revoked=True)
    def join_mcp(self,code,data,grant,challenge):
        if not all(isinstance(value,str) and TOKEN_RE.fullmatch(value) for value in (grant,challenge)):
            raise RequestError(403,"valid room-bound MCP grant required")
        with self.lock:
            now=self.clock();self._cleanup(now)
            # An unauthenticated MCP request must not reveal whether an
            # arbitrary private room exists, is occupied, or is expired.
            room=self.rooms.get(code) if isinstance(code,str) and ROOM_RE.fullmatch(code) else None
            auth=room.mcp_grant if room is not None and room.status=="waiting" else None
            if (auth is None or auth.side!=1 or now>=auth.expires or
                not compare_digest(auth.token_hash,digest(grant)) or
                not compare_digest(auth.session_hash,digest(challenge))):
                raise RequestError(403,"valid room-bound MCP grant required")
            # Version validation and seat allocation remain atomic with grant
            # consumption. A mere failed validation never grants a seat.
            if room.mode!="all" or card_mode(data)!="all":
                raise RequestError(409,"MCP guest does not support random cards")
            return self._join_waiting(room,self._versions(data),now,"all")
    def get(self,code,token):
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            index=self._auth(room,token)
            room=replace(room,touched=now);self.rooms[code]=room
            return public(room,index)
    def submit(self,code,token,data):
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            index=self._auth(room,token)
            scenario=validate_scenario(data.get("scenario"),(-1,1)[index],room.engine,room.physics)
            if room.mode=="random":validate_hand(scenario,room.hands[index])
            # Retrying a committed turn is idempotent, including after the other turn.
            if room.turns[index]:
                if room.turns[index]==scenario:
                    return public(room,index)
                raise RequestError(409,"turn already committed")
            # Both seats act against the same planning revision. A commit by
            # the other seat must not invalidate a concurrent request.
            planning_revision=room.revision-sum(bool(turn) for turn in room.turns)
            revision=data.get("revision")
            if (room.status!="planning" or type(revision) is not int or
                not planning_revision<=revision<=room.revision):
                raise RequestError(409,"not current round")
            room=finish_turn(room,index,scenario,now);self.rooms[code]=room
            return public(room,index)
    def result(self,code,token,data):
        with self.lock:
            now=self.clock();self._cleanup(now);room=self._load(code,now)
            index=self._auth(room,token)
            if room.status!="finished" or data.get("transcriptHash")!=public(room)["transcriptHash"] or data.get("verdict") not in ("LeftWins","RightWins","Draw"):
                raise RequestError(409,"invalid round result")
            if room.outcomes[index] and room.outcomes[index]!=data["verdict"]:
                raise RequestError(409,"result already committed")
            outcomes=list(room.outcomes);outcomes[index]=data["verdict"]
            room=replace(room,outcomes=tuple(outcomes),touched=now);self.rooms[code]=room
            return public(room,index)

class Handler(BaseHTTPRequestHandler):
    protocol_version="HTTP/1.0"
    server_version="Order/1"
    def setup(self):
        super().setup()
        self.connection.settimeout(8)
    def log_message(self,fmt,*args):
        # No tokens, request bodies or room codes in logs.
        return
    # Browser client lives on a separately hosted, explicitly selected domain.
    # Native clients remain unchanged; CORS does not replace room-token auth.
    browser_origin=APPROVED_BROWSER_ORIGIN
    def cors_headers(self):
        self.send_header("Vary","Origin")
        if self.headers.get("Origin")==self.browser_origin:
            self.send_header("Access-Control-Allow-Origin",self.browser_origin)
    def do_OPTIONS(self):
        headers={h.strip().lower() for h in self.headers.get("Access-Control-Request-Headers","").split(",") if h.strip()}
        allowed=(self.headers.get("Origin")==self.browser_origin and
                 self.headers.get("Access-Control-Request-Method") in ("GET","POST") and
                 headers<= {"authorization","content-type"})
        if not allowed:
            return self.send_json(403,dict(error="origin or preflight not allowed"))
        self.send_response(204);self.cors_headers()
        self.send_header("Vary","Access-Control-Request-Method, Access-Control-Request-Headers")
        self.send_header("Access-Control-Allow-Methods","GET, POST")
        self.send_header("Access-Control-Allow-Headers","Authorization, Content-Type")
        self.send_header("Access-Control-Max-Age","300")
        self.send_header("Cache-Control","no-store");self.end_headers()
    def send_json(self,status,data):
        raw=canonical(data).encode("utf-8")
        self.send_response(status);self.send_header("Content-Type","application/json; charset=utf-8")
        self.send_header("Cache-Control","no-store");self.send_header("Content-Length",str(len(raw)))
        self.send_header("X-Content-Type-Options","nosniff");self.cors_headers();self.end_headers()
        self.wfile.write(raw)
    def body(self):
        try:
            size=int(self.headers.get("Content-Length","0"))
        except ValueError:
            raise RequestError(400,"invalid request size")
        if not 0<size<=MAX_BODY:
            raise RequestError(413,"request too large or empty")
        try:
            data=json.loads(self.rfile.read(size))
        except (ValueError,RecursionError):
            raise RequestError(400,"invalid JSON")
        if not isinstance(data,dict):
            raise RequestError(400,"invalid request")
        return data
    def token(self):
        a=self.headers.get("Authorization","")
        return a[7:] if a.startswith("Bearer ") else ""
    def do_GET(self):
        self.dispatch("GET")
    def do_POST(self):
        self.dispatch("POST")
    def dispatch(self,method):
        try:
            if self.headers.get("Origin") not in (None,self.browser_origin):
                raise RequestError(403,"origin not allowed")
            parsed=urlsplit(self.path)
            parts=parsed.path.strip("/").split("/")
            if method=="GET" and parts==["v1","rooms"]:
                if len(parsed.query)>256:raise RequestError(422,"invalid room query")
                values=parse_qs(parsed.query,strict_parsing=True,max_num_fields=4)
                keys={"protocol","engineVersion","physicsVersion"}
                if set(values) not in (keys,keys|{"cardMode"}) or any(len(v)!=1 for v in values.values()):raise RequestError(422,"invalid room query")
                version={k:v[0] for k,v in values.items()}
                version["protocol"]=int(version["protocol"])
                return self.send_json(200,dict(rooms=self.server.rooms.list_open(version)))
            if method=="GET" and parts==["healthz"]:
                return self.send_json(200,dict(ok=True,protocol=PROTOCOL))
            if method=="POST" and parts==["v1","rooms"]:
                return self.send_json(201,self.server.rooms.create(self.body()))
            if len(parts) in (3,4) and parts[:2]==["v1","rooms"]:
                code=parts[2]
                if method=="GET" and len(parts)==3:
                    return self.send_json(200,self.server.rooms.get(code,self.token()))
                if method=="POST" and len(parts)==4:
                    if parts[3]=="join":return self.send_json(200,self.server.rooms.join(code,self.body()))
                    if parts[3]=="mcp-grant":return self.send_json(201,self.server.rooms.issue_mcp_grant(code,self.token(),self.body()))
                    if parts[3]=="mcp-grant-revoke":return self.send_json(200,self.server.rooms.revoke_mcp_grant(code,self.token()))
                    if parts[3]=="turn":return self.send_json(200,self.server.rooms.submit(code,self.token(),self.body()))
                    if parts[3]=="result":return self.send_json(200,self.server.rooms.result(code,self.token(),self.body()))
            raise RequestError(404,"not found")
        except RequestError as err:
            self.send_json(err.status,dict(error=err.message))
        except (BrokenPipeError,ConnectionResetError,TimeoutError):
            return
        except (ValueError,TypeError,OverflowError,RecursionError):
            self.send_json(400,dict(error="invalid request"))

class PodRoomHandler(Handler):
    """Exact production authority only. Local/legacy Handler is unchanged."""
    def _transport_allowed(self):
        hosts=self.headers.get_all("Host",[])
        origins=self.headers.get_all("Origin",[])
        return len(hosts)==1 and hosts[0] in POD_ROOM_HOSTS and (not origins or origins==[self.browser_origin])
    def dispatch(self,method):
        if not self._transport_allowed():
            return self.send_json(403,dict(error="host or origin not allowed"))
        return super().dispatch(method)
    def do_OPTIONS(self):
        if not self._transport_allowed():
            return self.send_json(403,dict(error="host or origin not allowed"))
        return super().do_OPTIONS()

class BoundedServer(ThreadingHTTPServer):
    daemon_threads=True
    request_queue_size=64
    def __init__(self,address,rooms=None,*,handler_class=Handler):
        super().__init__(address,handler_class);self.rooms=rooms or Rooms();self.slots=threading.BoundedSemaphore(32)
    def process_request(self,request,client_address):
        if not self.slots.acquire(False):
            self.shutdown_request(request);return
        try:
            super().process_request(request,client_address)
        except BaseException:
            self.slots.release();raise
    def process_request_thread(self,request,client_address):
        try:super().process_request_thread(request,client_address)
        finally:self.slots.release()

if __name__=="__main__":
    BoundedServer(("0.0.0.0",8080)).serve_forever()
