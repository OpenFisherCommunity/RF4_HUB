"""Build offline outputs only from one pinned upstream ZIP and a fresh desktop stage."""
import argparse
import hashlib
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import zipfile

CATALOG = Path(__file__).resolve().parents[1] / "catalog" / "servers"
FILES = (
    "LICENSE", "config.example.yaml", "version.json",
    "bin/admin.exe", "bin/gameserver.exe", "bin/gateway.exe", "bin/seed.exe",
    "server_data/compat_parts.json", "server_data/static.sqlite3",
    "internal/portal/web/framework.css", "internal/portal/web/local.css",
    "internal/portal/web/portal.css", "internal/portal/web/reference-ui.css",
)


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def resources(source, output, release):
    if source.stat().st_size != release["bytes"] or sha(source) != release["sha256"]:
        raise ValueError("Expected the exact approved upstream release ZIP")
    root = release["name"].removesuffix(".zip") + "/"
    with zipfile.ZipFile(source) as original, zipfile.ZipFile(output, "x") as target:
        for name in FILES:
            if original.namelist().count(root + name) != 1:
                raise ValueError("Missing or ambiguous entry: " + name)
            # No runtime directories, keys, credentials, launchers or legacy scripts.
            # Fixed metadata and stored entries make the pin independent of zlib.
            item = zipfile.ZipInfo(name)
            item.create_system = 3
            item.external_attr = 0o100644 << 16
            target.writestr(item, original.read(root + name))


def build(source, desktop, desktop_sha):
    if sha(desktop) != desktop_sha:
        raise ValueError("Desktop ZIP changed after packaging")
    pin = json.loads((CATALOG / "offline.json").read_text(encoding="utf-8"))
    release = next(r for r in json.loads((CATALOG / "stable.json").read_text(encoding="utf-8"))
                   if r["tag"] == pin["tag"] and r["sha256"] == pin["originalSha256"])
    with TemporaryDirectory(dir=desktop.parent) as folder:
        pack = Path(folder) / pin["name"]
        resources(source, pack, release)
        if pack.stat().st_size != pin["bytes"] or sha(pack) != pin["sha256"]:
            raise ValueError("Resource pack differs from the reviewed pin")
        complete = Path(folder) / desktop.name.replace("RF4-Hub-", "RF4-Hub-Full-", 1)
        if complete.name == desktop.name:
            raise ValueError("Unexpected desktop filename")
        with zipfile.ZipFile(desktop) as src, zipfile.ZipFile(complete, "x", zipfile.ZIP_DEFLATED, compresslevel=6) as dst:
            for entry in src.infolist():
                if not entry.filename.startswith("RF4-Hub/") or entry.filename.startswith("RF4-Hub/components/"):
                    raise ValueError("Unexpected desktop layout")
                dst.writestr(entry, src.read(entry))
            dst.write(pack, "RF4-Hub/components/" + pack.name)
        for original in (pack, complete):
            target = desktop.parent / original.name
            original.replace(target)
            target.with_suffix(".zip.sha256").write_text(sha(target) + "  " + target.name + "\n", encoding="ascii")
            print(target.name, target.stat().st_size, sha(target))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("server", type=Path)
    parser.add_argument("desktop", type=Path)
    parser.add_argument("desktop_sha")
    args = parser.parse_args()
    build(args.server, args.desktop, args.desktop_sha)
