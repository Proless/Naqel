#!/usr/bin/env python3
"""Renews what the yt-dlp plugin knows of yt-dlp: the sites, which a fresh Naqel knows until it has yt-dlp itself, and the
options, of which the plugin's ExtraOptions says those a user may give it.

Gets the newest yt-dlp from its GitHub releases, checked against their checksums, has it say the sites it knows as the
plugin does, with those it can sign in to with a password, and writes them to
plugins/yt-dlp/src/Naqel.Plugin.YtDlp/Sites/sites.json, a line for each; and the options to Sites/options.txt, a line for each
with its names and how many values it takes. A new option is left out until ExtraOptions lists it. Linux on x64.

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

SITES = Path(__file__).resolve().parent.parent / "plugins/yt-dlp/src/Naqel.Plugin.YtDlp/Sites"
RELEASE = "https://github.com/yt-dlp/yt-dlp/releases/latest/download/"
ASSET = "yt-dlp_linux"

# A plugin of yt-dlp's own that answers the link naqel:options with its options, also those it doesn't tell of
OPTIONS = '''
from yt_dlp.extractor.common import InfoExtractor


class NaqelOptionsIE(InfoExtractor):
    _VALID_URL = r'naqel:options$'

    def _real_extract(self, url):
        from yt_dlp.options import create_parser
        parser = create_parser()
        options = [option for group in (parser, *parser.option_groups) for option in group.option_list]
        return {'_type': 'playlist', 'id': 'options', 'title': 'options', 'entries': [], 'options': [
            {'names': option._long_opts + option._short_opts, 'values': (option.nargs or 1) if option.takes_value() else 0}
            for option in options]}
'''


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
        # Each in a folder of its own, so neither is among what the other lists
        for plugin, code in ("sites", (SITES / "naqel_sites.py").read_text()), ("options", OPTIONS):
            module = folder / plugin / "naqel/yt_dlp_plugins/extractor"
            module.mkdir(parents=True)
            (module / f"naqel_{plugin}.py").write_text(code)

        def run(*arguments: str) -> str:
            return subprocess.run([program, "--ignore-config", *arguments], check=True, capture_output=True, text=True).stdout

        version = run("--version").strip()
        def ask(plugin: str) -> dict:
            return json.loads(run("--plugin-dirs", str(folder / plugin), "--dump-single-json", "--", f"naqel:{plugin}"))

        said, options = ask("sites"), ask("options")["options"]
    sites, logins = said["sites"], said["logins"]

    def lines(entries: list) -> str:
        return ",\n".join(json.dumps(entry, ensure_ascii=False) for entry in entries)

    (SITES / "sites.json").write_text(f'{{"version": {json.dumps(version)}, "sites": [\n{lines(sorted(sites, key=lambda site: site["name"]))}\n], '
                                      f'"logins": [\n{lines(logins)}\n]}}\n', newline="\n")
    (SITES / "options.txt").write_text("".join(f"{' '.join(option['names'])} {option['values']}\n" for option in options), newline="\n")
    print(f"{len(options)} options")
    print(f"{len(sites)} sites of yt-dlp {version}, {len(logins)} of them to sign in to with a password")


if __name__ == "__main__":
    main()
