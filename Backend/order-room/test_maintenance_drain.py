"""Synthetic lifecycle contract for a future in-process maintenance control."""
import json
import threading
import unittest

from server import IDLE_TTL, RequestError, Rooms, TURN_SECONDS, empty_scenario
from test_server import VERSION


def scene(side):
    return empty_scenario(side, VERSION["engineVersion"], VERSION["physicsVersion"])


class MaintenanceDrainTests(unittest.TestCase):
    def setUp(self):
        self.now = 100000000
        self.rooms = Rooms(clock=lambda: self.now)

    def create(self, listed):
        return self.rooms.create({**VERSION, "isPublic": listed})

    def code(self, host):
        return host["state"]["code"]

    def expect_status(self, status, call, *args):
        with self.assertRaises(RequestError) as error:
            call(*args)
        self.assertEqual(error.exception.status, status)

    def finish(self, host, guest):
        code = self.code(host)
        revision = guest["state"]["revision"]
        first = self.rooms.submit(code, guest["token"], dict(revision=revision, scenario=scene(1)))
        self.assertEqual(first["status"], "planning")
        self.assertEqual((first["blue"], first["amber"], first["transcriptHash"]), ("", "", ""))
        end = self.rooms.submit(code, host["token"], dict(revision=revision, scenario=scene(-1)))
        self.assertEqual(end["status"], "finished")
        result = dict(transcriptHash=end["transcriptHash"], verdict="Draw")
        self.rooms.result(code, host["token"], result)
        self.assertEqual(self.rooms.result(code, guest["token"], result)["resultState"], "agreed")
        self.assertEqual(self.rooms.get(code, host["token"])["transcriptHash"], end["transcriptHash"])
        return end

    def test_drain_preserves_existing_private_public_and_active_rooms(self):
        active = self.create(False)
        active_guest = self.rooms.join(self.code(active), VERSION)
        private_waiting = self.create(False)
        public_waiting = self.create(True)
        self.assertEqual(self.rooms.maintenance_status(), dict(draining=False, retained=3,
                         waiting=2, planning=1, finished=0, ready_for_restart=False))
        self.assertEqual(self.rooms.set_draining(True), dict(draining=True, retained=3,
                         waiting=2, planning=1, finished=0, ready_for_restart=False))
        for listed in (True, False):
            self.expect_status(503, self.create, listed)
        self.assertEqual([r["code"] for r in self.rooms.list_open(VERSION)], [self.code(public_waiting)])
        self.assertEqual(self.rooms.get(self.code(private_waiting), private_waiting["token"])["status"], "waiting")
        # A prior room's code and bearer remain usable; new creation alone is stopped.
        private_guest = self.rooms.join(self.code(private_waiting), VERSION)
        public_guest = self.rooms.join(self.code(public_waiting), VERSION)
        self.assertEqual(self.rooms.get(self.code(active), active["token"])["deadlineUnixMs"],
                         active_guest["state"]["deadlineUnixMs"])
        self.expect_status(403, self.rooms.get, self.code(active), public_waiting["token"])
        for host, guest in ((active, active_guest), (private_waiting, private_guest), (public_waiting, public_guest)):
            self.finish(host, guest)
        status = self.rooms.maintenance_status()
        self.assertEqual(status, dict(draining=True, retained=3, waiting=0, planning=0,
                                      finished=3, ready_for_restart=False))
        # The aggregate is internal and has no room identifying data or token.
        for room in (active, private_waiting, public_waiting):
            self.assertNotIn(self.code(room), json.dumps(status))
            self.assertNotIn(room["token"], json.dumps(status))
        self.assertEqual(self.rooms.set_draining(False), {**status, "draining": False})
        self.create(False)
        self.assertEqual(self.rooms.maintenance_status()["retained"], 4)

    def test_finished_and_polled_private_rooms_hold_restart_gate(self):
        active = self.create(False)
        guest = self.rooms.join(self.code(active), VERSION)
        private_waiting = self.create(False)
        self.rooms.set_draining(True)
        self.finish(active, guest)
        self.now += IDLE_TTL * 1000 - 1
        # An existing participant's ordinary authenticated poll extends its room.
        self.rooms.get(self.code(private_waiting), private_waiting["token"])
        self.now += 1
        self.assertEqual(self.rooms.maintenance_status(), dict(draining=True, retained=1,
                         waiting=1, planning=0, finished=0, ready_for_restart=False))
        self.now += IDLE_TTL * 1000
        self.assertEqual(self.rooms.maintenance_status(), dict(draining=True, retained=0,
                         waiting=0, planning=0, finished=0, ready_for_restart=True))
        self.expect_status(503, self.create, True)
        self.assertEqual(self.rooms.set_draining(False), dict(draining=False, retained=0,
                         waiting=0, planning=0, finished=0, ready_for_restart=False))
        self.create(True)

    def test_concurrent_create_is_counted_or_rejected_at_drain_boundary(self):
        barrier = threading.Barrier(2)
        created, rejected, gate, failures = [], [], [], []
        def create():
            try:
                barrier.wait(timeout=3)
                created.append(self.create(True))
            except RequestError as error:
                rejected.append(error.status)
            except Exception as error:
                failures.append(error)
        def drain():
            try:
                barrier.wait(timeout=3)
                gate.append(self.rooms.set_draining(True))
            except Exception as error:
                failures.append(error)
        threads = [threading.Thread(target=create), threading.Thread(target=drain)]
        for thread in threads:
            thread.start()
        for thread in threads:
            thread.join(5)
        self.assertFalse(any(thread.is_alive() for thread in threads))
        self.assertFalse(failures)
        self.assertEqual(len(created) + len(rejected), 1)
        self.assertEqual(len(gate), 1)
        self.assertEqual(gate[0]["retained"], len(created))
        self.assertEqual(gate[0]["ready_for_restart"], not created)
        self.assertTrue(not rejected or rejected == [503])
        self.expect_status(503, self.create, False)

    def test_existing_mcp_grant_can_be_consumed_during_drain(self):
        host = self.create(False)
        challenge = "A" * 43
        self.rooms.set_draining(True)
        grant = self.rooms.issue_mcp_grant(self.code(host), host["token"],
                    dict(confirm=True, side=1, sessionChallenge=challenge))["grant"]
        self.assertEqual(self.rooms.maintenance_status()["waiting"], 1)
        guest = self.rooms.join_mcp(self.code(host), VERSION, grant, challenge)
        self.expect_status(403, self.rooms.join_mcp, self.code(host), VERSION, grant, challenge)
        self.finish(host, guest)
        self.assertEqual(self.rooms.maintenance_status()["retained"], 1)
        self.expect_status(503, self.create, False)

    def test_timeout_status_and_idempotent_toggle(self):
        host = self.create(False)
        guest = self.rooms.join(self.code(host), VERSION)
        self.rooms.set_draining(True)
        self.now += TURN_SECONDS * 1000
        status = self.rooms.maintenance_status()
        self.assertEqual(status, dict(draining=True, retained=1, waiting=0, planning=0,
                         finished=1, ready_for_restart=False))
        self.assertEqual(self.rooms.set_draining(True), status)
        final = self.rooms.get(self.code(host), guest["token"])
        self.assertEqual(final["status"], "finished")
        self.assertEqual((final["blue"], final["amber"]), (scene(-1), scene(1)))
        with self.assertRaises(TypeError):
            self.rooms.set_draining("false")
        self.assertTrue(self.rooms.maintenance_status()["draining"])


if __name__ == "__main__":
    unittest.main()
