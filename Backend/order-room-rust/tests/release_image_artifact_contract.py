"""Synthetic image receipt and exact smoke-tested artifact publication contract."""
from pathlib import Path
import hashlib
import io
import tarfile
import importlib.util
import json
import tempfile
import subprocess
import sys
import unittest
import yaml

ROOT=Path(__file__).resolve().parents[3]
RELEASE=ROOT/'Backend/order-room-rust/release'
CONFIG=json.dumps({'architecture':'amd64','os':'linux','config':{'User':'10001:10001','Entrypoint':['/opt/order-room/release/order-room-core']}},sort_keys=True).encode()
IMAGE='sha256:'+hashlib.sha256(CONFIG).hexdigest()
BASE='sha256:'+'2'*64
TREE='3'*40
SOURCE='4'*40
BINARY='5'*64


def load_module():
    spec=importlib.util.spec_from_file_location('image_manifest', RELEASE/'image_manifest.py')
    mod=importlib.util.module_from_spec(spec);spec.loader.exec_module(mod);return mod

class ImageArtifactContract(unittest.TestCase):
    def test_receipt_binds_archive_bytes_to_exact_tested_image(self):
        mod=load_module()
        with tempfile.TemporaryDirectory() as temp:
            archive=Path(temp)/'order-room-production-image.tar.gz'
            with tarfile.open(archive,'w:gz') as saved:
                for name,data in [('manifest.json',json.dumps([{'Config':'config.json','Layers':['layer.tar']}]).encode()),('config.json',CONFIG),('layer.tar',b'fictional image layer')]:
                    entry=tarfile.TarInfo(name); entry.size=len(data); saved.addfile(entry,io.BytesIO(data))
            info=mod.image_manifest(archive,IMAGE,BASE,'amd64',BINARY,TREE,SOURCE,'123','1')
            self.assertEqual(info['image_id'],IMAGE)
            self.assertEqual(info['base_digest'],BASE)
            self.assertEqual(info['architecture'],'amd64')
            self.assertEqual(info['binary_sha256'],BINARY)
            self.assertEqual(info['checkout_tree_sha'],TREE)
            self.assertEqual(info['checkout_sha'],SOURCE)
            self.assertEqual(info['run_id'],'123')
            self.assertEqual(info['run_attempt'],'1')
            self.assertEqual(info['archive'],{'path':archive.name,'bytes':archive.stat().st_size,'sha256':hashlib.sha256(archive.read_bytes()).hexdigest()})
            receipt=Path(temp)/'image.json'
            # The classic config-ID helper is still exact, but hosted CLI must
            # carry the actual platform manifest and running container identity.
            self.assertEqual(info['config_digest'],IMAGE)
            self.assertIsNone(info['selected_manifest_digest'])
            classic=subprocess.run([sys.executable,str(RELEASE/'image_manifest.py'),str(archive),str(receipt),IMAGE,BASE,'amd64',BINARY,TREE,SOURCE,'123','1'],capture_output=True)
            self.assertNotEqual(classic.returncode,0)
            self.assertFalse(receipt.exists())
            for args in [(IMAGE,BASE,'arm64',BINARY,TREE,SOURCE,'123','1'),('image:latest',BASE,'amd64',BINARY,TREE,SOURCE,'123','1'),(IMAGE,'latest','amd64',BINARY,TREE,SOURCE,'123','1'),(IMAGE,BASE,'amd64','bad',TREE,SOURCE,'123','1'),('sha256:'+'f'*64,BASE,'amd64',BINARY,TREE,SOURCE,'123','1')]:
                with self.assertRaises(ValueError): mod.image_manifest(archive,*args)

    def test_save_same_id_after_smoke_before_single_artifact_upload(self):
        script=(RELEASE/'hosted_image_smoke.sh').read_text()
        save='docker image save "$image_id"'
        self.assertIn(save,script)
        self.assertLess(script.index('docker stop --time 5'),script.index(save))
        self.assertIn('image_manifest.py',script)
        self.assertIn('order-room-production-image.tar.gz',script)
        self.assertIn('order-room-production-image.json',script)
        self.assertIn('>> SHA256SUMS',script)
        self.assertEqual(script.count('docker build '),1)
        wf=yaml.safe_load((ROOT/'.github/workflows/order-room-rust-core.yml').read_text())
        steps=wf['jobs']['room-core']['steps']
        upload=[s for s in steps if s.get('uses','').startswith('actions/upload-artifact@')]
        self.assertEqual(len(upload),1)
        self.assertEqual(upload[0]['with']['path'],'${{ runner.temp }}/order-room-upload')
        self.assertEqual(upload[0]['with']['retention-days'],7)

if __name__=='__main__': unittest.main()
