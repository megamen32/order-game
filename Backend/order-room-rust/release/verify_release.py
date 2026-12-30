"""Verify the exact hosted smoke-tested release in the approved runtime base."""
import hashlib
import json
from pathlib import Path
import platform
import re
import subprocess
import sys


def digest(path):
    with path.open('rb') as stream:
        sha = hashlib.sha256()
        for chunk in iter(lambda: stream.read(1024 * 1024), b''):
            sha.update(chunk)
    return sha.hexdigest()


def version(value):
    if not isinstance(value, str) or not re.fullmatch(r'[0-9]+\.[0-9]+(?:\.[0-9]+)?', value):
        raise ValueError('invalid glibc version')
    parts = tuple(int(part) for part in value.split('.'))
    return parts + (0,) * (3 - len(parts))


def verify_artifact(folder, expected_tree, expected_binary, expected_run, glibc):
    if not re.fullmatch(r'[a-f0-9]{40}', expected_tree) or not re.fullmatch(r'[a-f0-9]{64}', expected_binary) or not re.fullmatch(r'[0-9]+', expected_run):
        raise ValueError('missing independently approved artifact identity')
    binary, manifest_path, sums = (folder/name for name in ('order-room-core', 'manifest.json', 'SHA256SUMS'))
    if any(path.is_symlink() or not path.is_file() for path in (binary, manifest_path, sums)):
        raise ValueError('three regular release files required')
    binary_sha, manifest_sha = digest(binary), digest(manifest_path)
    if binary_sha != expected_binary or sums.read_text(encoding='ascii').splitlines() != [
        f'{binary_sha}  order-room-core', f'{manifest_sha}  manifest.json']:
        raise ValueError('release digest mismatch')
    manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
    if (manifest.get('schema') != 1 or manifest.get('profile') != 'release' or
            manifest.get('target') != 'x86_64-unknown-linux-gnu' or
            manifest.get('checkout_tree_sha') != expected_tree or manifest.get('run_id') != expected_run or
            manifest.get('binary') != {'path': binary.name, 'bytes': binary.stat().st_size, 'sha256': expected_binary}):
        raise ValueError('release provenance mismatch')
    elf = manifest.get('elf', {})
    if elf.get('interpreter') != '/lib64/ld-linux-x86-64.so.2' or 'libc.so.6' not in elf.get('needed', []) or version(glibc) < version(elf.get('minimum_glibc')):
        raise ValueError('runtime ABI mismatch')
    return manifest


def main(argv):
    if len(argv) != 4 or platform.machine() != 'x86_64':
        raise ValueError('expected x86_64 and release directory/tree/binary/run arguments')
    folder = Path(argv[0])
    response = subprocess.check_output(['getconf', 'GNU_LIBC_VERSION'], text=True).strip().split()
    if len(response) != 2 or response[0] != 'glibc':
        raise ValueError('glibc not verified in runtime base')
    verify_artifact(folder, *argv[1:], response[1])
    # Only an independently digest-verified executable reaches the runtime loader.
    links = subprocess.check_output(['ldd', str(folder/'order-room-core')], text=True, stderr=subprocess.STDOUT)
    if 'not found' in links:
        raise ValueError('missing runtime shared dependency')
    print('release provenance, digest and runtime ABI verified')


if __name__ == '__main__':
    main(sys.argv[1:])
