import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]


class ProductionRuntimeReference(unittest.TestCase):
    def test_strict_profile_is_wired_to_actual_room_listener(self):
        main = (ROOT / "src/main.rs").read_text()
        self.assertIn("LaunchProfile::select(", main)
        self.assertIn("TcpListener::bind(profile.room_bind())", main)
        self.assertIn("router_with_registry(profile.strict_pod(),", main)
        self.assertIn("if profile.local_player()", main)

    def test_operator_configuration_is_explicit(self):
        main = (ROOT / "src/main.rs").read_text()
        for name in ("ORDER_ROOM_POD_IP", "ORDER_ROOM_PROBE_HOST",
                     "ORDER_ROOM_PRODUCTION_STORE", "ORDER_ROOM_PRIVATE_LOCAL_STORE"):
            self.assertIn(name, main)

    def test_validator_and_router_share_exact_host_predicate(self):
        http = (ROOT / "src/http.rs").read_text()
        self.assertIn("launch_profile::approved_room_host", http)
        self.assertIn("is_some_and(approved_room_host)", http)


if __name__ == "__main__":
    unittest.main()
