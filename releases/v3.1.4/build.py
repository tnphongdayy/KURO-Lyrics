#!/usr/bin/env python3
"""Build KURO 3.1.4 from the public, verified 3.1.3 release plus a text delta."""
from __future__ import annotations

import base64
import hashlib
import json
import pathlib
import sys
import zipfile
import zlib

PREVIOUS_SHA256 = "ee6ed4466f6b78bee231ce62c94d1c61cd72ab56f9073d88ebeb3d142d3b9b8b"
PREFIX = "KURO_Studio_3_1/"

def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()

def main(source: str, destination: str) -> None:
    source_path = pathlib.Path(source)
    if sha256(source_path.read_bytes()) != PREVIOUS_SHA256:
        raise ValueError("Base release v3.1.3 differs from the reviewed ZIP")

    delta_path = pathlib.Path(__file__).with_name("patch.b85")
    patch = json.loads(zlib.decompress(base64.b85decode(delta_path.read_bytes())))
    with zipfile.ZipFile(source_path, "r") as source_zip:
        archive = {}
        for name in source_zip.namelist():
            if name.endswith("/"):
                continue
            if not name.startswith(PREFIX):
                raise ValueError(f"Unexpected base ZIP entry: {name}")
            archive[name[len(PREFIX):]] = source_zip.read(name)

    for name, action in patch.items():
        if not name or name.startswith("/") or ".." in name.split("/"):
            raise ValueError(f"Invalid patch path: {name}")
        kind = action["op"]
        if kind == "delete":
            if name not in archive:
                raise ValueError(f"Delete target missing: {name}")
            del archive[name]
        elif kind == "add":
            if name in archive:
                raise ValueError(f"Added file already exists: {name}")
            archive[name] = base64.b64decode(action["data"])
        elif kind == "patch":
            if name not in archive:
                raise ValueError(f"Patch target missing: {name}")
            lines = archive[name].splitlines(keepends=True)
            for lo, hi, base64_data in sorted(action["edits"], key=lambda e: e[0], reverse=True):
                if not (0 <= lo <= hi <= len(lines)):
                    raise ValueError(f"Invalid edit range in {name}")
                lines[lo:hi] = [base64.b64decode(base64_data)]
            archive[name] = b"".join(lines)
            if sha256(archive[name]) != action["hash"]:
                raise ValueError(f"Patch verification failed: {name}")
        else:
            raise ValueError(f"Unsupported patch operation: {kind}")

    archive.pop("SHA256SUMS.txt", None)
    manifest = "".join(f"{sha256(data)}  {name}\n" for name, data in sorted(archive.items()))
    archive["SHA256SUMS.txt"] = manifest.encode("utf-8")
    if len(archive) != 39 or "Install-Visual.ps1" not in archive:
        raise ValueError("Unexpected built package contents")

    output = pathlib.Path(destination)
    output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(output, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as result:
        for name in sorted(archive):
            zi = zipfile.ZipInfo(PREFIX + name, date_time=(2026, 12, 11, 14, 0, 0))
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.external_attr = 0o644 << 16
            result.writestr(zi, archive[name], compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    with zipfile.ZipFile(output) as result:
        for name, expected in archive.items():
            if result.read(PREFIX + name) != expected:
                raise ValueError(f"ZIP verification failed for {name}")
    print(f"KURO {output.name}: {len(archive)} files, SHA256={sha256(output.read_bytes())}")

if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit("Usage: build.py BASE_3_1_3.zip OUT_3_1_4.zip")
    main(sys.argv[1], sys.argv[2])
