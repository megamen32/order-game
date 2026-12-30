"""Package the exact same compiled release executable exercised by both smokes."""
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import subprocess
import sys


def command(*args):
    return subprocess.check_output(args, text=True, env={**os.environ, "LC_ALL": "C"})


def sha256(path):
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest()


def exact_sha(value):
    if not re.fullmatch(r"[a-f0-9]{40}", value):
        raise ValueError("invalid source SHA")
    return value


def elf_manifest(header, program, dynamic, versions):
    if not (re.search(r"Class:\s+ELF64\b", header)
            and re.search(r"Machine:\s+Advanced Micro Devices X86-64\b", header)
            and re.search(r"Data:\s+2's complement, little endian", header)):
        raise ValueError("not a Linux x86_64 ELF64 candidate")
    interpreter = re.findall(r"Requesting program interpreter:\s+([^\]]+)\]", program)
    if interpreter != ["/lib64/ld-linux-x86-64.so.2"]:
        raise ValueError("unexpected executable interpreter")
    dependencies = sorted(set(re.findall(r"\(NEEDED\).*?\[([^\]]+)\]", dynamic)))
    glibc = sorted(set(re.findall(r"\bName: (GLIBC_[0-9.]+)\b", versions)),
                   key=lambda version: tuple(int(part) for part in version[6:].split(".")))
    if "libc.so.6" not in dependencies or not glibc:
        raise ValueError("missing dynamic runtime ABI evidence")
    return {"interpreter": interpreter[0], "needed": dependencies,
            "glibc_symbols": glibc, "minimum_glibc": glibc[-1][6:]}


def package(binary, output):
    checkout = exact_sha(command("git", "rev-parse", "HEAD").strip())
    if checkout != exact_sha(os.environ["GITHUB_SHA"]):
        raise ValueError("checkout does not match workflow source")
    tree = exact_sha(command("git", "rev-parse", "HEAD^{tree}").strip())
    head = exact_sha(os.environ["ORDER_ROOM_PR_HEAD"])
    rust = command("rustc", "+1.96.1", "-vV")
    if "release: 1.96.1" not in rust.splitlines() or "host: x86_64-unknown-linux-gnu" not in rust.splitlines():
        raise ValueError("unexpected Rust toolchain/target")
    if binary.is_symlink() or not binary.is_file() or not binary.stat().st_mode & stat.S_IXUSR:
        raise ValueError("expected smoke-tested executable file")
    elf = elf_manifest(*(command("readelf", flag, str(binary))
                         for flag in ("-h", "-l", "-d", "--version-info")))
    original_hash = sha256(binary)
    output.mkdir(mode=0o700, exist_ok=False)
    packaged = output / "order-room-core"
    shutil.copyfile(binary, packaged)
    packaged.chmod(0o755)
    if sha256(packaged) != original_hash:
        raise ValueError("binary changed during packaging")
    manifest = {
        "schema": 1, "profile": "release", "target": "x86_64-unknown-linux-gnu",
        "checkout_sha": checkout, "checkout_tree_sha": tree, "pull_request_head_sha": head,
        "workflow_ref": os.environ["GITHUB_REF"], "run_id": os.environ["GITHUB_RUN_ID"],
        "run_attempt": os.environ["GITHUB_RUN_ATTEMPT"], "rustc": rust.strip(),
        "cargo_lock_sha256": sha256(Path(__file__).resolve().parents[1] / "Cargo.lock"),
        "binary": {"path": packaged.name, "bytes": packaged.stat().st_size,
                   "sha256": original_hash},
        "elf": elf,
    }
    manifest_path = output / "manifest.json"
    manifest_path.write_text(json.dumps(manifest, indent=2, sort_keys=True) + "\n", encoding="utf-8")
    (output / "SHA256SUMS").write_text(
        f"{original_hash}  {packaged.name}\n{sha256(manifest_path)}  {manifest_path.name}\n",
        encoding="ascii",
    )


if __name__ == "__main__":
    package(Path(sys.argv[1]), Path(sys.argv[2]))
