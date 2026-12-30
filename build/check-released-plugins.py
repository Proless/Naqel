#!/usr/bin/env python3
"""Checks that the plugins people have still load with the contracts as they are now.

Gets the last version of each of Naqel's plugins from nuget.org and has the plugin host load those built for the contracts'
major version. One that no longer does used something the contracts don't have any more: put it back, or raise the major
version in src/Libraries/Contracts.props, by which Naqel tells such plugins apart.

    dotnet build Naqel.slnx
    python3 build/check-released-plugins.py [--configuration Debug] [--from <folder with packages, instead of nuget.org>]
"""

import argparse
import json
import os
import subprocess
import sys
import tempfile
import urllib.error
import urllib.request
import zipfile
from pathlib import Path

from release import CONTRACTS_VERSION, PLUGINS, ROOT, current

NUGET = "https://api.nuget.org/v3-flatcontainer"


def get(url):
    with urllib.request.urlopen(url, timeout=60) as response:
        return response.read()


def download(plugin, folder):
    """The last version of a plugin on nuget.org, or None where none was published yet."""
    name = plugin.lower()
    try:
        version = json.loads(get(f"{NUGET}/{name}/index.json"))["versions"][-1]
    except urllib.error.HTTPError as error:
        if error.code == 404:
            return None
        raise
    package = folder / f"{name}.{version}.nupkg"
    package.write_bytes(get(f"{NUGET}/{name}/{version}/{package.name}"))
    return package


def built_for(package):
    """The version of the contracts a plugin is built for, or None where it's from before version 3 of them."""
    with zipfile.ZipFile(package) as content:
        # Until version 3, the manifest had another name
        if "naqel-plugin.json" in content.namelist():
            return None
        return json.loads(content.read("plugin.json"))["apiVersion"]


def main():
    options = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    options.add_argument("--configuration", default="Debug")
    options.add_argument("--from", dest="folder", type=Path)
    given = options.parse_args()
    contracts = current(CONTRACTS_VERSION)
    plugins = sorted(path.stem for path in (ROOT / PLUGINS).glob("*/*.csproj"))
    with tempfile.TemporaryDirectory() as work:
        for plugin in plugins:
            if given.folder:
                package = max(given.folder.resolve().glob(f"{plugin}.[0-9]*.nupkg"), key=lambda path: path.stat().st_mtime, default=None)
            else:
                package = download(plugin, Path(work))
            if package is None:
                print(f"{plugin}: not released yet")
                continue
            version = built_for(package)
            if version is None or version.split(".")[0] != contracts.split(".")[0]:
                print(f"{package.name}: for the contracts {version or 'before 3.0.0'}, whose plugins Naqel no longer takes")
                if not given.folder:
                    package.unlink()
                continue
            print(f"{package.name}: for the contracts {version}")
            if given.folder:
                (Path(work) / package.name).write_bytes(package.read_bytes())
        if not any(Path(work).iterdir()):
            print(f"None is for version {contracts.split('.')[0]} of the contracts yet, so there's nothing to check")
            return
        sys.stdout.flush()
        test = ["dotnet", "test", "--project", "tests/App/Naqel.Manager.Tests", "--configuration", given.configuration, "--no-build", "--filter-class", "*ReleasedPluginTests"]
        sys.exit(subprocess.run(test, cwd=ROOT, env={**os.environ, "NAQEL_RELEASED_PLUGINS": work}).returncode)


if __name__ == "__main__":
    main()
