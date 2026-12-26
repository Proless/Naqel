#!/usr/bin/env python3
"""Naqel's parts, their versions and their releases.

Each part has its own version and its own release tag:

    v<version>                   the app: the server's image (src/Directory.Build.props)
    libraries/v<version>         Naqel.Core, Naqel.Http, Naqel.WebDav, Naqel.Sftp and Naqel.Smb (src/Libraries/Directory.Build.props)
    abstractions/v<version>      Naqel.Abstractions, the plugin contracts (its project)
    plugins/<name>/v<version>    a plugin, such as plugins/http/v1.0.0 for Naqel.Plugin.Http (its project)

Commands:

    check            fails when a part changed since its last release but its version wasn't raised above it
    pending          lists the parts with changes since their last release, and their versions
    packages <tag>   checks a release tag against its part's version and prints the packages it publishes

A part's files are its projects' folders and those of the projects they reference, but for references with
Private="false" (Naqel.Abstractions in a plugin, which the app brings): what's in its packages. The app's are all of
src and deploy/docker, as it brings everything. The suffix (VersionSuffix in src/Directory.Build.props) is everyone's.
"""

import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def read(path):
    return (ROOT / path).read_text(encoding="utf-8")


def element(text, name):
    match = re.search(rf"<{name}>([^<]*)</{name}>", text)
    return match.group(1).strip() if match else None


def suffix():
    return element(read("src/Directory.Build.props"), "VersionSuffix") or ""


def full(prefix):
    return f"{prefix}-{suffix()}" if suffix() else prefix


def referenced(project, seen=None):
    """The folders of a project, of the source it compiles in from elsewhere, and of the projects it references, but for those it doesn't carry."""
    seen = seen if seen is not None else set()
    folder = project.parent
    if folder in seen:
        return seen
    seen.add(folder)
    text = project.read_text(encoding="utf-8")
    for match in re.finditer(r'<ProjectReference\s+Include="([^"]+)"([^>]*)>', text):
        if 'Private="false"' in match.group(2):
            continue
        referenced((folder / match.group(1).replace("\\", "/")).resolve(), seen)
    # Source compiled in from outside its folder, such as what the notification plugins share
    for match in re.finditer(r'<Compile\s+Include="(\.\.[^"]+)"', text):
        seen.add((folder / match.group(1).replace("\\", "/")).resolve().parent)
    return seen


def parts():
    """Every part: its name, tag prefix, version, files and the packages it publishes."""
    libraries = ["src/Libraries/Naqel.Core/Naqel.Core.csproj", "src/Libraries/Naqel.Http/Naqel.Http.csproj", "src/Libraries/Naqel.WebDav/Naqel.WebDav.csproj", "src/Libraries/Naqel.Sftp/Naqel.Sftp.csproj", "src/Libraries/Naqel.Smb/Naqel.Smb.csproj"]
    found = [
        {
            "name": "app",
            "prefix": "v",
            "version": full(element(read("src/Directory.Build.props"), "VersionPrefix")),
            "paths": ["src", "deploy/docker"],
            "packages": [],
        },
        {
            "name": "libraries",
            "prefix": "libraries/v",
            "version": full(element(read("src/Libraries/Directory.Build.props"), "VersionPrefix")),
            "paths": sorted({str(folder.relative_to(ROOT)) for project in libraries for folder in referenced(ROOT / project)}),
            "packages": ["Naqel.Core", "Naqel.Http", "Naqel.WebDav", "Naqel.Sftp", "Naqel.Smb"],
        },
        {
            "name": "abstractions",
            "prefix": "abstractions/v",
            "version": full(element(read("src/Libraries/Naqel.Abstractions/Naqel.Abstractions.csproj"), "VersionPrefix")),
            "paths": ["src/Libraries/Naqel.Abstractions"],
            "packages": ["Naqel.Abstractions"],
        },
    ]
    for project in sorted((ROOT / "src/Plugins").glob("Naqel.Plugin.*/Naqel.Plugin.*.csproj")):
        id = project.stem
        version = element(project.read_text(encoding="utf-8"), "VersionPrefix")
        if version is None:
            sys.exit(f"{project.relative_to(ROOT)} has no VersionPrefix: every plugin has its own version")
        found.append({
            "name": id[len("Naqel.Plugin."):].lower(),
            "prefix": f"plugins/{id[len('Naqel.Plugin.'):].lower()}/v",
            "version": full(version),
            "paths": sorted(str(folder.relative_to(ROOT)) for folder in referenced(project)),
            "packages": [id],
        })
    return found


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True).stdout.strip()


def key(version):
    """Orders versions as semantic versioning does: a prerelease before its release, its parts by number or text."""
    core, _, pre = version.partition("-")
    numbers = tuple(int(n) for n in core.split("."))
    if not pre:
        return (numbers, 1, ())
    return (numbers, 0, tuple((0, int(p), "") if p.isdigit() else (1, 0, p) for p in pre.split(".")))


def last_release(part):
    tags = [tag for tag in git("tag", "--list", part["prefix"] + "*").splitlines() if re.fullmatch(re.escape(part["prefix"]) + r"\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?", tag)]
    return max(tags, key=lambda tag: key(tag[len(part["prefix"]):]), default=None)


def changed_since(tag, paths):
    return git("diff", "--name-only", tag, "HEAD", "--", *paths).splitlines()


def check():
    problems = []
    for part in parts():
        tag = last_release(part)
        if tag is None:
            continue
        released = tag[len(part["prefix"]):]
        if key(part["version"]) < key(released):
            problems.append(f"{part['name']}: its version {part['version']} is older than its release {tag}")
        elif part["version"] == released and changed_since(tag, part["paths"]):
            problems.append(f"{part['name']}: changed since its release {tag}, but its version is still {released}; raise it")
    for problem in problems:
        print(f"::error::{problem}")
    if problems:
        sys.exit(1)
    print("Every part that changed since its release has a newer version.")


def pending():
    for part in parts():
        tag = last_release(part)
        if tag is None:
            print(f"{part['name']} {part['version']}: never released")
        elif changed_since(tag, part["paths"]):
            print(f"{part['name']} {part['version']}: changed since {tag}")


def packages(tag):
    for part in parts():
        if tag.startswith(part["prefix"]) and re.fullmatch(r"\d.*", tag[len(part["prefix"]):]):
            version = tag[len(part["prefix"]):]
            if version != part["version"]:
                sys.exit(f"The tag {tag} says {version}, but {part['name']}'s version is {part['version']}")
            for package in part["packages"]:
                print(f"{package}.{version}.nupkg")
            return
    sys.exit(f"{tag} isn't a release tag of any part")


if __name__ == "__main__":
    command = sys.argv[1] if len(sys.argv) > 1 else ""
    if command == "check":
        check()
    elif command == "pending":
        pending()
    elif command == "packages" and len(sys.argv) == 3:
        packages(sys.argv[2])
    else:
        sys.exit(__doc__)
