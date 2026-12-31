#!/usr/bin/env python3
"""Builds the packages people install Naqel from, with .NET and the web UI in them, so they need neither.

    build/package.py desktop win-x64       naqel-desktop-windows-x64.zip, and -setup.exe where Inno Setup is installed
    build/package.py desktop linux-x64     naqel-desktop-linux-x64.tar.gz, and .deb where dpkg-deb is
    build/package.py server <runtime>      naqel-server-<system>-<processor>.zip for win-x64, .tar.gz for linux-x64 and linux-arm64

With --full each is made a second time with all of Naqel's plugins in it, named naqel-<app>-<system>-<processor>-full.

Options:

    --suffix edge.12    the version's suffix; dev unless given, and empty for a release
    --output <folder>   where they go; artifacts unless given
    --full              also makes those with all plugins
    --all               fails where a package can't be built here, instead of leaving it out

The web UI has to be built first (npm run build in src/Server/Naqel.Web). The desktop app for Windows is built on Windows.
"""

import argparse
import os
import shutil
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "build"))
import release  # noqa: E402

SYSTEMS = {"win-x64": "windows-x64", "linux-x64": "linux-x64", "linux-arm64": "linux-arm64"}

# What a .NET app and its web view need of a Debian or Ubuntu; ICU's package has another name in each version
DEPENDS = ("libwebkit2gtk-4.1-0, libicu78 | libicu77 | libicu76 | libicu75 | libicu74 | libicu72 | libicu70, "
           "libssl3t64 | libssl3, libfontconfig1, libx11-6, libice6, libsm6, ca-certificates")


def run(*command):
    print("+", *command, flush=True)
    subprocess.run([str(part) for part in command], cwd=ROOT, check=True)


def publish(app, runtime, suffix, folder):
    web = ROOT / "src/Server/Naqel.Server/wwwroot/index.html"
    if not web.exists():
        sys.exit("The web UI isn't built: npm --prefix src/Server/Naqel.Web ci, then run build")
    options = []
    if app == "desktop":
        project, framework = "src/Desktop/Naqel.Desktop", "net10.0"
        if runtime == "win-x64":
            if os.name != "nt":
                sys.exit("The desktop app for Windows is built on Windows")
            framework = "net10.0-windows10.0.19041.0"
        elif os.name == "nt":
            options = ["-p:NaqelPortable=true"]
    else:
        project, framework = "src/Server/Naqel.Server", "net10.0"
    run("dotnet", "publish", project, "--configuration", "Release", "--framework", framework, "--runtime", runtime,
        "--self-contained", "true", "--output", folder, f"-p:VersionSuffix={suffix}", *options)
    shutil.copy(ROOT / "LICENSE.md", folder)


def add_plugins(folder, suffix):
    """Puts Naqel's own plugins beside the app, which installs them as it starts (NaqelAppOptions.IncludedPlugins)."""
    run("dotnet", "pack", "plugins/Plugins.slnx", "--configuration", "Release", "--output", folder / "plugins", f"-p:VersionSuffix={suffix}")
    projects = {path.stem for path in ROOT.glob("plugins/*/src/*/*.csproj")}
    packed = list((folder / "plugins").glob("*.nupkg"))
    if not projects or len(packed) != len(projects):
        sys.exit(f"{len(packed)} of {len(projects)} plugins were packed")


def mode(path):
    """A file's rights on Linux, also when it's packed on Windows, which has none: programs and scripts run."""
    with path.open("rb") as file:
        start = file.read(4)
    return 0o755 if start == b"\x7fELF" and path.suffix != ".so" or start[:2] == b"#!" else 0o644


def tar(folder, name, target):
    def entry(info):
        info.uid = info.gid = 0
        info.uname = info.gname = "root"
        info.mode = 0o755 if info.isdir() else mode(folder / Path(info.name).relative_to(name))
        return info

    with tarfile.open(target, "w:gz") as archive:
        archive.add(folder, name, filter=entry)


def zipped(folder, name, target):
    with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(folder.rglob("*")):
            if path.is_file():
                archive.write(path, Path(name) / path.relative_to(folder))


def deb(folder, version, work, target):
    root = work / "deb"
    shutil.copytree(folder, root / "usr/lib/naqel")
    for source, place in (("deploy/linux/naqel.desktop", "usr/share/applications/naqel.desktop"),
                          ("src/Server/Naqel.Web/src/assets/logo.svg", "usr/share/icons/hicolor/scalable/apps/naqel.svg"),
                          ("LICENSE.md", "usr/share/doc/naqel/copyright")):
        (root / place).parent.mkdir(parents=True, exist_ok=True)
        shutil.copy(ROOT / source, root / place)
    for path in [root, *root.rglob("*")]:
        path.chmod(0o755 if path.is_dir() else mode(path))
    (root / "usr/bin").mkdir(mode=0o755)
    (root / "usr/bin/naqel").symlink_to("../lib/naqel/Naqel")
    size = sum(path.stat().st_size for path in root.rglob("*") if path.is_file() and not path.is_symlink()) // 1024
    (root / "DEBIAN").mkdir(mode=0o755)
    # A ~ sorts before the release itself, as a prerelease's - does elsewhere
    (root / "DEBIAN/control").write_text(f"""Package: naqel
Version: {version.replace('-', '~')}
Architecture: amd64
Maintainer: Proless <61435433+Proless@users.noreply.github.com>
Installed-Size: {size}
Depends: {DEPENDS}
Recommends: libnotify-bin
Section: net
Priority: optional
Homepage: https://github.com/Proless/Naqel
Description: Hub for data transfers
 Naqel transfers files between links, servers, network shares and folders, over
 HTTP, and over SFTP, SMB, WebDAV, BitTorrent and more, which plugins add. It can
 also manage a Naqel Server.
""", encoding="utf-8", newline="\n")
    run("dpkg-deb", "--root-owner-group", "--build", root, target)


def inno_setup():
    found = shutil.which("iscc")
    places = [Path(os.environ.get(name, "")) / f"Inno Setup {version}/ISCC.exe"
              for version in (7, 6) for name in ("ProgramFiles", "ProgramFiles(x86)")]
    return found or next((place for place in places if place.exists()), None)


def pack(options, folder, name, version, work, output):
    """The packages of the app in the folder, named so; those that can't be made here are left out."""
    windows = options.runtime == "win-x64"
    built = [output / (f"{name}.zip" if windows else f"{name}.tar.gz")]
    (zipped if windows else tar)(folder, name, built[0])
    if options.app != "desktop":
        return built
    installer = inno_setup() if windows else shutil.which("dpkg-deb")
    if installer is None:
        message = f"{'Inno Setup' if windows else 'dpkg-deb'} isn't installed"
        if options.all:
            sys.exit(message)
        print(f"{message}, so its package is left out")
    elif windows:
        built.append(output / f"{name}-setup.exe")
        run(installer, "/Qp", f"/DVersion={version}", f"/DSource={folder}", f"/DOutput={output}",
            f"/DName={name}-setup", ROOT / "deploy/windows/naqel.iss")
    else:
        built.append(output / f"{name}.deb")
        deb(folder, version, work / f"deb-{name}", built[-1])
    return built


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("app", choices=["desktop", "server"])
    parser.add_argument("runtime", choices=SYSTEMS)
    parser.add_argument("--suffix", default="dev")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts")
    parser.add_argument("--full", action="store_true")
    parser.add_argument("--all", action="store_true")
    options = parser.parse_args()
    if options.app == "desktop" and options.runtime == "linux-arm64":
        parser.error("There's no desktop app for linux-arm64")

    output = options.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    version = release.current() + (f"-{options.suffix}" if options.suffix else "")
    name = f"naqel-{options.app}-{SYSTEMS[options.runtime]}"
    with tempfile.TemporaryDirectory() as temporary:
        work = Path(temporary)
        folder = work / name
        publish(options.app, options.runtime, options.suffix, folder)
        if options.app == "server" and options.runtime != "win-x64":
            for file in ("naqel-server.service", "naqel-server.conf", "install-server.sh"):
                shutil.copy(ROOT / "deploy/linux" / file, folder)
        built = pack(options, folder, name, version, work, output)
        if options.full:
            add_plugins(folder, options.suffix)
            full = folder.rename(work / f"{name}-full")
            built += pack(options, full, full.name, version, work, output)
    for file in built:
        print(f"{file.name}: Naqel {version}, {file.stat().st_size / 1e6:.0f} MB")


if __name__ == "__main__":
    main()
