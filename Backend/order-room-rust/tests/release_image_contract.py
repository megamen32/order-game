"""Synthetic release packaging and staging contracts; no image build or cluster access."""
from pathlib import Path
import hashlib
import importlib.util
import json
import tempfile
import unittest
import yaml

ROOT = Path(__file__).resolve().parents[1]
RELEASE = ROOT / 'release'
TREE = 'a' * 40
DIGEST = 'b' * 64
RUN = '12345'

def sha(data): return hashlib.sha256(data).hexdigest()

def load_verifier():
    spec = importlib.util.spec_from_file_location('release_verifier', RELEASE / 'verify_release.py')
    mod = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(mod)
    return mod

class ReleaseContract(unittest.TestCase):
    def test_exact_artifact_binding_and_hash_mismatch(self):
        mod = load_verifier()
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            binary = folder/'order-room-core'; binary.write_bytes(b'fake fixture')
            binary.chmod(0o555)
            digest = sha(binary.read_bytes())
            manifest = {'schema': 1, 'profile': 'release', 'target': 'x86_64-unknown-linux-gnu',
                        'checkout_tree_sha': TREE, 'run_id': RUN,
                        'binary': {'path': binary.name, 'bytes': binary.stat().st_size, 'sha256': digest},
                        'elf': {'interpreter': '/lib64/ld-linux-x86-64.so.2', 'needed': ['libc.so.6'], 'minimum_glibc': '2.34'}}
            mf = folder/'manifest.json'; mf.write_text(json.dumps(manifest))
            (folder/'SHA256SUMS').write_text(f'{digest}  {binary.name}\n{sha(mf.read_bytes())}  manifest.json\n')
            self.assertEqual(mod.verify_artifact(folder, TREE, digest, RUN, '2.41'), manifest)
            for tree, expected, run, libc in [(DIGEST[:40], digest, RUN, '2.41'), (TREE, DIGEST, RUN, '2.41'), (TREE, digest, '9', '2.41'), (TREE,digest,RUN,'2.33')]:
                with self.assertRaises(ValueError): mod.verify_artifact(folder, tree, expected, run, libc)
            binary.chmod(0o755); binary.write_bytes(b'modified payload')
            with self.assertRaises(ValueError): mod.verify_artifact(folder, TREE, digest, RUN, '2.41')

    def test_packaging_uses_pinned_existing_base_no_build_network_or_default_production(self):
        docker = (RELEASE/'Dockerfile').read_text()
        self.assertIn('FROM docker.io/library/python:3.13-slim@${ORDER_ROOM_BASE_DIGEST}', docker)
        self.assertIn('verify_release.py', docker)
        self.assertIn('ORDER_ROOM_EXPECTED_BINARY_SHA256', docker)
        self.assertIn('ORDER_ROOM_EXPECTED_TREE', docker)
        self.assertIn('USER 10001:10001', docker)
        self.assertNotIn('cargo ', docker)
        self.assertNotIn('apt-get', docker)
        self.assertNotIn('pip install', docker)
        self.assertNotIn('--production-pod', docker)
        self.assertNotIn('curl ', docker)

    def test_staged_zero_replicas_no_service_route_storage_or_public_listener(self):
        docs = list(yaml.safe_load_all((RELEASE/'k8s-rust-stage.yaml.example').read_text()))
        self.assertEqual({d['kind'] for d in docs}, {'Namespace','Deployment','NetworkPolicy'})
        dep = next(d for d in docs if d['kind']=='Deployment')
        self.assertEqual(dep['spec']['replicas'],0)
        self.assertEqual(dep['spec']['strategy']['type'],'Recreate')
        self.assertNotEqual(dep['metadata']['namespace'],'order-game')
        self.assertNotEqual(dep['spec']['selector']['matchLabels']['app'],'order-room')
        pod=dep['spec']['template']['spec']; con=pod['containers'][0]
        self.assertEqual(con['args'],['--production-pod'])
        env={v['name']:v for v in con['env']}
        self.assertEqual(env['ORDER_ROOM_POD_IP']['valueFrom']['fieldRef']['fieldPath'],'status.podIP')
        self.assertEqual(env['ORDER_ROOM_PROBE_HOST']['value'],'order.bezrabotnyi.com')
        self.assertEqual(env['ORDER_ROOM_PRODUCTION_STORE']['value'],'memory')
        self.assertNotIn('ORDER_ROOM_PRIVATE_LOCAL_STORE',env)
        self.assertEqual(con['ports'],[{'name':'http','containerPort':8080}])
        self.assertNotIn('volumes',pod)
        self.assertFalse(pod['automountServiceAccountToken'])
        self.assertEqual(pod['securityContext']['runAsUser'],10001)
        self.assertTrue(con['securityContext']['readOnlyRootFilesystem'])
        for probe,period in [('readinessProbe',5),('livenessProbe',10)]:
            self.assertEqual(con[probe]['periodSeconds'],period)
            self.assertEqual(con[probe]['httpGet'],{'path':'/healthz','port':'http','httpHeaders':[{'name':'Host','value':'order.bezrabotnyi.com'}]})
        policy=next(d for d in docs if d['kind']=='NetworkPolicy')
        self.assertEqual(policy['spec']['ingress'],[]); self.assertEqual(policy['spec']['egress'],[])

if __name__=='__main__': unittest.main()
