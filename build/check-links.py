#!/usr/bin/env python3
"""Checks that every relative link in the repository's Markdown files resolves, anchors included.

    python3 build/check-links.py
"""
import os
import re
import subprocess
import sys

root = subprocess.run(['git', 'rev-parse', '--show-toplevel'], capture_output=True, text=True, check=True).stdout.strip()
os.chdir(root)


def anchors(path):
    """The anchors GitHub makes for a Markdown file's headings."""
    found = set()
    for line in open(path, encoding='utf-8'):
        heading = re.match(r'#{1,6}\s+(.*)', line)
        if heading:
            slug = re.sub(r'[^\w\- ]', '', heading.group(1).strip().lower()).replace(' ', '-')
            found.add(slug)
    return found


broken = []
files = subprocess.run(['git', 'ls-files', '*.md'], capture_output=True, text=True, check=True).stdout.split()
for source in files:
    text = open(source, encoding='utf-8').read()
    # Links in code blocks aren't links
    text = re.sub(r'```.*?```', '', text, flags=re.S)
    for target in re.findall(r'\]\(([^)\s]+)\)', text):
        if re.match(r'[a-z][a-z0-9+.-]*:', target):
            continue
        path, _, anchor = target.partition('#')
        resolved = os.path.normpath(os.path.join(os.path.dirname(source), path)) if path else source
        if not os.path.exists(resolved):
            broken.append(f'{source}: {target} (no such file)')
        elif anchor and resolved.endswith('.md') and anchor not in anchors(resolved):
            broken.append(f'{source}: {target} (no such heading)')

for link in broken:
    print(link)
print(f'{len(files)} files, {len(broken)} broken links')
sys.exit(1 if broken else 0)
