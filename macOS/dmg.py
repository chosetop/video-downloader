"""Package a universal build without modifying the signed app."""
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

try:
    import dmgbuild
except ModuleNotFoundError:
    raise SystemExit("Install the Mac packaging tool with python3 -m pip install dmgbuild==2.0.0")

app, target = map(Path, sys.argv[1:])
verify_app = ["codesign", "--verify", "--deep", "--strict", "--all-architectures"]
subprocess.run([*verify_app, app], check=True)
subprocess.run(["lipo", app / "Contents/MacOS/VideoDownloader", "-verify_arch", "arm64", "x86_64"], check=True)

with tempfile.TemporaryDirectory(dir=target.parent) as folder:
    stage = Path(folder)
    script = stage / "Install 安装.command"
    shutil.copyfile("install.command", script)
    script.chmod(0o755)
    subprocess.run(["swift", "macOS/Installer.swift", stage, script], check=True)

    image = stage / target.name
    dmgbuild.build_dmg(str(image), "PiCode Video Downloader", settings={
        "format": "ULMO",
        "filesystem": "HFS+",
        "size": "32m",
        "files": [str(app), str(script)],
        "symlinks": {"Applications": "/Applications"},
        "icon": "Resources/PiCode.icns",
        "background": str(stage / "Installer.png"),
        "window_rect": ((160, 120), (660, 480)),
        "icon_locations": {app.name: (146, 206), "Applications": (514, 206), script.name: (146, 356)},
        # Changing the signed app's Finder flags would break strict signature checks.
        "hide_extensions": [script.name],
        "icon_size": 80,
        "text_size": 13,
    })
    subprocess.run(["hdiutil", "verify", "-quiet", image], check=True)
    mount = stage / "check"
    mount.mkdir()
    subprocess.run(["hdiutil", "attach", "-quiet", "-nobrowse", "-readonly", "-mountpoint", mount, image], check=True)
    try:
        subprocess.run([*verify_app, mount / app.name], check=True)
        subprocess.run(["test", "-x", mount / script.name], check=True)
        if (mount / "Applications").readlink() != Path("/Applications"):
            raise RuntimeError("Invalid Applications shortcut in the DMG")
    finally:
        subprocess.run(["hdiutil", "detach", "-quiet", mount], check=True)
    image.replace(target)
