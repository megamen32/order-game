"""CI-only local graceful transport shutdown on the exact compiled room binary.

Not a live authority drain. A synthetic durable store, exact child listener
ownership and in-flight HTTP bodies demonstrate the transport boundary only.
"""
import contextlib
import http.client
import json
import os
from pathlib import Path
import signal
import socket
import subprocess
import sys
import tempfile
import time

PORTS = (8080, 8081)
VERSION = {"protocol": 2, "engineVersion": "7.0", "physicsVersion": "7.0"}
BODY = json.dumps(VERSION).encode()


def free_ports():
    with contextlib.ExitStack() as stack:
        for port in PORTS:
            sock = stack.enter_context(socket.socket())
            sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
            sock.bind(("127.0.0.1", port))


def owned_listeners(pid):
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
            if fields[9] in inodes and fields[3] == "0A":
                address, port = fields[1].split(":")
                listeners.add((family, address, int(port, 16)))
    return listeners


def request_http(method, path, body=None, token=None):
    connection = http.client.HTTPConnection("127.0.0.1", 8080, timeout=1)
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    if body is not None:
        headers["Content-Type"] = "application/json"
    try:
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        return response.status, json.loads(response.read())
    finally:
        connection.close()


def wait_until(proc, predicate, why, seconds=4):
    deadline = time.monotonic() + seconds
    while time.monotonic() < deadline:
        assert proc.poll() is None, f"{why}: premature process exit {proc.returncode}"
        try:
            if predicate():
                return
        except (FileNotFoundError, ConnectionError, OSError):
            pass
        time.sleep(0.03)
    raise AssertionError(why)


@contextlib.contextmanager
def process(binary, store, local_player):
    free_ports()
    cmd = [str(binary)] + (["--local-player"] if local_player else [])
    expected = {("tcp", "0100007F", 8080)}
    if local_player:
        expected.add(("tcp", "0100007F", 8081))
    with tempfile.TemporaryFile() as logs:
        proc = subprocess.Popen(
            cmd, env={"ORDER_ROOM_PRIVATE_LOCAL_STORE": str(store), "LANG": "C.UTF-8"},
            cwd=store, stdout=logs, stderr=logs,
        )
        try:
            def ready():
                listeners = owned_listeners(proc.pid)
                assert listeners <= expected, "unexpected listener on isolated child"
                return listeners == expected and request_http("GET", "/healthz") == (
                    200, {"ok": True, "protocol": 2})
            wait_until(proc, ready, "isolated process not ready")
            yield proc
        finally:
            # Never signal unrelated processes or test a live store.
            if proc.poll() is None:
                proc.kill()
                proc.wait(timeout=3)
            free_ports()


@contextlib.contextmanager
def pending_post(path):
    with socket.create_connection(("127.0.0.1", 8080), timeout=2) as sock:
        sock.sendall((
            f"POST {path} HTTP/1.1\r\nHost: 127.0.0.1:8080\r\n"
            f"Content-Type: application/json\r\nContent-Length: {len(BODY)}\r\n"
            "Expect: 100-continue\r\nConnection: close\r\n\r\n"
        ).encode())
        head = b""
        while not head.endswith(b"\r\n\r\n"):
            chunk = sock.recv(1)
            assert chunk and len(head) < 1024, "missing interim response"
            head += chunk
        assert head.startswith(b"HTTP/1.1 100 "), "request handler did not accept body"
        yield sock


def finish(sock):
    sock.sendall(BODY)
    with http.client.HTTPResponse(sock) as response:
        response.begin()
        return response.status, json.loads(response.read())


def check(binary, store, local_player):
    with process(binary, store, local_player) as proc:
        status, host = request_http("POST", "/v1/rooms", BODY)
        assert status == 201
        room = "/v1/rooms/" + host["state"]["code"]
        owner = host["token"]
        # The HTTP body reader has started on both connections. Shutdown must
        # stop creating rooms but let a retained room's accepted join complete.
        with pending_post("/v1/rooms") as create, pending_post(room + "/join") as join:
            proc.send_signal(signal.SIGTERM)
            wait_until(proc, lambda: not owned_listeners(proc.pid),
                       "shutdown did not close every owned listener while requests were active")
            status, body = finish(create)
            assert status == 503 and body["error"] == "room creation paused for maintenance"
            status, joined = finish(join)
            assert status == 200 and joined["state"]["status"] == "planning"
            guest = joined["token"]
        assert proc.wait(timeout=5) == 0, "graceful exit must not be a signal death"

    # The acknowledged in-flight join must survive a fresh child using the
    # exact fixture store. This proves transport shutdown, not zero retained.
    with process(binary, store, local_player) as proc:
        for token in (owner, guest):
            status, view = request_http("GET", room, token=token)
            assert status == 200 and view["status"] == "planning"
        proc.send_signal(signal.SIGTERM)
        assert proc.wait(timeout=5) == 0, "idle graceful exit failed"


def run(binary):
    with tempfile.TemporaryDirectory(prefix="order-graceful-") as root:
        for mode in (False, True):
            store = Path(root) / ("player" if mode else "default")
            store.mkdir(mode=0o700)
            check(binary, store, mode)
    print("local graceful transport: both profiles, retained join, creation pause and restart readback pass")


if __name__ == "__main__":
    assert len(sys.argv) == 2, "provide the compiled room binary"
    run(Path(sys.argv[1]).resolve(strict=True))
