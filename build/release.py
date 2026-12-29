#!/usr/bin/env python3
"""Naqel's versions, and what a release has to keep to.

Naqel has one version, for the apps, the libraries and the plugins that come with it (src/Directory.Build.props), and
a release is the tag v<version>, or v<version>-<suffix>, such as v1.2.0-preview.1, for a preview of it. Only
Naqel.Abstractions, the plugin contracts, has a version of its own (its project), released with the rest when it's new.

Commands:

    check              fails when something changed since the last release but the version isn't above it, or when the
                       plugin contracts changed but their version isn't above the one released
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
CONTRACTS = "src/Libraries/Naqel.Abstractions"
CONTRACTS_VERSION = f"{CONTRACTS}/Naqel.Abstractions.csproj"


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


def problems():
    tag = last_release()
    if tag is None:
        return
    if changed_since(tag, "src") and key(current()) <= key(tag[1:]):
        yield f"src changed since {tag}, but the version is {current()}: raise VersionPrefix in {VERSION}"
    if changed_since(tag, CONTRACTS):
        # A preview's suffix is the contracts' too
        released = prefix(git("show", f"{tag}:{CONTRACTS_VERSION}"), f"{CONTRACTS_VERSION} in {tag}") + "".join(tag.partition("-")[1:])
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
            core, _, suffix = tag.partition("-")
            if core != f"v{current()}" or not re.fullmatch(r"([0-9A-Za-z.]+)?", suffix) or tag.endswith("-"):
                sys.exit(f"The tag {tag} doesn't fit the code, whose version is {current()}")
            print(suffix)
        case _:
            sys.exit(__doc__)
