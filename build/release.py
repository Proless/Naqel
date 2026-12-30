#!/usr/bin/env python3
"""Naqel's versions, and what a release has to keep to.

Naqel has one version, for the apps and the libraries (src/Directory.Build.props), and a release is the tag
v<version>, or v<version>-<suffix>, such as v1.2.0-preview.1, for a preview of it. The contracts, Naqel.Abstractions
and Naqel.Plugins, have a version of their own (src/Libraries/Contracts.props), released with the rest when it's new.

Each plugin has its own (its project) and its own releases, which have nothing to do with Naqel's: the tag
<folder>-v<version>, such as yt-dlp-v1.2.0, with the plugin's folder in plugins/.

Commands:

    check              fails when something changed since the last release but the version isn't above it, or when the
                       plugin contracts changed but their version isn't above the one released
    version            prints Naqel's version
    suffix <tag>       prints the suffix of a release's tag, nothing for a stable one, and fails unless the tag is a
                       release of the version the code has
    plugin <tag>       prints what a plugin's release needs, a line for each: its folder, id, title, version, suffix and
                       last release's tag; fails unless the tag is a release of the version the plugin has, and a newer one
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
PLUGINS = "plugins"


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


def last_release(name="", but=None):
    """The highest release's tag, of Naqel or, with <folder>- as the name, of a plugin."""
    tags = [tag for tag in git("tag", "--list", f"{name}v*").split() if tag != but and re.fullmatch(re.escape(name) + r"v\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?", tag)]
    return max(tags, key=lambda tag: key(tag[len(name) + 1:]), default=None)


def suffix_of(tag, start):
    """The suffix of a release's tag that starts with v<the code's version>."""
    rest = tag[len(start):]
    if not tag.startswith(start) or not re.fullmatch(r"(-[0-9A-Za-z]+(\.[0-9A-Za-z]+)*)?", rest):
        sys.exit(f"The tag {tag} doesn't fit the code, whose version is {start.rpartition('v')[2]}")
    return rest[1:]


def changed_since(tag, path):
    return [file for file in git("diff", "--name-only", tag, "HEAD", "--", path).splitlines() if not file.endswith(".md")]


def released_file(tag, path):
    """A file as a release had it, or None where it had none."""
    found = subprocess.run(["git", "show", f"{tag}:{path}"], cwd=ROOT, capture_output=True, text=True, encoding="utf-8")
    return found.stdout if found.returncode == 0 else None


def released_contracts(tag):
    text = released_file(tag, CONTRACTS_VERSION) or released_file(tag, CONTRACTS_VERSION_BEFORE)
    return prefix(text or "", f"The contracts in {tag}")


def plugin_projects():
    """The plugins' projects, by the names of their folders."""
    return {path.parents[2].name: path for path in sorted((ROOT / PLUGINS).glob("*/src/*/*.csproj"))}


def plugin(tag):
    name = re.split(r"-v(?=\d)", tag)[0]
    project = plugin_projects().get(name)
    if project is None:
        sys.exit(f"The tag {tag} names none of the plugins: {', '.join(plugin_projects())}")
    version = current(project.relative_to(ROOT))
    suffix = suffix_of(tag, f"{name}-v{version}")
    full, last = f"{version}-{suffix}" if suffix else version, last_release(f"{name}-", but=tag)
    if last and key(full) <= key(last[len(name) + 2:]):
        sys.exit(f"{tag} isn't newer than {last}: raise VersionPrefix in {project.relative_to(ROOT).as_posix()}")
    title = re.search(r"<Title>(.+?)</Title>", project.read_text(encoding="utf-8")).group(1)
    for what, value in {"folder": name, "id": project.stem, "title": title, "version": full, "suffix": suffix, "last": last or ""}.items():
        print(f"{what}={value}")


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
            print(suffix_of(tag, f"v{current()}"))
        case ["plugin", tag]:
            plugin(tag)
        case _:
            sys.exit(__doc__)
