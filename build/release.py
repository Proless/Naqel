#!/usr/bin/env python3
"""Naqel's versions, and what a release has to keep to.

Naqel has one version, for the apps and the libraries (src/Directory.Build.props), and a release is the tag
v<version>, or v<version>-<suffix>, such as v1.2.0-preview.1, for a preview of it. The contracts, Naqel.Abstractions
and Naqel.Plugins, have a version of their own (src/Libraries/Contracts.props), and so has each plugin (its project),
released with the rest when it's new; a plugin's has no suffix in any release.

Commands:

    check              fails when something changed since the last release but the version isn't above it, or when the
                       plugin contracts or a plugin changed but their version isn't above the one released
    version            prints Naqel's version
    suffix <tag>       prints the suffix of a release's tag, nothing for a stable one, and fails unless the tag is a
                       release of the version the code has
"""

import re
import subprocess
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
VERSION = "src/Directory.Build.props"
CONTRACTS = ("src/Libraries/Naqel.Abstractions", "src/Libraries/Naqel.Plugins")
CONTRACTS_VERSION = "src/Libraries/Contracts.props"
# Where the releases before there were two packages have it
CONTRACTS_VERSION_BEFORE = "src/Libraries/Naqel.Abstractions/Naqel.Abstractions.csproj"
PLUGINS = "src/Plugins"
PACKAGES = "Directory.Packages.props"


def git(*args):
    return subprocess.run(["git", *args], cwd=ROOT, check=True, capture_output=True, text=True, encoding="utf-8").stdout


def prefix(text, path):
    match = re.search(r"<VersionPrefix>\s*(\d+\.\d+\.\d+)\s*</VersionPrefix>", text)
    if match is None:
        sys.exit(f"{path} has no VersionPrefix such as 1.2.3")
    return match.group(1)


def current(path=VERSION):
    return prefix((ROOT / path).read_text(encoding="utf-8"), path)


def key(version):
    """Orders versions as semantic versioning does: a prerelease before its release, its parts by number or text."""
    core, _, pre = version.partition("-")
    numbers = tuple(int(n) for n in core.split("."))
    if not pre:
        return (numbers, 1, ())
    return (numbers, 0, tuple((0, int(p), "") if p.isdigit() else (1, 0, p) for p in pre.split(".")))


def last_release():
    tags = [tag for tag in git("tag", "--list", "v*").split() if re.fullmatch(r"v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?", tag)]
    return max(tags, key=lambda tag: key(tag[1:]), default=None)


def changed_since(tag, path):
    return [file for file in git("diff", "--name-only", tag, "HEAD", "--", path).splitlines() if not file.endswith(".md")]


def released_file(tag, path):
    """A file as a release had it, or None where it had none."""
    found = subprocess.run(["git", "show", f"{tag}:{path}"], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    return found.stdout if found.returncode == 0 else None


def contents_of(project):
    """What a plugin's package is made of: the folders of its project and of the libraries it carries, but for the
    contracts, which Naqel has itself, and the names of the packages they use."""
    folders, packages, waiting = [], set(), [ROOT / project]
    while waiting:
        file = waiting.pop()
        folder = file.parent.relative_to(ROOT).as_posix()
        if folder in folders or folder in CONTRACTS:
            continue
        folders.append(folder)
        text = file.read_text(encoding="utf-8")
        packages.update(re.findall(r'<PackageReference Include="([^"]+)"', text))
        waiting += [(file.parent / path.replace("\\", "/")).resolve() for path in re.findall(r'<ProjectReference Include="([^"]+)"', text)]
        folders += [(file.parent / path.replace("\\", "/")).resolve().relative_to(ROOT).as_posix() for path in re.findall(r'<Compile Include="(\.\.[^"]+)"', text)]
    return folders, packages


def package_versions(text):
    return dict(re.findall(r'<PackageVersion Include="([^"]+)" Version="([^"]+)"', text or ""))


def released_contracts(tag):
    text = released_file(tag, CONTRACTS_VERSION) or released_file(tag, CONTRACTS_VERSION_BEFORE)
    return prefix(text or "", f"The contracts in {tag}")


def plugin_problems(tag):
    versions, released_versions = package_versions((ROOT / PACKAGES).read_text(encoding="utf-8")), package_versions(released_file(tag, PACKAGES))
    # A plugin runs only on the major version of the contracts it's built against
    rebuilt = current(CONTRACTS_VERSION).split(".")[0] != released_contracts(tag).split(".")[0]
    for path in sorted((ROOT / PLUGINS).glob("*/*.csproj")):
        project = path.relative_to(ROOT).as_posix()
        # Every plugin says its own: without one, it would quietly have Naqel's
        version = current(project)
        before = released_file(tag, project)
        if before is None:
            continue
        folders, packages = contents_of(project)
        changed = sorted({file for folder in folders for file in changed_since(tag, folder)})
        changed += sorted(package for package in packages if versions.get(package) != released_versions.get(package))
        if rebuilt:
            changed.append("the major version of the plugin contracts")
        # Releases before plugins had a version of their own gave them Naqel's
        match = re.search(r"<VersionPrefix>\s*(\d+\.\d+\.\d+)", before)
        released = match.group(1) if match else prefix(git("show", f"{tag}:{VERSION}"), f"{VERSION} in {tag}")
        if changed and key(version) <= key(released):
            yield (f"{path.stem} changed since {tag}, which has {released}, but its version is {version}: raise VersionPrefix "
                   f"in {project} (changed: {', '.join(changed[:3])}{', …' if len(changed) > 3 else ''})")


def problems():
    tag = last_release()
    if tag is None:
        return
    if changed_since(tag, "src") and key(current()) <= key(tag[1:]):
        yield f"src changed since {tag}, but the version is {current()}: raise VersionPrefix in {VERSION}"
    if any(changed_since(tag, folder) for folder in CONTRACTS):
        # A preview's suffix is the contracts' too
        released = released_contracts(tag) + "".join(tag.partition("-")[1:])
        if key(current(CONTRACTS_VERSION)) <= key(released):
            yield (f"The plugin contracts changed since {tag}, which has {released}, but their version is "
                   f"{current(CONTRACTS_VERSION)}: raise VersionPrefix in {CONTRACTS_VERSION}")
    yield from plugin_problems(tag)


def check():
    found = list(problems())
    for problem in found:
        print(f"::error::{problem}")
    if found:
        sys.exit(1)
    print(f"Naqel {current()}, plugin contracts {current(CONTRACTS_VERSION)}; the last release is {last_release()}.")


if __name__ == "__main__":
    match sys.argv[1:]:
        case ["check"]:
            check()
        case ["version"]:
            print(current())
        case ["suffix", tag]:
            core, _, suffix = tag.partition("-")
            if core != f"v{current()}" or not re.fullmatch(r"([0-9A-Za-z.]+)?", suffix) or tag.endswith("-"):
                sys.exit(f"The tag {tag} doesn't fit the code, whose version is {current()}")
            print(suffix)
        case _:
            sys.exit(__doc__)
