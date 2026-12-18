"""No downloads or real server files are needed for the packaging contract."""
import hashlib
from pathlib import Path
import runpy
from tempfile import TemporaryDirectory
import unittest
import zipfile

builder = runpy.run_path(str(Path(__file__).resolve().parents[1] / "scripts/build-offline.py"))


class OfflinePackaging(unittest.TestCase):
    def test_only_reviewed_files_and_reproducible_bytes(self):
        with TemporaryDirectory() as folder:
            source = Path(folder) / "upstream.zip"
            name = "rf4_server_simulator-v1.0.0-windows-amd64"
            with zipfile.ZipFile(source, "w") as archive:
                for member in builder["FILES"]:
                    archive.writestr(name + "/" + member, member)
                for member in ("data/save.db", "certs/server.key", "certs/join-config.key", "bin/join.json",
                               "bin/join.exe", "bin/launcher.exe", "config.yaml", "run.cmd", "../unlisted"):
                    archive.writestr(name + "/" + member, "private")
            release = dict(name=name + ".zip", bytes=source.stat().st_size,
                           sha256=hashlib.sha256(source.read_bytes()).hexdigest())
            first, second = Path(folder) / "first.zip", Path(folder) / "second.zip"
            for output in (first, second):
                builder["resources"](source, output, release)
            self.assertEqual(first.read_bytes(), second.read_bytes())
            with zipfile.ZipFile(first) as pack:
                self.assertEqual(tuple(pack.namelist()), builder["FILES"])
                self.assertNotIn(b"private", first.read_bytes())
            with self.assertRaises(ValueError):
                builder["resources"](source, Path(folder) / "bad.zip", dict(release, sha256="0"*64))
            with self.assertRaises(ValueError):
                builder["build"](source, first, "0"*64)


if __name__ == "__main__":
    unittest.main()
