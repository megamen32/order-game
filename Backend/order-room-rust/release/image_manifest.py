"""Receipt for one exact, smoke-tested Docker image archive (no registry access)."""
import hashlib
import json
from pathlib import Path
import re
import sys
import tarfile


def digest(path):
    with path.open('rb') as stream:
        sha=hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            sha.update(chunk)
    return sha.hexdigest()


def verified_saved_image(archive, image_id, architecture):
    """The saved Docker config is the image ID; inspect it without extracting any files."""
    with tarfile.open(archive, 'r:gz') as saved:
        members=saved.getmembers()
        def member(name):
            matches=[m for m in members if m.name==name]
            if len(matches)!=1 or not matches[0].isfile():
                raise ValueError('missing or ambiguous image archive member')
            return matches[0]
        def small_json(name):
            entry=member(name)
            if entry.size>1024*1024:
                raise ValueError('oversized image metadata')
            with saved.extractfile(entry) as stream:
                data=stream.read()
            return data, json.loads(data)
        _, manifest=small_json('manifest.json')
        if not isinstance(manifest,list) or len(manifest)!=1:
            raise ValueError('expected exactly one image in Docker archive')
        config_bytes,config=small_json(manifest[0]['Config'])
        if 'sha256:'+hashlib.sha256(config_bytes).hexdigest()!=image_id or config.get('architecture')!=architecture or config.get('os')!='linux':
            raise ValueError('saved image identity or architecture differs from smoke-tested image')
        if config.get('config',{}).get('User')!='10001:10001' or config.get('config',{}).get('Entrypoint')!=['/opt/order-room/release/order-room-core']:
            raise ValueError('saved image runtime configuration differs')
        layers=manifest[0].get('Layers')
        if not isinstance(layers,list) or not layers:
            raise ValueError('saved image has no layers')
        for layer in layers:
            member(layer)


def image_manifest(archive, image_id, base_digest, architecture, binary_sha, tree, source, run_id, run_attempt):
    if (not re.fullmatch(r'sha256:[a-f0-9]{64}',image_id) or not re.fullmatch(r'sha256:[a-f0-9]{64}',base_digest) or
            architecture!='amd64' or not re.fullmatch(r'[a-f0-9]{64}',binary_sha) or
            not re.fullmatch(r'[a-f0-9]{40}',tree) or not re.fullmatch(r'[a-f0-9]{40}',source) or
            not re.fullmatch(r'[0-9]+',run_id) or not re.fullmatch(r'[0-9]+',run_attempt)):
        raise ValueError('missing exact tested image or workflow identity')
    if archive.is_symlink() or not archive.is_file() or archive.stat().st_size==0:
        raise ValueError('missing saved image archive')
    verified_saved_image(archive,image_id,architecture)
    return {
        'schema':1, 'profile':'production-pod', 'format':'docker-save+gzip',
        'image_id':image_id, 'base_digest':base_digest, 'architecture':architecture,
        'binary_sha256':binary_sha, 'checkout_tree_sha':tree, 'checkout_sha':source,
        'run_id':run_id, 'run_attempt':run_attempt,
        'archive':{'path':archive.name,'bytes':archive.stat().st_size,'sha256':digest(archive)},
    }


if __name__=='__main__':
    if len(sys.argv)!=11:
        raise SystemExit('archive manifest image-id base-digest architecture binary-sha tree-sha checkout-sha run-id run-attempt required')
    archive,out=map(Path,sys.argv[1:3])
    receipt=image_manifest(archive,*sys.argv[3:])
    with out.open('x',encoding='utf-8') as stream:
        json.dump(receipt,stream,indent=2,sort_keys=True)
        stream.write('\n')
