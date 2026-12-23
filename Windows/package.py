"""Publish a self-contained Windows x64 ZIP. Build prerequisites: .NET 8, Python 3, curl."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import sys
import subprocess
import tempfile
import xml.etree.ElementTree as ET
import zipfile

source = Path(__file__).resolve().parent
version = ET.parse(source / "VideoDownloader.csproj").findtext("PropertyGroup/Version")
archive = source.parent / "build" / f"视频下载器 {version} Windows x64 便携版.zip"
cache = Path(os.environ.get("VIDEO_DOWNLOADER_ASSET_CACHE", Path.home() / ".cache" / "VideoDownloader" / "windows-x64"))

# Pinned upstream release files. Map only the archive members used by this app.
ff = "ffmpeg-9.1-essentials_build"
assets = [
    ("yt-dlp-2026.11.23.exe", "https://github.com/yt-dlp/yt-dlp/releases/download/2026.11.23/yt-dlp.exe",
     "622ed48023cac1daa52a3bf3a6ac38f03514de214b5f0fa069389fd0f6d17e5c", {None: "tools/yt-dlp.exe"}),
    (ff + ".zip", f"https://www.gyan.dev/ffmpeg/builds/packages/{ff}.zip",
     "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
     {ff + "/bin/ffmpeg.exe": "tools/ffmpeg.exe", ff + "/bin/ffprobe.exe": "tools/ffprobe.exe",
      ff + "/LICENSE": "licenses/ffmpeg/LICENSE.txt", ff + "/README.txt": "licenses/ffmpeg/BUILD.txt"}),
    ("deno-v2.9.8.zip", "https://github.com/denoland/deno/releases/download/v2.9.8/deno-x86_64-pc-windows-msvc.zip",
     "cba84b26e0df5ae7f74fc66b86a95b866872a86292ebd84fa1e959927edd93bf", {"deno.exe": "tools/deno.exe"}),
    ("deno-LICENSE.txt", "https://raw.githubusercontent.com/denoland/deno/v2.9.8/LICENSE.md",
     "f62497fffecc0852960c8d3e6934b9db86d16396e9b604072e923892cae3a588", {None: "licenses/deno/LICENSE.txt"}),
    ("yt-dlp-LICENSE.txt", "https://raw.githubusercontent.com/yt-dlp/yt-dlp/2026.11.23/LICENSE",
     "7e12e5df4bae12cb21581ba157ced20e1986a0508dd10d0e8a4ab9a4cf94e85c", {None: "licenses/yt-dlp/SOURCE-LICENSE.txt"}),
    ("yt-dlp-THIRD_PARTY_LICENSES.txt", "https://raw.githubusercontent.com/yt-dlp/yt-dlp/2026.11.23/THIRD_PARTY_LICENSES.txt",
     "510233b06ab5222b087d3384ac82ee3f369fde9991fb71e08175d88b72383584", {None: "licenses/yt-dlp/THIRD_PARTY_LICENSES.txt"}),
]


def digest(path):
    hasher = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            hasher.update(block)
    return hasher.hexdigest()


def fetch(name, url, expected):
    cached = cache / name
    if cached.is_file() and digest(cached) == expected:
        return cached
    with tempfile.TemporaryDirectory(dir=cache) as staging:
        download = Path(staging) / name
        subprocess.run(["curl", "--fail", "--location", "--retry", "3", "--connect-timeout", "20",
                        "--max-time", "900", "--output", str(download), url], check=True)
        if digest(download) != expected:
            raise ValueError(f"{name}: release SHA-256 mismatch")
        os.replace(download, cached)
    return cached


def add_runtime_notices(root, artifacts):
    restore = json.loads(next(artifacts.rglob("project.assets.json")).read_text(encoding="utf-8-sig"))
    framework = next(iter(restore["project"]["frameworks"].values()))
    # Base contains the shared license and notices for the Windows App SDK components.
    for package, directory, license_name in (
        ("microsoft.web.webview2", "Microsoft.Web.WebView2", "LICENSE.txt"),
        ("microsoft.windowsappsdk.base", "Microsoft.WindowsAppSDK", "license.txt"),
    ):
        sdk = next(name.lower() for name in restore["libraries"] if name.lower().startswith(package + "/"))
        folder = next(Path(f) / sdk for f in restore["packageFolders"] if (Path(f) / sdk).is_dir())
        output = root / "licenses" / directory
        output.mkdir(parents=True)
        shutil.copyfile(folder / license_name, output / "LICENSE.txt")
        shutil.copyfile(folder / "NOTICE.txt", output / "NOTICE.txt")
    shutil.copyfile(source.parent / "Interface" / "Notices.txt", root / "licenses" / "Interface.txt")
    for dep in framework["downloadDependencies"]:
        name = dep["name"].lower()
        if name not in ("microsoft.netcore.app.runtime.win-x64", "microsoft.windowsdesktop.app.runtime.win-x64"):
            continue
        release = dep["version"].strip("[]").split(",")[0]
        folder = next(Path(f) / name / release for f in restore["packageFolders"] if (Path(f) / name / release).is_dir())
        destination = root / "licenses" / name
        destination.mkdir(parents=True)
        for p in folder.iterdir():
            if p.name.upper().startswith(("LICENSE", "THIRD-PARTY-NOTICES")):
                shutil.copyfile(p, destination / p.name)


def check_windows_x64(path):
    with path.open("rb") as f:
        if f.read(2) != b"MZ":
            raise ValueError(f"{path.name}: invalid executable")
        f.seek(0x3c)
        f.seek(struct.unpack("<I", f.read(4))[0])
        if f.read(6) != b"PE\0\0\x64\x86":
            raise ValueError(f"{path.name}: expected x64 PE executable")


def build():
    cache.mkdir(parents=True, exist_ok=True)
    archive.parent.mkdir(exist_ok=True)
    # Same-volume staging keeps a previously published ZIP usable on build failure.
    with tempfile.TemporaryDirectory(dir=archive.parent) as temp:
        scratch = Path(temp)
        root = scratch / "publish"
        artifacts = scratch / "artifacts"
        subprocess.run([os.environ.get("DOTNET", "dotnet"), "publish", str(source / "VideoDownloader.csproj"),
                        f"-p:InterfacePython={sys.executable}", "-c", "Release", "-r", "win-x64", "--artifacts-path", str(artifacts), "-o", str(root)], check=True)
        for name, url, checksum, members in assets:
            payload = fetch(name, url, checksum)
            if None in members:
                target = root / members[None]
                target.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(payload, target)
            else:
                with zipfile.ZipFile(payload) as upstream:
                    for member, relative in members.items():
                        target = root / relative
                        target.parent.mkdir(parents=True, exist_ok=True)
                        with upstream.open(member) as src, target.open("wb") as dst:
                            shutil.copyfileobj(src, dst)
        add_runtime_notices(root, artifacts)
        shutil.copyfile(source / "使用说明.txt", root / "Readme 使用说明.txt")
        shutil.copyfile(source / "第三方组件.txt", root / "licenses" / "第三方组件.txt")
        (root / "licenses" / "upstream-sha256.txt").write_text(
            "".join(f"{checksum}  {url}\n" for _, url, checksum, _ in assets), encoding="utf-8")
        for exe in root.rglob("*.exe"):
            check_windows_x64(exe)
        staged_zip = scratch / "release.zip"
        with zipfile.ZipFile(staged_zip, "w", zipfile.ZIP_DEFLATED, compresslevel=5) as package:
            for path in sorted(root.rglob("*")):
                if path.is_file():
                    package.write(path, path.relative_to(root))
        with zipfile.ZipFile(staged_zip) as package:
            broken = package.testzip()
            if broken is not None:
                raise ValueError("ZIP CRC mismatch: " + broken)
        os.replace(staged_zip, archive)
    print(archive)


if __name__ == "__main__":
    build()
