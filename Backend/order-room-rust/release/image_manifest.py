"""Receipt for one exact, smoke-tested Docker image archive (no registry access)."""
import hashlib
import json
from pathlib import Path
import re
import sys
import tarfile

INDEX_TYPES={'application/vnd.oci.image.index.v1+json','application/vnd.docker.distribution.manifest.list.v2+json'}
MANIFEST_TYPES={'application/vnd.oci.image.manifest.v1+json','application/vnd.docker.distribution.manifest.v2+json'}


def digest(path):
    with path.open('rb') as stream:
        sha=hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            sha.update(chunk)
    return sha.hexdigest()


def sha_id(value):
    return isinstance(value,str) and re.fullmatch(r'sha256:[a-f0-9]{64}',value) is not None


def blob_path(value):
    if not sha_id(value): raise ValueError('invalid OCI descriptor digest')
    return 'blobs/sha256/'+value[7:]


def verified_saved_image(archive, image_id, selected_manifest, architecture):
    """Follow the actual tested OCI target -> selected runtime -> config/layers.

    Docker containerd stores the index digest as Image.Id. The platform-specific
    ImageManifestDescriptor comes from the actual tested container inspect.
    Legacy config-ID archives are a separate exact-match case, never an OCI
    fallback; the hosted production command always requires the descriptor.
    """
    with tarfile.open(archive, 'r:gz') as saved:
        members=saved.getmembers()
        def member(name):
            matches=[m for m in members if m.name==name]
            if len(matches)!=1 or not matches[0].isfile():
                raise ValueError('missing or ambiguous image archive member')
            return matches[0]
        def small_json(name):
            entry=member(name)
            if entry.size>1024*1024: raise ValueError('oversized image metadata')
            with saved.extractfile(entry) as stream: data=stream.read()
            return data,json.loads(data)
        checked=set()
        def verify(desc,name=None,document=False):
            if not isinstance(desc,dict) or not sha_id(desc.get('digest')) or type(desc.get('size')) is not int or desc['size']<0:
                raise ValueError('invalid OCI content descriptor')
            name=name or blob_path(desc['digest']);entry=member(name)
            if entry.size!=desc['size']: raise ValueError('OCI descriptor size mismatch')
            key=(name,desc['digest'],desc['size'])
            if document:
                data,value=small_json(name)
                if 'sha256:'+hashlib.sha256(data).hexdigest()!=desc['digest']: raise ValueError('OCI metadata digest mismatch')
                checked.add(key);return value
            if key not in checked:
                sha=hashlib.sha256()
                with saved.extractfile(entry) as stream:
                    for chunk in iter(lambda:stream.read(1024*1024),b''):sha.update(chunk)
                if 'sha256:'+sha.hexdigest()!=desc['digest']:raise ValueError('OCI blob digest mismatch')
                checked.add(key)
        def validate_config(config):
            if config.get('architecture')!=architecture or config.get('os')!='linux':raise ValueError('saved runtime architecture differs')
            if config.get('config',{}).get('User')!='10001:10001' or config.get('config',{}).get('Entrypoint')!=['/opt/order-room/release/order-room-core']:
                raise ValueError('saved image runtime configuration differs')
        _, legacy=small_json('manifest.json')
        if not isinstance(legacy,list) or len(legacy)!=1:raise ValueError('expected exactly one runnable Docker archive image')
        legacy=legacy[0]
        if selected_manifest is None:
            # Preserve the old exact config-ID assertion only for a classic archive.
            if any(m.name=='index.json' for m in members):raise ValueError('OCI archive requires tested manifest descriptor')
            config_bytes,config=small_json(legacy['Config'])
            if 'sha256:'+hashlib.sha256(config_bytes).hexdigest()!=image_id:raise ValueError('saved legacy config differs from tested image')
            validate_config(config)
            layers=legacy.get('Layers')
            if not isinstance(layers,list) or not layers:raise ValueError('saved image has no layers')
            for layer in layers:member(layer)
            return {'image_index_digest':None,'selected_manifest_digest':None,'config_digest':image_id}
        if not sha_id(image_id) or not sha_id(selected_manifest):raise ValueError('missing exact tested OCI identities')
        root_bytes,root=small_json('index.json')
        if root.get('schemaVersion')!=2 or not isinstance(root.get('manifests'),list):raise ValueError('invalid saved OCI layout index')
        if 'sha256:'+hashlib.sha256(root_bytes).hexdigest()==image_id:
            target=root; target_type='application/vnd.oci.image.index.v1+json'
        else:
            roots=root['manifests']
            if len(roots)!=1 or roots[0].get('digest')!=image_id:raise ValueError('saved OCI layout does not select exact tested image target')
            target_type=roots[0].get('mediaType');target=verify(roots[0],document=True)
        if target.get('schemaVersion')!=2:raise ValueError('invalid tested OCI target')
        if target_type in INDEX_TYPES:
            children=target.get('manifests')
            if not isinstance(children,list):raise ValueError('missing OCI index descriptors')
            runnable=[d for d in children if d.get('platform')=={'os':'linux','architecture':architecture}]
            if len(runnable)!=1 or runnable[0].get('digest')!=selected_manifest or runnable[0].get('mediaType') not in MANIFEST_TYPES:
                raise ValueError('OCI index does not select exactly the tested runtime manifest')
            runtime_desc=runnable[0];runtime=verify(runtime_desc,document=True)
            for child in children:
                if child is runtime_desc:continue
                annotations=child.get('annotations',{})
                if (child.get('platform')!={'os':'unknown','architecture':'unknown'} or child.get('mediaType') not in MANIFEST_TYPES or
                        annotations.get('vnd.docker.reference.type')!='attestation-manifest' or annotations.get('vnd.docker.reference.digest')!=selected_manifest):
                    raise ValueError('unexpected platform or unlinked attestation in tested image index')
                att=verify(child,document=True)
                verify(att['config'])
                for layer in att['layers']:verify(layer)
            index_digest=image_id
        elif target_type in MANIFEST_TYPES and image_id==selected_manifest:
            runtime=target;index_digest=None
        else:raise ValueError('tested OCI target and running manifest do not match')
        if runtime.get('schemaVersion')!=2:raise ValueError('invalid tested runtime manifest')
        config_desc=runtime['config'];config=verify(config_desc,document=True);validate_config(config)
        verify(config_desc,name=legacy['Config'])
        layers=runtime.get('layers');old_layers=legacy.get('Layers')
        if not isinstance(layers,list) or not layers or not isinstance(old_layers,list) or len(old_layers)!=len(layers):raise ValueError('saved layer list differs from tested runtime')
        for layer,old_name in zip(layers,old_layers):
            verify(layer);verify(layer,name=old_name)
        return {'image_index_digest':index_digest,'selected_manifest_digest':selected_manifest,'config_digest':config_desc['digest']}


def image_manifest(archive, image_id, base_digest, architecture, binary_sha, tree, source, run_id, run_attempt, selected_manifest=None, container_image_id=None):
    if (not sha_id(image_id) or not sha_id(base_digest) or architecture!='amd64' or not re.fullmatch(r'[a-f0-9]{64}',binary_sha) or
            not re.fullmatch(r'[a-f0-9]{40}',tree) or not re.fullmatch(r'[a-f0-9]{40}',source) or
            not re.fullmatch(r'[0-9]+',run_id) or not re.fullmatch(r'[0-9]+',run_attempt)):
        raise ValueError('missing exact tested image or workflow identity')
    if archive.is_symlink() or not archive.is_file() or archive.stat().st_size==0:raise ValueError('missing saved image archive')
    identity=verified_saved_image(archive,image_id,selected_manifest,architecture)
    if selected_manifest is not None and (not sha_id(container_image_id) or container_image_id not in {image_id,selected_manifest,identity['config_digest']}):
        raise ValueError('running container image identity is outside verified descriptor chain')
    return {
        'schema':1,'profile':'production-pod','format':'docker-save+gzip',
        'image_id':image_id,'base_digest':base_digest,'architecture':architecture,
        **identity,'container_image_id':container_image_id,
        'binary_sha256':binary_sha,'checkout_tree_sha':tree,'checkout_sha':source,
        'run_id':run_id,'run_attempt':run_attempt,
        'archive':{'path':archive.name,'bytes':archive.stat().st_size,'sha256':digest(archive)},
    }


if __name__=='__main__':
    if len(sys.argv)!=13 or not sha_id(sys.argv[-2]) or not sha_id(sys.argv[-1]):
        raise SystemExit('archive manifest image-id base-digest architecture binary-sha tree-sha checkout-sha run-id run-attempt selected-manifest-id container-image-id required')
    archive,out=map(Path,sys.argv[1:3])
    receipt=image_manifest(archive,*sys.argv[3:])
    with out.open('x',encoding='utf-8') as stream:
        json.dump(receipt,stream,indent=2,sort_keys=True);stream.write('\n')
