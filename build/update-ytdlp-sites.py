#!/usr/bin/env python3
"""Renews the sites that come with the yt-dlp plugin, which a fresh Naqel knows until it has yt-dlp itself.

Gets the newest yt-dlp from its GitHub releases, checked against their checksums, has it say the sites it knows as the
plugin does, with those it can sign in to with a password, and writes them to
src/Plugins/Naqel.Plugin.YtDlp/Sites/sites.json, a line for each. Linux on x64.

    python3 build/update-ytdlp-sites.py            # the newest release
    python3 build/update-ytdlp-sites.py ./yt-dlp   # one that's here
"""
import hashlib
import json
import subprocess
import sys
import tempfile
import urllib.request
from pathlib import Path

SITES = Path(__file__).resolve().parent.parent / "src/Plugins/Naqel.Plugin.YtDlp/Sites"
RELEASE = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/"
ASSET = "yt-dlp_linux"


def download(folder: Path) -> Path:
    def get(name: str) -> bytes:
        with urllib.request.urlopen(RELEASE + name) as response:
            return response.read()

    sums = dict(reversed(line.split()) for line in get("SHA2-256SUMS").decode().splitlines() if line.strip())
    content = get(ASSET)
    if hashlib.sha256(content).hexdigest() != sums[ASSET]:
        sys.exit(f"{ASSET} isn't the file its release names")
    program = folder / "yt-dlp"
    program.write_bytes(content)
    program.chmod(0o755)
    return program


def main() -> None:
    with tempfile.TemporaryDirectory() as temporary:
        folder = Path(temporary)
        program = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 else download(folder)
        module = folder / "sites/naqel/yt_dlp_plugins/extractor"
        module.mkdir(parents=True)
        (module / "naqel_sites.py").write_text((SITES / "naqel_sites.py").read_text())

        def run(*arguments: str) -> str:
            return subprocess.run([program, "--ignore-config", *arguments], check=True, capture_output=True, text=True).stdout

        version = run("--version").strip()
        said = json.loads(run("--plugin-dirs", str(folder / "sites"), "--dump-single-json", "--", "naqel:sites"))
    sites, logins = said["sites"], said["logins"]

    def lines(entries: list) -> str:
        return ",\n".join(json.dumps(entry, ensure_ascii=False) for entry in entries)

    (SITES / "sites.json").write_text(f'{{"version": {json.dumps(version)}, "sites": [\n{lines(sorted(sites, key=lambda site: site["name"]))}\n], '
                                      f'"logins": [\n{lines(logins)}\n]}}\n', newline="\n")
    print(f"{len(sites)} sites of yt-dlp {version}, {len(logins)} of them to sign in to with a password")


if __name__ == "__main__":
    main()
