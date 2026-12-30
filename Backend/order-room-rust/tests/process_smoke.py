"""CI-only compiled room process acceptance with the existing official MCP client.

No real rooms, accounts, credentials or public endpoint. A synthetic owner and
player exist only in the temporary local data directory. OS termination plus
restart/readback is tested; local graceful transport is independently checked
by shutdown_smoke.py. Neither proves a zero-retained authority drain.
"""
import asyncio
from contextlib import contextmanager
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import time

import httpx
from mcp import ClientSession
from mcp.client.streamable_http import streamable_http_client

from wire_compare import VERSION, scene

ROOM = "http://127.0.0.1:8080"
PLAYER = "http://127.0.0.1:8081/mcp"
TOOLS = {
    "list_rooms", "get_rules", "get_join_challenge", "join_room",
    "get_match", "submit_turn", "get_result",
}
PORTS = (8080, 8081)


def require_free_ports():
    # A conflict fails this isolated test; never terminate anything else.
    holders = []
    try:
        for port in PORTS:
            sock = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
            holders.append(sock)
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            sock.bind(("127.0.0.1", port))
    finally:
        for sock in holders:
            sock.close()


def owned_listeners(pid):
    """Filter Linux proc entries to this exact child's socket inodes only."""
    base = Path("/proc") / str(pid)
    inodes = set()
    for fd in (base / "fd").iterdir():
        try:
            target = os.readlink(fd)
        except FileNotFoundError:
            continue
        if target.startswith("socket:[") and target.endswith("]"):
            inodes.add(target[8:-1])
    listeners = set()
    for family in ("tcp", "tcp6"):
        for row in (base / "net" / family).read_text().splitlines()[1:]:
            fields = row.split()
            # Do not parse or report any socket not owned by this child.
            if fields[9] not in inodes or fields[3] != "0A":
                continue
            address, port = fields[1].split(":")
            listeners.add((family, address, int(port, 16)))
    return listeners


def wait_ready(proc, local_player):
    expected = {("tcp", "0100007F", 8080)}
    if local_player:
        expected.add(("tcp", "0100007F", 8081))
    deadline = time.monotonic() + 10
    with httpx.Client(trust_env=False, timeout=1.0) as client:
        while time.monotonic() < deadline:
            assert proc.poll() is None, "isolated room process exited at startup"
            try:
                listeners = owned_listeners(proc.pid)
            except FileNotFoundError:
                time.sleep(0.05)
                continue
            assert listeners <= expected, "room process owns an unexpected listening socket"
            if listeners == expected:
                # The exact child owns the expected endpoints before any request.
                try:
                    health = client.get(ROOM + "/healthz")
                    if health.status_code == 200 and health.json() == {"ok": True, "protocol": 2}:
                        return
                except httpx.TransportError:
                    pass
            time.sleep(0.05)
    raise AssertionError("isolated room process did not become ready")


@contextmanager
def process(binary, store, local_player=False):
    require_free_ports()
    # Launch the absolute compiled binary with only fixture-owned storage
    # and a deterministic locale. Do not inherit unrelated runner variables.
    env = {"ORDER_ROOM_PRIVATE_LOCAL_STORE": str(store), "LANG": "C.UTF-8"}
    command = [str(binary)] + (["--local-player"] if local_player else [])
    with tempfile.TemporaryFile() as logs:
        proc = subprocess.Popen(command, env=env, cwd=store, stdout=logs, stderr=logs)
        try:
            wait_ready(proc, local_player)
            yield
        finally:
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait(timeout=5)
                    raise AssertionError("isolated child exceeded bounded OS termination")
            assert proc.returncode == 0, "isolated child did not exit gracefully"
            require_free_ports()


async def http(client, method, path, body=None, token=None, status=200):
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    response = await client.request(method, ROOM + path, json=body, headers=headers)
    assert response.status_code == status, "unexpected synthetic room HTTP status"
    assert response.headers.get("Cache-Control") == "no-store"
    return response.json()


async def tool(client, name, args=None, error=False):
    result = await client.call_tool(name, args or {})
    assert bool(result.isError) == error, "unexpected synthetic SDK tool status"
    if error:
        return None
    assert isinstance(result.structuredContent, dict), "SDK structured result missing"
    return result.structuredContent


async def run(binary):
    # The standard SDK client must reach only the local test endpoint even
    # if the runner happens to supply proxy settings.
    os.environ["NO_PROXY"] = os.environ["no_proxy"] = "127.0.0.1,localhost"
    with tempfile.TemporaryDirectory(prefix="order-rust-process-") as root:
        first_store = Path(root) / "default"
        first_store.mkdir(mode=0o700)
        player_store = Path(root) / "player"
        player_store.mkdir(mode=0o700)
        async with httpx.AsyncClient(trust_env=False, timeout=4.0) as client:
            # Default process owns only the room listener. Restart the exact
            # private temporary store and confirm its ordinary host capability.
            with process(binary, first_store):
                host = await http(client, "POST", "/v1/rooms", VERSION, status=201)
                code = host["state"]["code"]
                owner = host["token"]
            with process(binary, first_store):
                restored = await http(client, "GET", f"/v1/rooms/{code}", token=owner)
                assert restored["code"] == code
                assert restored["status"] == "waiting"

            # Explicit local-player mode: ordinary standard MCP library, not
            # a fabricated HTTP/JSON-RPC client. Same registry as browser API.
            with process(binary, player_store, local_player=True):
                host = await http(client, "POST", "/v1/rooms",
                    {**VERSION, "isPublic": True, "roomName": "Synthetic smoke"}, status=201)
                code = host["state"]["code"]
                owner = host["token"]
                path = f"/v1/rooms/{code}"
                async with streamable_http_client(PLAYER) as (read, write, _):
                    async with ClientSession(read, write) as agent:
                        await agent.initialize()
                        listed = await agent.list_tools()
                        assert {item.name for item in listed.tools} == TOOLS
                        assert (await tool(agent, "get_rules"))["protocol"] == 2
                        rooms = await tool(agent, "list_rooms", {
                            "protocol": VERSION["protocol"],
                            "engine_version": VERSION["engineVersion"],
                            "physics_version": VERSION["physicsVersion"],
                        })
                        assert code in {room["code"] for room in rooms["rooms"]}
                        await tool(agent, "get_match", error=True)
                        challenge = (await tool(agent, "get_join_challenge"))["sessionChallenge"]
                        grant = await http(client, "POST", path + "/mcp-grant",
                            {"confirm": True, "side": 1, "sessionChallenge": challenge},
                            token=owner, status=201)
                        joined = await tool(agent, "join_room", {
                            "room_code": code, "consent_grant": grant["grant"],
                            "protocol": VERSION["protocol"],
                            "engine_version": VERSION["engineVersion"],
                            "physics_version": VERSION["physicsVersion"],
                        })
                        assert joined["side"] == 1 and "token" not in joined
                        revision = joined["state"]["revision"]
                        assert joined["state"]["status"] == "planning"
                        assert (await http(client, "GET", path, token=owner))["status"] == "planning"
                        committed = await tool(agent, "submit_turn", {"revision": revision, "scenario": scene(1)})
                        assert committed["state"]["amberReady"]
                        assert committed["state"]["blue"] == committed["state"]["amber"] == ""
                        final = await http(client, "POST", path + "/turn",
                            {"revision": revision, "scenario": scene(-1)}, token=owner)
                        assert final["status"] == "finished"
                        result = await tool(agent, "get_result")
                        assert result["transcriptHash"] == final["transcriptHash"]
                        assert result["serverAuthoritative"] is False
                        transcript = final["transcriptHash"]

            # A normal default-mode restart still owns only port 8080.
            # The durable transcript survives, but private MCP is not enabled.
            with process(binary, player_store):
                restored = await http(client, "GET", path, token=owner)
                assert restored["status"] == "finished"
                assert restored["transcriptHash"] == transcript
    print("compiled default/local SDK process smoke: 7 tools, shared room, loopback only, restart readback and bounded OS termination pass")


if __name__ == "__main__":
    assert len(sys.argv) == 2, "provide the compiled room binary"
    binary = Path(sys.argv[1]).resolve(strict=True)
    asyncio.run(asyncio.wait_for(run(binary), timeout=80))
