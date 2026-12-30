"""Source contract: build and exercise exact image in the existing hosted room job."""
from pathlib import Path
import unittest
import yaml

ROOT = Path(__file__).resolve().parents[3]
WORKFLOW = ROOT / '.github/workflows/order-room-rust-core.yml'
RELEASE = ROOT / 'Backend/order-room-rust/release'
BASE_DIGEST = 'sha256:8ecf205d1da0963036b80808e1d91b2a92c6eb305ecf9e663b5b4934e33d0f1f'

class ImageCIContract(unittest.TestCase):
    def test_existing_job_gates_image_before_artifact_upload(self):
        data = yaml.safe_load(WORKFLOW.read_text())
        self.assertEqual(list(data['jobs']), ['room-core'])
        steps = data['jobs']['room-core']['steps']
        names = [s.get('name') for s in steps]
        native = names.index('Compiled loopback process and standard MCP client smoke')
        package = names.index('Package exact smoke-tested release executable')
        image = names.index('Build and smoke exact release image on isolated network')
        upload = next(i for i,s in enumerate(steps) if s.get('uses','').startswith('actions/upload-artifact@'))
        self.assertLess(native, package); self.assertLess(package, image); self.assertLess(image, upload)
        self.assertEqual(steps[image]['env']['ORDER_ROOM_BASE_DIGEST'], BASE_DIGEST)
        self.assertNotIn('continue-on-error',steps[image]); self.assertNotIn('if',steps[image])

    def test_exact_package_and_no_public_network(self):
        script = (RELEASE/'hosted_image_smoke.sh').read_text()
        for token in ('sha256sum --check SHA256SUMS', 'order-room-built.sha256', 'git rev-parse HEAD^{tree}', '--network=none', '--platform linux/amd64', '--internal', '--subnet', '--read-only', '--cap-drop ALL', '--security-opt no-new-privileges', '--production-pod', 'ORDER_ROOM_PRODUCTION_STORE=memory', 'docker image inspect', 'docker inspect', 'docker network inspect', 'trap cleanup EXIT'):
            self.assertIn(token, script)
        for token in ('docker push', '--privileged', '--network host', '--publish', '-p 8080', 'kubectl', 'docker login'):
            self.assertNotIn(token,script)

    def test_smoke_uses_only_explicit_private_test_address_and_real_routes(self):
        smoke=(RELEASE/'container_smoke.py').read_text()
        for token in ('ipaddress.IPv4Address', 'http.client.HTTPConnection', 'order.bezrabotnyi.com', '/healthz', '/v1/rooms', 'https://spellduel.bezrabotnyi.com', '/mcp', '/admin', 'protocol', '8081'):
            self.assertIn(token,smoke)
        self.assertNotIn('https://order.bezrabotnyi.com',smoke)

if __name__=='__main__': unittest.main()
