"""OCI index/attestation variant produced by BuildKit + Docker containerd store."""
from pathlib import Path
import hashlib
import importlib.util
import io
import json
import tarfile
import tempfile
import subprocess
import sys
import unittest

ROOT=Path(__file__).resolve().parents[1]
MODULE=ROOT/'release/image_manifest.py'
SPEC=importlib.util.spec_from_file_location('receipt',MODULE)
M=importlib.util.module_from_spec(SPEC);SPEC.loader.exec_module(M)
TYPE_INDEX='application/vnd.oci.image.index.v1+json'
TYPE_MANIFEST='application/vnd.oci.image.manifest.v1+json'
TYPE_CONFIG='application/vnd.oci.image.config.v1+json'
TYPE_LAYER='application/vnd.oci.image.layer.v1.tar+gzip'

def encode(value): return json.dumps(value,sort_keys=True,separators=(',',':')).encode()
def descriptor(content,kind,**extra):return {'digest':'sha256:'+hashlib.sha256(content).hexdigest(),'size':len(content),'mediaType':kind,**extra}
def path(desc):return 'blobs/sha256/'+desc['digest'].split(':')[1]

def fixture(archive, *, wrong_config=False, extra_platform=False, corrupt_layer=False, root_mismatch=False):
    blobs={}
    def add(content,kind,**extra):
        d=descriptor(content,kind,**extra);blobs[path(d)]=content;return d
    config=add(encode({'architecture':'amd64','os':'linux','config':{'User':'10001:10001','Entrypoint':['/opt/order-room/release/order-room-core']}}),TYPE_CONFIG)
    layer=add(b'fictional layer',TYPE_LAYER)
    runtime=add(encode({'schemaVersion':2,'mediaType':TYPE_MANIFEST,'config':config,'layers':[layer]}),TYPE_MANIFEST,platform={'os':'linux','architecture':'amd64'})
    att_config=add(encode({'architecture':'unknown','os':'unknown'}),TYPE_CONFIG)
    att_layer=add(b'fictional attestation', 'application/vnd.in-toto+json')
    attestation=add(encode({'schemaVersion':2,'mediaType':TYPE_MANIFEST,'config':att_config,'layers':[att_layer]}),TYPE_MANIFEST,
                    platform={'os':'unknown','architecture':'unknown'},annotations={'vnd.docker.reference.type':'attestation-manifest','vnd.docker.reference.digest':runtime['digest']})
    children=[runtime,attestation]
    if extra_platform:children.append({**runtime,'platform':{'os':'linux','architecture':'arm64'}})
    index=add(encode({'schemaVersion':2,'mediaType':TYPE_INDEX,'manifests':children}),TYPE_INDEX)
    blobs['index.json']=encode({'schemaVersion':2,'manifests':[runtime if root_mismatch else index]})
    blobs['manifest.json']=encode([{'Config':path(att_config if wrong_config else config),'Layers':[path(layer)]}])
    if corrupt_layer:blobs[path(layer)]=b'changed fictional layer'
    with tarfile.open(archive,'w:gz') as saved:
        for name,data in blobs.items():
            info=tarfile.TarInfo(name);info.size=len(data);saved.addfile(info,io.BytesIO(data))
    return index['digest'],runtime['digest'],config['digest']

class OCIReceipt(unittest.TestCase):
    def test_exact_runtime_manifest_and_config_under_index(self):
        with tempfile.TemporaryDirectory() as temp:
            archive=Path(temp)/'order-room-production-image.tar.gz'
            image,selected,config=fixture(archive)
            result=M.verified_saved_image(archive,image,selected,'amd64')
            self.assertEqual(result,{'image_index_digest':image,'selected_manifest_digest':selected,'config_digest':config})
            self.assertNotEqual(image,config)
            receipt=Path(temp)/'image.json'
            args=[str(archive),str(receipt),image,'sha256:'+'1'*64,'amd64','2'*64,'3'*40,'4'*40,'123','1',selected,image]
            subprocess.run([sys.executable,str(MODULE),*args],check=True)
            loaded=json.loads(receipt.read_text())
            self.assertEqual(loaded['image_id'],image);self.assertEqual(loaded['image_index_digest'],image)
            self.assertEqual(loaded['selected_manifest_digest'],selected);self.assertEqual(loaded['config_digest'],config)
            self.assertEqual(loaded['container_image_id'],image)
    def test_wrong_config_extra_platform_corrupt_blob_root_mismatch_all_refuse(self):
        with tempfile.TemporaryDirectory() as temp:
            for opts in ({'wrong_config':True},{'extra_platform':True},{'corrupt_layer':True},{'root_mismatch':True}):
                archive=Path(temp)/'a.tar.gz';image,selected,_=fixture(archive,**opts)
                with self.assertRaises(ValueError):M.verified_saved_image(archive,image,selected,'amd64')
            image,selected,_=fixture(archive)
            with self.assertRaises(ValueError):M.verified_saved_image(archive,image,'sha256:'+'f'*64,'amd64')

if __name__=='__main__': unittest.main()
