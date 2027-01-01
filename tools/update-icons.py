"""Refresh bundled agent icons. Requires resvg-py==0.6.0 only at update time."""
import base64
import hashlib
import io
import sys
import tarfile
from pathlib import Path
from urllib.request import urlopen

import resvg_py

VERSION = "1.107.0"
SHA512 = "eCcev8PGmtOMm67S/bzLHM/XH9XOMbdv5PW8h2gfpT7O81DbD+dz+91+I5P9YPS1HdLXViXFsHZH/jUBBvJNcA=="
ICONS = {"codex": "openai", "antigravity": "antigravity-color", "claude": "claude-color", "opencode": "opencode"}
ROOT = Path(__file__).resolve().parents[1]
URL = f"https://registry.npmjs.org/@lobehub/icons-static-svg/-/icons-static-svg-{VERSION}.tgz"


def refresh():
    if len(sys.argv) > 1:
        data = Path(sys.argv[1]).read_bytes()
    else:
        with urlopen(URL, timeout=30) as response:
            data = response.read()
    if hashlib.sha512(data).digest() != base64.b64decode(SHA512):
        raise ValueError("Unexpected Lobe Icons archive checksum")

    sources = ROOT / "tools" / "icons"
    assets = ROOT / "Desktop" / "Assets" / "Agents"
    for folder in (sources, assets):
        folder.mkdir(parents=True, exist_ok=True)
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as archive:
        for agent, name in ICONS.items():
            svg = archive.extractfile(f"package/icons/{name}.svg").read()
            artwork = svg.decode()
            if name in ("openai", "opencode"):
                # Keep dark monochrome logos visible on both themes.
                artwork = artwork.replace('width="1em"', 'width="20"').replace('height="1em"', 'height="20"')
                artwork = (
                    '<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 24 24" width="24" height="24">'
                    '<rect width="24" height="24" rx="5" fill="white"/>'
                    f'<g transform="translate(2 2)">{artwork}</g></svg>'
                )
            png = resvg_py.svg_to_bytes(svg_string=artwork, width=72, height=72)
            (sources / f"{agent}.svg").write_bytes(svg)
            (assets / f"{agent}.png").write_bytes(png)


if __name__ == "__main__":
    refresh()
