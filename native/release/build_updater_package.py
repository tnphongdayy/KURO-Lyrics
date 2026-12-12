#!/usr/bin/env python3
"""Build a Native 4 beta archive that the existing KURO Update Center can install.

Usage: python native/release/build_updater_package.py NATIVE_DIST STUDIO_3_1_4_ZIP OUTPUT_ZIP
"""
from __future__ import annotations

import hashlib
import pathlib
import sys
import zipfile

EXPECTED_STUDIO_SHA = "580e1f17dcda75b11d92c86a426def297011786c611996fd47c724395ab8332a"
PACKAGE_PREFIX = None  # Determined from the release ZIP filename
STUDIO_PREFIX = "KURO_Studio_3_1/"

REQUIRED = (
    "Install-Visual.ps1",
    "Install-Native.ps1",
    "Restore-Native.ps1",
    "NativeRegistry.ps1",
    "NativeProcess.ps1",
    "NativeHost/Kuro.NativeHost.exe",
    "Rainmeter/Engine.lua",
    "Rainmeter/NativeAdapter.lua",
    "Rainmeter/Studio.lua",
    "Rainmeter/Player.lua",
    "Rainmeter/StudioMeasures.inc",
    "skin/Pure.ini",
    "skin/@Resources/Engine.lua",
)

def sha256(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()

def make_package(dist: pathlib.Path, stable: pathlib.Path, output: pathlib.Path) -> None:
    if not dist.is_dir():
        raise RuntimeError("Native build directory not found")
    if sha256(stable.read_bytes()) != EXPECTED_STUDIO_SHA:
        raise RuntimeError("Unverified Studio v3.1.4 baseline. Refusing to publish.")

    prefix = output.stem.removesuffix("_Updater") + "/"
    if not prefix.startswith("KURO_Native_v4_") or not prefix.endswith("/"):
        raise RuntimeError("Unexpected KURO Native release filename")
    payload: dict[str, bytes] = {}
    for path in sorted(dist.rglob("*")):
        if not path.is_file() or path.suffix.lower() in {".pdb", ".tmp", ".log"}:
            continue
        relative = path.relative_to(dist).as_posix()
        if relative.startswith(".") or ".." in path.parts:
            raise RuntimeError(f"Unsafe native path: {relative}")
        payload[relative] = path.read_bytes()

    release_path = pathlib.Path(__file__).resolve().parent
    payload["Install-Visual.ps1"] = (release_path / "Install-Visual.ps1").read_bytes()

    # Genuine Studio files are included as compatibility markers because KURO
    # Update Center 1.0 insists on them. Native's installer DOES NOT overwrite
    # the user's Studio with these baseline markers.
    with zipfile.ZipFile(stable) as z:
        for relative in ("skin/Pure.ini", "skin/@Resources/Engine.lua"):
            payload[relative] = z.read(STUDIO_PREFIX + relative)

    for relative in REQUIRED:
        if relative not in payload or not payload[relative]:
            raise RuntimeError(f"Package missing required item: {relative}")

    # Ensure the newest NativeHost and adapter are present, not merely a
    # renamed zip. Explicitly preserve native beta's standalone installer.
    if not payload["NativeHost/Kuro.NativeHost.exe"].startswith(b"MZ"):
        raise RuntimeError("NativeHost is not a Windows executable")
    if b"RefreshLyrics" not in payload["Rainmeter/NativeAdapter.lua"]:
        raise RuntimeError("The improved lyrics retry adapter is missing")
    if b"Get-KuroAutorunValue" not in payload["Install-Native.ps1"]:
        raise RuntimeError("Missing PowerShell 5.1 autorun fix")

    manifest = "".join(f"{sha256(content)}  {name}\n" for name, content in sorted(payload.items()))
    payload["SHA256SUMS.txt"] = manifest.encode("ascii")
    output.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(output, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
        for name, content in sorted(payload.items()):
            info = zipfile.ZipInfo(prefix + name, date_time=(2026, 12, 11, 14, 0, 0))
            info.compress_type = zipfile.ZIP_DEFLATED
            info.external_attr = 0o644 << 16
            z.writestr(info, content, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)

    with zipfile.ZipFile(output) as z:
        names = z.namelist()
        if len(names) != len(payload) or any(not x.startswith(prefix) for x in names):
            raise RuntimeError("ZIP entry validation failed")
        for name, content in payload.items():
            if z.read(prefix + name) != content:
                raise RuntimeError("ZIP round-trip mismatch: " + name)
        unpacked = sum(x.file_size for x in z.infolist())
        if unpacked > 128 * 1024 * 1024 or len(names) > 550:
            raise RuntimeError("ZIP exceeds the updater extraction limits")
    if output.stat().st_size > 64 * 1024 * 1024:
        raise RuntimeError("ZIP exceeds KURO Updater download limit")
    print(f"Verified {len(payload) - 1} files: {output.name}")
    print(f"ZIP SHA256: {sha256(output.read_bytes())}")
    print(f"Archive size: {output.stat().st_size} bytes")
    print(f"Expanded size: {unpacked} bytes")


if __name__ == "__main__":
    if len(sys.argv) != 4:
        sys.exit("Usage: build_updater_package.py NATIVE_DIST STUDIO_3_1_4_ZIP OUTPUT_ZIP")
    make_package(*(pathlib.Path(p) for p in sys.argv[1:]))
