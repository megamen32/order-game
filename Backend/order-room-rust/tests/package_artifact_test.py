"""Synthetic ABI manifest checks; no executable builds or live process."""
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from package_artifact import elf_manifest, exact_sha, package, sha256

HEADER = """Class: ELF64
Data: 2's complement, little endian
Machine: Advanced Micro Devices X86-64
"""
PROGRAM = "  [Requesting program interpreter: /lib64/ld-linux-x86-64.so.2]"
DYNAMIC = "  (NEEDED) Shared library: [libc.so.6]\n  (NEEDED) Shared library: [libgcc_s.so.1]"
VERSIONS = "Name: GLIBC_2.9\nName: GLIBC_2.34\nName: GLIBC_2.2.5"


class ArtifactTests(unittest.TestCase):
    def test_numeric_abi_max_and_dependencies(self):
        manifest = elf_manifest(HEADER, PROGRAM, DYNAMIC, VERSIONS)
        self.assertEqual(manifest["minimum_glibc"], "2.34")
        self.assertEqual(manifest["needed"], ["libc.so.6", "libgcc_s.so.1"])

    def test_invalid_abi_refused(self):
        for inputs in (
            (HEADER.replace("X86-64", "AArch64"), PROGRAM, DYNAMIC, VERSIONS),
            (HEADER.replace("ELF64", "ELF32"), PROGRAM, DYNAMIC, VERSIONS),
            (HEADER, PROGRAM.replace("ld-linux-x86-64", "ld-musl-x86_64"), DYNAMIC, VERSIONS),
            (HEADER, "", DYNAMIC, VERSIONS),
            (HEADER, PROGRAM, "", VERSIONS),
            (HEADER, PROGRAM, DYNAMIC, ""),
        ):
            with self.assertRaises(ValueError):
                elf_manifest(*inputs)

    def test_exact_source_sha(self):
        self.assertEqual(exact_sha("a" * 40), "a" * 40)
        for value in ("main", "a" * 39, "g" * 40):
            with self.assertRaises(ValueError):
                exact_sha(value)


    def test_package_binds_exact_checkout_and_executable_bytes(self):
        env = {
            "GITHUB_SHA": "a" * 40, "ORDER_ROOM_PR_HEAD": "b" * 40,
            "GITHUB_REF": "refs/pull/42/merge", "GITHUB_RUN_ID": "1",
            "GITHUB_RUN_ATTEMPT": "1",
        }
        def synthetic_command(*args):
            if args[0] == "git":
                return ("d" if args[-1] == "HEAD^{tree}" else "a") * 40
            if args[0] == "rustc":
                return "host: x86_64-unknown-linux-gnu\nrelease: 1.96.1\n"
            return {"-h": HEADER, "-l": PROGRAM, "-d": DYNAMIC,
                    "--version-info": VERSIONS}[args[1]]
        with tempfile.TemporaryDirectory() as work:
            binary, output = Path(work) / "built", Path(work) / "package"
            binary.write_bytes(b"synthetic executable bytes")
            binary.chmod(0o755)
            with patch.dict("os.environ", env), patch("package_artifact.command", synthetic_command):
                package(binary, output)
                manifest = json.loads((output / "manifest.json").read_text())
                self.assertEqual(manifest["checkout_sha"], env["GITHUB_SHA"])
                self.assertEqual(manifest["checkout_tree_sha"], "d" * 40)
                self.assertEqual(manifest["pull_request_head_sha"], env["ORDER_ROOM_PR_HEAD"])
                self.assertEqual(manifest["profile"], "release")
                self.assertEqual(manifest["binary"]["sha256"], sha256(binary))
                self.assertEqual((output / "order-room-core").read_bytes(), binary.read_bytes())
                self.assertEqual((output / "order-room-core").stat().st_mode & 0o777, 0o755)
                for line in (output / "SHA256SUMS").read_text().splitlines():
                    digest, name = line.split("  ")
                    self.assertEqual(digest, sha256(output / name))
                with patch.dict("os.environ", {"GITHUB_SHA": "c" * 40}):
                    with self.assertRaises(ValueError):
                        package(binary, Path(work) / "wrong")
                self.assertFalse((Path(work) / "wrong").exists())


if __name__ == "__main__":
    unittest.main()
