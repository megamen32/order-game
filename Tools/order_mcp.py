#!/usr/bin/env python3
"""Local stdio-only MCP adapter for Order's file-based AI turn contract.

Only game-specific turn and read-only sandbox operations are exposed. No network, generic shell,
arbitrary paths, or model credentials are accepted in tool arguments.
"""
import argparse
import datetime as dt
import hashlib
import json
import math
import os
import re
from pathlib import Path
import subprocess
import sys
import tempfile
import uuid

MAX_BYTES = 2 * 1024 * 1024
ROOT = Path(__file__).resolve().parents[1]
DEFAULT_EXCHANGE = Path.home() / "Library/Application Support/DefaultCompany/SpellDuel/OrderSandbox/AITurn"
VERSION = 1

CARD = {
    "type": "object", "additionalProperties": False,
    "required": ["kind", "modifier", "parameters", "pauseTicks"],
    "properties": {
        "kind": {"type": "string", "enum": ["CreateCube", "CreateSphere", "Push", "Grow", "Shrink",
                    "Compress", "Split", "Heavier", "Lighter", "Spin", "Pause",
                    "Attract", "Freeze", "Link", "RepulseArea", "Anchor", "Reflect", "Repel", "Function"]},
        "modifier": {"type": "string", "enum": ["None", "AimAtVial", "AxisX", "AxisY", "AxisZ"]},
        "parameters": {"type": "array", "items": {"type": "number"}, "minItems": 4, "maxItems": 4,
                       "description": "[x,y,z,strength]; creation is relative to lane spawn, Attract/Repel target is world xyz"},
        "pauseTicks": {"type": "integer", "minimum": 0, "maximum": 76800},
        "functionName":{"type":"string","maxLength":24},
        "repeat":{"type":"integer","minimum":0,"maximum":8},
        "duration": {"type": "number", "minimum": 0, "maximum": 5},
        "radius": {"type": "number", "minimum": 0, "maximum": 5},
        "hasLinkRestLength": {"type": "boolean"},
        "linkRestLength": {"type":"number","minimum":0,"maximum":10},
        "hasWaveCenter":{"type":"boolean"},
        "waveCenter":{"type":"array","items":{"type":"number"},"maxItems":3},
        "linkSlot": {"type": "integer", "minimum": -1, "maximum": 63, "description": "same side slot, -1 unset"},
        "spawnEuler": {"type":"array","items":{"type":"number","minimum":-180,"maximum":180},"maxItems":3},
        "direction": {"type": "array", "items": {"type": "number", "minimum": -10, "maximum": 10},
                      "minItems": 0, "maxItems": 3,
                      "description": "Push world vector XYZ (normalized when used); missing/empty means default toward opponent; explicit [0,0,0] means no impulse."}
    }
}
# Flat preorder child nodes avoid recursive JSON schemas and prevent cycles.
FUNCTION_NODE = {
    "type":"object","additionalProperties":False,
    "required":CARD["required"]+["parent"],
    "properties":dict(CARD["properties"],parent={"type":"integer","minimum":-1,"maximum":127})
}
CARD["properties"]["functionNodes"]={"type":"array","maxItems":128,"items":FUNCTION_NODE}
ROWS = {
    "type": "array", "minItems": 1, "maxItems": 8,
    "items": {"type": "object", "additionalProperties": False, "required": ["identity", "cards"],
              "properties": {
                  "identity": {"type": "array", "minItems": 2, "maxItems": 2,
                               "items": {"type": "integer"}, "description": "[active side (-1 or +1), stable slot]"},
                  "cards": {"type": "array", "maxItems": 32, "items": CARD}
              }}
}
TURN_ARGS = {"type": "object", "additionalProperties": False, "required": ["turn_id", "rows"],
             "properties": {"turn_id": {"type": "string"}, "rows": ROWS}}
TOOLS = [
    {"name": "get_turn", "description": "Read the current local game's active turn, visible cards and allowed rules.",
     "inputSchema": {"type": "object", "additionalProperties": False}},
    {"name": "simulate_candidate", "description": "Run the actual local headless game physics for a proposed own-side board; return a bounded trace summary. Does not submit.",
     "inputSchema": TURN_ARGS},
    {"name": "submit_turn", "description": "Submit validated own-side rows for the current exact AI turn. The game independently validates and applies once.",
     "inputSchema": TURN_ARGS},
    {"name": "get_current_sandbox", "description": "Read the game's latest committed sandbox autosave, independent of AI mode. No changes.",
     "inputSchema": {"type":"object","additionalProperties":False}},
    {"name": "simulate_current", "description": "Inspect the actual headless trajectory and contacts of the latest committed sandbox. Read-only; no turn or save is submitted.",
     "inputSchema": {"type":"object","additionalProperties":False,"properties":{
         "snapshot_id":{"type":"string","description":"Optional exact snapshot ID from get_current_sandbox; refuse if it has changed."},
         "body_id":{"type":"integer","description":"Optional body/root ID to focus trajectory samples."},
         "sample_limit":{"type":"integer","minimum":2,"maximum":120,"description":"Maximum uniformly sampled recorded frames."}}}},
]


def read_json(path):
    if not path.is_file() or path.stat().st_size > MAX_BYTES:
        raise ValueError("Missing or oversized local exchange file.")
    return json.loads(path.read_text(encoding="utf-8"))


def write_json(path, value):
    path.parent.mkdir(parents=True, exist_ok=True)
    temp = path.with_name(path.name + "." + uuid.uuid4().hex + ".tmp")
    try:
        with temp.open("x", encoding="utf-8") as file:
            json.dump(value, file, ensure_ascii=False, allow_nan=False, separators=(",", ":"))
            file.flush()
            os.fsync(file.fileno())
        os.replace(temp, path)
    finally:
        if temp.exists():
            temp.unlink()


def number(value):
    return type(value) in (float, int) and math.isfinite(value)


def clamp_own_x(side, slot):
    base = side * [1.65, 2.8, 5.2, 6.35, 7.30][(slot // 4) % 5]
    boundary = side * .43
    return (-10, min(10, boundary - base)) if side < 0 else (max(-10, boundary - base), 10)


def current_turn(folder):
    try:
        request = read_json(folder / "request.json")
    except (ValueError, OSError, json.JSONDecodeError):
        return {"version": VERSION, "status": "inactive", "message": "Open Order and choose local AI mode."}
    if request.get("version") != VERSION:
        raise ValueError("Unsupported game protocol version.")
    if request.get("status") == "waiting":
        request["scenario"] = json.loads(request.pop("scenarioJson"))
    else:
        request.pop("scenarioJson", None)
    try:
        status = read_json(folder / "status.json")
        if status.get("turnId") == request.get("turnId"):
            request["response_status"] = status
    except (ValueError, OSError, json.JSONDecodeError):
        pass
    return request


def expand_function_card(root, rules, limit=32):
    """Validate immutable function structure and return (executed leaves, all literal leaves)."""
    if not isinstance(root, dict):
        raise ValueError("Invalid function card.")
    common = {"kind","modifier","parameters","pauseTicks","duration","radius","linkSlot","direction","spawnEuler",
              "hasLinkRestLength","linkRestLength","hasWaveCenter","waveCenter","functionName","repeat","functionNodes"}
    if set(root)-common:
        raise ValueError("Invalid card properties.")
    def plain(card):
        if card.get("functionName") or card.get("repeat",0)!=0 or card.get("functionNodes"):
            raise ValueError("Ordinary card cannot contain a function.")
        return [card], [card]
    if root.get("kind")!="Function":
        return plain(root)
    if "Function" not in rules:
        raise ValueError("Function cards are not available.")
    nodes=root.get("functionNodes")
    if not isinstance(nodes,list) or not 1<=len(nodes)<=128:
        raise ValueError("Invalid bounded function nodes.")
    children={i:[] for i in range(-1,len(nodes))}
    clean=[]
    for index,node in enumerate(nodes):
        if not isinstance(node,dict) or "parent" not in node:
            raise ValueError("Missing function parent index.")
        parent=node["parent"]
        if type(parent) is not int or not -1<=parent<index or parent>=0 and clean[parent].get("kind")!="Function":
            raise ValueError("Function nodes must form an acyclic preorder tree.")
        card={k:v for k,v in node.items() if k!="parent"}
        if set(card)-common or card.get("functionNodes"):
            raise ValueError("Nested function must use flat child nodes.")
        clean.append(card);children[parent].append(index)
    def visit(card,index,depth):
        if card.get("kind")!="Function":
            if children[index]:
                raise ValueError("Leaf cannot contain further cards.")
            return plain(card)
        name,repeat=card.get("functionName"),card.get("repeat")
        params=card.get("parameters")
        if depth>=3 or not isinstance(name,str) or not 1<=len(name.strip())<=24 or any(ord(c)<32 for c in name) or                 type(repeat) is not int or not 0<=repeat<=8 or card.get("modifier")!="None" or params!=[0,0,0,1] or                 card.get("duration",0)!=0 or card.get("radius",0)!=0 or card.get("linkSlot",-1)!=-1 or                 card.get("hasLinkRestLength",False) or card.get("direction",[]) or card.get("spawnEuler",[]) or card.get("hasWaveCenter",False) or card.get("waveCenter",[]) or not children[index]:
            raise ValueError("Invalid function name, depth, repetition or parameters.")
        single=[];all_leaves=[]
        for child in children[index]:
            leaves,literals=visit(clean[child],child,depth+1)
            single.extend(leaves);all_leaves.extend(literals)
            if len(single)>128 or len(all_leaves)>128:
                raise ValueError("Function exceeds structural limits.")
        if len(single)*repeat>128:
            raise ValueError("Function exceeds expansion limits.")
        expanded=single*repeat
        ticks=sum(leaf.get("pauseTicks",0) for leaf in expanded if leaf.get("kind")=="Pause")
        if type(card.get("pauseTicks")) is not int or card["pauseTicks"]!=ticks:
            raise ValueError("Function pauseTicks must equal expanded waits.")
        return expanded,all_leaves
    result,literals=visit(root,-1,0)
    if len(result)>limit:
        raise ValueError("Function exceeds expanded row limit.")
    return result,literals

def validate_rows(request, turn_id, rows):
    if request.get("status") != "waiting" or request.get("turnId") != turn_id:
        raise ValueError("No matching active AI turn. Call get_turn again.")
    # The game's countdown is authoritative and can pause; wall time is informational.
    side = request.get("activeSide")
    if side not in (-1, 1) or not isinstance(rows, list) or not 1 <= len(rows) <= min(8, request.get("maxRows", 8)):
        raise ValueError("Invalid own-side row list.")
    rules = {rule["kind"]: rule for rule in request["allowedCards"]}
    slots = set()
    total = 0
    for row in rows:
        if not isinstance(row, dict) or set(row) != {"identity", "cards"}:
            raise ValueError("Each row has exactly identity and cards.")
        identity, cards = row["identity"], row["cards"]
        if (not isinstance(identity, list) or len(identity) != 2 or any(type(i) is not int for i in identity)
                or identity[0] != side or not 0 <= identity[1] < len(rows) or identity[1] in slots):
            raise ValueError("Only active-side rows with unique contiguous stable slots are allowed.")
        slot = identity[1]
        slots.add(slot)
        if not isinstance(cards, list) or len(cards) > min(32, request.get("maxCardsPerRow", 32)):
            raise ValueError("Too many cards in one row.")
        expanded=[];literals=[]
        for item in cards:
            leaves,all_leaves=expand_function_card(item,rules,min(32,request.get("maxCardsPerRow",32)))
            expanded.extend(leaves);literals.extend(all_leaves)
        if len(expanded)>min(32,request.get("maxCardsPerRow",32)):
            raise ValueError("Too many expanded cards in one row.")
        total += len(expanded)
        if sum(c.get("kind") in ("CreateCube","CreateSphere") for c in expanded)>1:
            raise ValueError("One creator per expanded row.")
        for card in literals:
            if not isinstance(card, dict) or not {"kind", "modifier", "parameters", "pauseTicks"} <= set(card) or set(card) - {"kind", "modifier", "parameters", "pauseTicks", "duration", "radius", "linkSlot", "direction","spawnEuler","hasLinkRestLength","linkRestLength","hasWaveCenter","waveCenter","functionName","repeat","functionNodes"}:
                raise ValueError("Invalid card properties.")
            kind, modifier, params, ticks = card["kind"], card["modifier"], card["parameters"], card["pauseTicks"]
            if not isinstance(kind, str) or not isinstance(modifier, str) or kind not in rules or modifier not in rules[kind]["modifiers"]:
                raise ValueError("Unknown or incompatible card/modifier.")
            rule = rules[kind]
            if not isinstance(params, list) or len(params) != 4 or not all(number(x) for x in params):
                raise ValueError("Card parameters must be four finite numbers.")
            if any(not rule["offsetMin"][i] - 1e-7 <= params[i] <= rule["offsetMax"][i] + 1e-7 for i in range(3)):
                raise ValueError("Card offset outside allowed bounds.")
            if not rule["strengthMin"] - 1e-7 <= params[3] <= rule["strengthMax"] + 1e-7:
                raise ValueError("Strength outside allowed bounds.")
            direction = card.get("direction", [])
            if not isinstance(direction, list) or len(direction) not in (0, 3) or any(not number(x) for x in direction):
                raise ValueError("Invalid direction vector.")
            euler = card.get("spawnEuler", [])
            if not isinstance(euler, list) or len(euler) not in (0,3) or any(not number(x) or abs(x)>180 for x in euler) or euler and (kind not in ("CreateCube","CreateSphere") or not rule.get("spawnEulerLimit",0)):
                raise ValueError("Invalid creator orientation.")
            limit = rule.get("directionLimit", 0)
            if direction and (kind != "Push" or any(abs(x) > limit for x in direction)):
                raise ValueError("Direction outside Push vector bounds.")
            duration, radius, link = card.get("duration", 0), card.get("radius", 0), card.get("linkSlot", -1)
            if not number(duration) or not number(radius) or type(link) is not int:
                raise ValueError("Invalid effect parameters.")
            if not rule.get("durationMin", 0) <= duration <= rule.get("durationMax", 0):
                raise ValueError("Duration outside allowed bounds.")
            if not rule.get("radiusMin", 0) <= radius <= rule.get("radiusMax", 0):
                raise ValueError("Radius outside allowed bounds.")
            if rule.get("ownLinkSlot", False) and (link < -1 or link >= 64 or link == slot):
                raise ValueError("Link must target a distinct same-side slot.")
            if not rule.get("ownLinkSlot", False) and link != -1:
                raise ValueError("Only Link accepts a link slot.")
            manual, rest = card.get("hasLinkRestLength", False), card.get("linkRestLength",0)
            if type(manual) is not bool or not number(rest) or (manual and
                    (kind!="Link" or not 0<=rest<=rule.get("linkRestLengthMax",10))):
                raise ValueError("Invalid manual Link rest length.")
            has_center, center = card.get("hasWaveCenter", False), card.get("waveCenter", [])
            if type(has_center) is not bool or not isinstance(center,list) or (has_center and (kind!="RepulseArea" or len(center)!=3 or not all(number(x) for x in center))) or (not has_center and center):
                raise ValueError("Invalid Wave world center.")
            if has_center:
                x = side * [1.65,2.8,5.2,6.35,7.30][(slot//4)%5]
                y = .42 + (slot//20)*.94
                z = [0,1.5,-1.5,2.85][slot%4]
                lo, hi = clamp_own_x(side,slot)
                if not all(a-1e-4<=v<=b+1e-4 for v,a,b in zip(center,[x+lo,max(.42,y-3),z-10],[x+hi,y+3,z+10])):
                    raise ValueError("Wave point must be on own half.")
            if kind in ("CreateCube", "CreateSphere"):
                lo, hi = clamp_own_x(side, slot)
                if not lo - 1e-4 <= params[0] <= hi + 1e-4:
                    raise ValueError("One creator per row, on own half only.")
            expected = max(1, round(120 * params[3])) if kind == "Pause" else 0
            if type(ticks) is not int or ticks != expected:
                raise ValueError("pauseTicks must match the quantized simulation duration.")
    if total > min(128, request.get("maxCards", 128)):
        raise ValueError("Candidate is too large.")
    return {"version": VERSION, "title": "AI turn candidate", "tick": 0, "rows": rows}


def submit(folder, request, own):
    fresh = current_turn(folder)
    if fresh.get("status") != "waiting" or fresh.get("turnId") != request.get("turnId"):
        raise ValueError("The live turn changed. Call get_turn again.")
    response = {"version": VERSION, "turnId": request["turnId"], "side": request["activeSide"],
                "ownScenarioJson": json.dumps(own, ensure_ascii=False, allow_nan=False)}
    path = folder / "response.json"
    try:
        old = read_json(path)
        status = current_turn(folder).get("response_status", {})
        if old.get("turnId") == request["turnId"] and status.get("status") != "rejected":
            raise ValueError("A response for this turn is already pending or accepted.")
    except FileNotFoundError:
        pass
    except ValueError as ex:
        if "already pending" in str(ex):
            raise
    write_json(path, response)
    return {"submitted": True, "turn_id": request["turnId"], "message": "The game validates and accepts on its next local update."}


def current_sandbox(folder):
    # The only observed input is the game's fixed autosave, not arbitrary paths.
    path = (folder.parent if folder.name == "AITurn" else folder) / "last-session.json"
    try:
        # Atomic replace means an opened descriptor is the complete old or new snapshot.
        with path.open("rb") as file:
            stat = os.fstat(file.fileno())
            if stat.st_size > MAX_BYTES:
                raise ValueError("Sandbox autosave exceeds the local inspection limit.")
            raw = file.read(MAX_BYTES + 1)
    except FileNotFoundError as ex:
        raise ValueError("No committed sandbox autosave yet. Edit or save a sandbox in Order.") from ex
    if len(raw) > MAX_BYTES:
        raise ValueError("Sandbox autosave exceeds the local inspection limit.")
    scenario = json.loads(raw.decode("utf-8-sig"))
    if not isinstance(scenario, dict) or scenario.get("version") != VERSION or not isinstance(scenario.get("rows"), list):
        raise ValueError("Invalid or unsupported sandbox autosave.")
    return {"snapshot_id": hashlib.sha256(raw).hexdigest(),
            "saved_at_utc": dt.datetime.fromtimestamp(stat.st_mtime, dt.timezone.utc).isoformat(),
            "committed": True, "scenario": scenario}


def run_scenario(unity, scenario, dense=False, body_id=None, sample_limit=60):
    if not unity.is_file():
        raise ValueError("Local Unity editor is unavailable.")
    rows = scenario["rows"]
    if len(rows) > (32 if dense else 16) or sum(len(row["cards"]) for row in rows) > (512 if dense else 256):
        raise ValueError("Visible board exceeds the bounded local simulator.")
    with tempfile.TemporaryDirectory(prefix="order-mcp-") as directory:
        work = Path(directory)
        src, out, log = work / "candidate.json", work / "trace.jsonl", work / "unity.log"
        write_json(src, scenario)
        env = dict(os.environ, ORDER_SCENARIO_INPUT=str(src), ORDER_TRACE_OUTPUT=str(out))
        command = [str(unity), "-batchmode", "-nographics", "-projectPath", str(ROOT),
                   "-executeMethod", "SpellDuel.ScenarioRunner.Run", "-quit", "-logFile", str(log)]
        try:
            result = subprocess.run(command, env=env, stdin=subprocess.DEVNULL,
                                    stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=90, check=False)
        except subprocess.TimeoutExpired as ex:
            raise ValueError("Local candidate simulation timed out.") from ex
        if result.returncode or not out.is_file():
            raise ValueError("Local simulator did not produce a trace; the game may be busy or the save invalid.")
        summary = None
        breaks = []
        impacts = []
        with out.open(encoding="utf-8") as file:
            for line in file:
                record = json.loads(line)
                if record["record"] == "summary":
                    summary = record
                elif record["record"] == "frame":
                    for c in record["contacts"]:
                        if c["brokenMask"]:
                            breaks.append({"tick": record["tick"], **c})
                        if dense and c["closingSpeed"] >= 1.0 and c["a"] > -10 and c["b"] > -10 and len(impacts) < 128:
                            impacts.append({"tick": record["tick"], **c})
        if not summary:
            raise ValueError("Trace summary unavailable.")
        stride = max(1, math.ceil((summary["frames"] - 1) / max(1, sample_limit - 1))) if dense else 240
        samples = []
        with out.open(encoding="utf-8") as file:
            for line in file:
                record = json.loads(line)
                if record["record"] != "frame":
                    continue
                tick = record["tick"]
                if tick % stride and tick != summary["frames"] - 1:
                    continue
                bodies = record["bodies"] if body_id is None else [
                    b for b in record["bodies"] if b["id"] == body_id or b["rootId"] == body_id]
                samples.append({"tick": tick, "bodies": [
                    {"id": b["id"], "root_id": b["rootId"], "position": b["position"],
                     "rotation": b["rotation"], "velocity": b["velocity"]} for b in bodies[:64]]})
        result = {"summary": summary, "sampled_frames": samples, "breaks": breaks}
        if dense:
            result["meaningful_contacts"] = impacts
            result["coordinate_units"] = "meters, m/s; tick rate 120"
        return result


def simulate(folder, unity, request, own):
    side = request["activeSide"]
    visible = request["scenario"]["rows"]
    rows = [r for s in (-1, 1) for r in (own["rows"] if s == side else visible) if r["identity"][0] == s]
    scenario = {"version": VERSION, "title": "Temporary AI simulation", "tick": 0, "rows": rows}
    result = run_scenario(unity, scenario)
    fresh = current_turn(folder)
    result["turn_still_current"] = fresh.get("status") == "waiting" and fresh.get("turnId") == request["turnId"]
    return result


def simulate_current(folder, unity, arguments):
    if set(arguments) - {"snapshot_id", "body_id", "sample_limit"}:
        raise ValueError("Invalid sandbox inspection arguments.")
    focus = arguments.get("body_id")
    limit = arguments.get("sample_limit", 60)
    if focus is not None and type(focus) is not int or type(limit) is not int or not 2 <= limit <= 120:
        raise ValueError("Invalid body ID or sample limit.")
    observed = current_sandbox(folder)
    expected = arguments.get("snapshot_id")
    if expected is not None and expected != observed["snapshot_id"]:
        raise ValueError("The committed sandbox changed. Call get_current_sandbox again.")
    # Keep outputs modest when requesting all bodies.
    if focus is None:
        limit = min(limit, 60)
    result = run_scenario(unity, observed["scenario"], dense=True, body_id=focus, sample_limit=limit)
    result["snapshot_id"] = observed["snapshot_id"]
    result["saved_at_utc"] = observed["saved_at_utc"]
    try:
        result["snapshot_still_current"] = current_sandbox(folder)["snapshot_id"] == observed["snapshot_id"]
    except (ValueError, OSError):
        result["snapshot_still_current"] = False
    return result


def dispatch_tool(name, arguments, folder, unity):
    if not isinstance(arguments, dict):
        raise ValueError("Tool arguments must be an object.")
    if name == "get_current_sandbox":
        if arguments:
            raise ValueError("get_current_sandbox takes no arguments.")
        return current_sandbox(folder)
    if name == "simulate_current":
        return simulate_current(folder, unity, arguments)
    request = current_turn(folder)
    if name == "get_turn":
        if arguments:
            raise ValueError("get_turn takes no arguments.")
        return request
    if name not in ("submit_turn", "simulate_candidate") or set(arguments) != {"turn_id", "rows"}:
        raise ValueError("Unknown tool or invalid arguments.")
    own = validate_rows(request, arguments["turn_id"], arguments["rows"])
    if name == "submit_turn":
        return submit(folder, request, own)
    return simulate(folder, unity, request, own)


def rpc(message, folder, unity):
    if not isinstance(message, dict) or message.get("jsonrpc") != "2.0":
        return {"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Invalid Request"}}
    method, ident = message.get("method"), message.get("id")
    if "id" not in message:
        return None  # notifications have no response
    params = message.get("params", {})
    try:
        if method == "initialize":
            supported = {"2024-11-05", "2025-03-26", "2025-06-18", "2025-11-25"}
            version = params.get("protocolVersion")
            result = {"protocolVersion": version if version in supported else "2025-03-26",
                      "capabilities": {"tools": {}}, "serverInfo": {"name": "order-local", "version": "1.0.0"}}
        elif method == "ping":
            result = {}
        elif method == "tools/list":
            result = {"tools": TOOLS}
        elif method == "tools/call":
            try:
                value = dispatch_tool(params.get("name"), params.get("arguments", {}), folder, unity)
                result = {"content": [{"type": "text", "text": json.dumps(value, ensure_ascii=False, allow_nan=False)}]}
            except (ValueError, TypeError, KeyError, OSError, json.JSONDecodeError) as ex:
                result = {"isError": True, "content": [{"type": "text", "text": str(ex)}]}
        else:
            return {"jsonrpc": "2.0", "id": ident, "error": {"code": -32601, "message": "Method not found"}}
        return {"jsonrpc": "2.0", "id": ident, "result": result}
    except (ValueError, TypeError, KeyError, AttributeError):
        return {"jsonrpc": "2.0", "id": ident, "error": {"code": -32602, "message": "Invalid params"}}


def project_unity(root: Path) -> Path:
    versions = [
        line.split(":", 1)[1].strip()
        for line in (root / "ProjectSettings/ProjectVersion.txt").read_text().splitlines()
        if line.startswith("m_EditorVersion:")
    ]
    if len(versions) != 1 or not re.fullmatch(r"[0-9]+\.[0-9]+\.[0-9]+[abfp][0-9]+", versions[0]):
        raise ValueError("Invalid project's Unity editor version.")
    return Path("/Applications/Unity/Hub/Editor") / versions[0] / "Unity.app/Contents/MacOS/Unity"



def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--exchange-dir", type=Path, default=DEFAULT_EXCHANGE,
                        help="Owner-configured local exchange folder; never passed through tool arguments.")
    parser.add_argument("--unity", type=Path,
                        help="Owner-configured Unity executable (default from ProjectVersion.txt); never passed through tool arguments.")
    parser.add_argument("--call", choices=[tool["name"] for tool in TOOLS],
                        help="Optional one-shot CLI instead of stdio MCP. JSON arguments read from stdin.")
    args = parser.parse_args()
    try:
        unity = (args.unity if args.unity is not None else project_unity(ROOT)).resolve()
    except (ValueError, OSError) as ex:
        parser.error(f"Cannot select the project Unity editor: {ex}")
    folder = args.exchange_dir.resolve()
    if args.call:
        try:
            data = sys.stdin.read(MAX_BYTES + 1)
            if len(data) > MAX_BYTES:
                raise ValueError("Oversized input.")
            print(json.dumps(dispatch_tool(args.call, json.loads(data or "{}"), folder, unity), ensure_ascii=False))
        except (ValueError, OSError, TypeError, KeyError, json.JSONDecodeError) as ex:
            print(json.dumps({"error": str(ex)}, ensure_ascii=False))
            return 1
        return 0
    for line in sys.stdin:
        if len(line) > MAX_BYTES:
            print(json.dumps({"jsonrpc": "2.0", "id": None, "error": {"code": -32600, "message": "Oversized request"}}), flush=True)
            continue
        try:
            response = rpc(json.loads(line), folder, unity)
        except json.JSONDecodeError:
            response = {"jsonrpc": "2.0", "id": None, "error": {"code": -32700, "message": "Parse error"}}
        if response is not None:
            print(json.dumps(response, ensure_ascii=False, allow_nan=False), flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
