"""Synthetic authority cutover/rollback evidence, never a production probe.

The Python fixture can call internal drain methods on the very Rooms object
served over HTTP. The Rust executable intentionally has no live status/admin
route. This test proves why a fresh authority's empty state is not a gate,
not how to inspect or drain an existing production process.
"""
from contextlib import contextmanager
import http.client
import json
import os
from pathlib import Path
import socket
import subprocess
import sys
import tempfile
import threading
import time
from urllib.parse import urlencode

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "order-room"))
from server import BoundedServer, IDLE_TTL, Rooms, TURN_SECONDS

VERSION = {"protocol": 2, "engineVersion": "7.0", "physicsVersion": "7.0"}
DIRECTORY = "/v1/rooms?" + urlencode(VERSION)


def request_http(port, method, path, body=None, token=None):
    connection = http.client.HTTPConnection("127.0.0.1", port, timeout=1)
    headers = {"Authorization": f"Bearer {token}"} if token else {}
    if body is not None:
        body = json.dumps(body).encode()
        headers["Content-Type"] = "application/json"
    try:
        connection.request(method, path, body, headers)
        response = connection.getresponse()
        return response.status, json.loads(response.read())
    finally:
        connection.close()


def create(port):
    status, host = request_http(port, "POST", "/v1/rooms", {**VERSION, "isPublic": False})
    assert status == 201
    return "/v1/rooms/" + host["state"]["code"], host["token"]


@contextmanager
def python_fixture(rooms):
    # The test owns this unique loopback server and exact in-memory instance.
    with BoundedServer(("127.0.0.1", 0), rooms=rooms) as server:
        assert server.rooms is rooms
        thread = threading.Thread(target=server.serve_forever,
                                  kwargs={"poll_interval": 0.02})
        thread.start()
        try:
            yield server.server_address[1]
        finally:
            server.shutdown()
            thread.join(timeout=3)
            assert not thread.is_alive()


def python_zero_gate():
    stamp = [100_000_000]
    authority = Rooms(clock=lambda: stamp[0])
    with python_fixture(authority) as old:
        waiting, waiting_token = create(old)
        active, active_token = create(old)
        status, _ = request_http(old, "POST", active + "/join", VERSION)
        assert status == 200
        assert request_http(old, "GET", DIRECTORY) == (200, {"rooms": []})
        gate = authority.set_draining(True)
        assert gate == dict(draining=True, retained=2, waiting=1, planning=1,
                            finished=0, ready_for_restart=False)
        assert request_http(old, "POST", "/v1/rooms", VERSION)[0] == 503
        # A newly started empty instance can also report draining/zero. It cannot
        # authorize replacing the older authority or recover its real bearer.
        fresh = Rooms(clock=lambda: stamp[0])
        assert fresh.set_draining(True)["ready_for_restart"]
        with python_fixture(fresh) as wrong:
            assert request_http(wrong, "GET", waiting, token=waiting_token)[0] == 404
        assert request_http(old, "GET", waiting, token=waiting_token)[0] == 200
        assert request_http(old, "GET", active, token=active_token)[0] == 200

        stamp[0] += TURN_SECONDS * 1000
        assert authority.maintenance_status() == dict(
            draining=True, retained=2, waiting=1, planning=0, finished=1,
            ready_for_restart=False)
        # A normal retained-room read renews idle retention even during drain.
        assert request_http(old, "GET", waiting, token=waiting_token)[0] == 200
        stamp[0] += (IDLE_TTL - TURN_SECONDS) * 1000
        gate = authority.maintenance_status()
        assert gate == dict(draining=True, retained=1, waiting=1, planning=0,
                            finished=0, ready_for_restart=False)
        stamp[0] += TURN_SECONDS * 1000
        assert authority.maintenance_status() == dict(
            draining=True, retained=0, waiting=0, planning=0, finished=0,
            ready_for_restart=True)
        assert request_http(old, "POST", "/v1/rooms", VERSION)[0] == 503
        for path, token in ((waiting, waiting_token), (active, active_token)):
            assert request_http(old, "GET", path, token=token)[0] == 404


def require_free_port():
    with socket.socket() as sock:
        sock.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
        sock.bind(("127.0.0.1", 8080))


def owns_only_expected_listener(pid):
    # Linux hosted CI: identify exact child's listeners before sending any HTTP.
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
    expected = {("tcp", "0100007F", 8080)}
    assert listeners <= expected, "synthetic child opened an unexpected listener"
    return listeners == expected


@contextmanager
def rust_fixture(binary, store):
    require_free_port()
    with tempfile.TemporaryFile() as logs:
        proc = subprocess.Popen(
            [str(binary)], env={"ORDER_ROOM_PRIVATE_LOCAL_STORE": str(store),
                                "LANG": "C.UTF-8"},
            cwd=store, stdout=logs, stderr=logs,
        )
        try:
            deadline = time.monotonic() + 4
            while time.monotonic() < deadline:
                assert proc.poll() is None, "synthetic child failed to start"
                try:
                    if owns_only_expected_listener(proc.pid) and request_http(
                            8080, "GET", "/healthz") == (200, {"ok": True, "protocol": 2}):
                        break
                except (FileNotFoundError, ConnectionError):
                    pass
                time.sleep(0.03)
            else:
                raise AssertionError("synthetic child not ready")
            yield 8080
        finally:
            # This fixture is about retained authority, not signal graceful
            # shutdown; never signal any child except this one.
            if proc.poll() is None:
                proc.terminate()
                try:
                    proc.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    proc.kill()
                    proc.wait(timeout=3)
                    raise AssertionError("synthetic child failed to exit")
            assert proc.returncode in (0, -15), "synthetic child exited unexpectedly"
            require_free_port()


def rust_rollback_requires_same_authority(binary):
    with tempfile.TemporaryDirectory(prefix="order-cutover-") as directory:
        store = Path(directory) / "rust"
        store.mkdir(mode=0o700)
        with rust_fixture(binary, store) as old:
            path, token = create(old)
            assert request_http(old, "GET", DIRECTORY) == (200, {"rooms": []})
            assert request_http(old, "GET", path, token=token)[0] == 200
        # Simulated rollback to the other runtime does not import the private
        # Rust store and cannot serve this acknowledged synthetic room.
        replacement = Rooms()
        assert replacement.set_draining(True)["ready_for_restart"]
        with python_fixture(replacement) as new:
            assert request_http(new, "GET", DIRECTORY) == (200, {"rooms": []})
            assert request_http(new, "GET", path, token=token)[0] == 404
        # Same approved synthetic Rust store retains the actual capability;
        # reopening it after the fake rollback is not data-loss acceptance.
        with rust_fixture(binary, store) as restored:
            status, state = request_http(restored, "GET", path, token=token)
            assert status == 200 and state["status"] == "waiting"


if __name__ == "__main__":
    assert len(sys.argv) == 2, "provide the compiled room binary"
    python_zero_gate()
    rust_rollback_requires_same_authority(Path(sys.argv[1]).resolve(strict=True))
    print("synthetic same-authority zero gate and retained-room rollback refusal pass")
