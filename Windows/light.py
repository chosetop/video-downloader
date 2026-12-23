"""Make the one-click Windows launcher from the exact files selected by dotnet publish."""
import hashlib
from pathlib import Path
import shutil
import struct
import subprocess
import zipfile

# The two official archives together form a private .NET Desktop installation.
runtime = "8.0.34"
dotnet_zips = (
    ("core", "Runtime", "dotnet-runtime", "7c605e2a187cb315d90b6b595358260443df863040d6c95597f8d8a2f2061786"),
    ("desktop", "WindowsDesktop", "windowsdesktop-runtime", "a0775f2ea6fc20a17d873e0f274fe8e5beb72066a30037d3a9b8a3c4f4dde567"),
)
sdk_packages = (
    ("foundation", "microsoft.windowsappsdk.foundation", "2.7.2", "a9adc6a1b868aa3ff4b726a27998f2c6d40de025ca3aa5f695d7d93b04062b38"),
    ("windowing", "microsoft.windowsappsdk.interactiveexperiences", "2.7.2", "0c13e1aa123401481ae230b313d40304084002256013925aee96c89f372744b5"),
    ("winrt", "microsoft.windows.sdk.net.ref", "10.0.17763.56", "293a9c9626a599db642e7cc49276a216d3946ffafd343f411d07e64e931a5bf2"),
)
# Pin the exact Microsoft bootstrapper behind https://go.microsoft.com/fwlink/p/?LinkId=2124703.
webview = ("WebView2Setup.exe", "https://msedge.sf.dl.delivery.mp.microsoft.com/filestreamingservice/files/"
           "63f5c9e2-3ccf-47c3-88cc-36a62477a1c5/MicrosoftEdgeWebview2Setup.exe",
           "63e5bf691a7ef836950a28ab98dca63a0572bdadabe15a69588e61cf7f1812a1")


def sha(data):
    return hashlib.sha256(data).hexdigest()


def add_package(rows, key, folder, url, payload, members):
    """Pin the full download, each useful HTTP range, and every installed file.

    The launcher never derives destination paths from the network. ZIP entries
    are stored or raw DEFLATE streams, addressable without the central directory.
    """
    raw = payload.read_bytes()
    rows.append(("P", key, folder, url, len(raw), sha(raw)))
    if None in members:
        rows.append(("B", 0, len(raw), sha(raw)))
        rows.append(("F", members[None], 0, 0, len(raw), sha(raw)))
        return
    entries = []
    with zipfile.ZipFile(payload) as z:
        for item, target in members.items():
            info = z.getinfo(item)
            if info.compress_type not in (0, 8) or info.flag_bits & 1:
                raise ValueError(f"Unsupported ZIP entry: {item}")
            name, extra = struct.unpack_from("<HH", raw, info.header_offset + 26)
            offset = info.header_offset + 30 + name + extra
            entries.append((offset, offset + info.compress_size, target, info.compress_type,
                            info.file_size, sha(z.read(info))))
    # Skip ffplay, other architectures and unused SDK files when the CDN supports ranges.
    groups = []
    for entry in sorted(entries):
        if not groups or entry[0] - groups[-1][-1][1] > 512 * 1024:
            groups.append([])
        groups[-1].append(entry)
    if key not in ("ffmpeg", "foundation", "windowing", "winrt"):
        groups = [sorted(entries)]
    for group in groups:
        start, end = group[0][0], group[-1][1]
        if len(groups) == 1 and len(raw) - (end - start) < 512 * 1024:
            start, end = 0, len(raw)
        rows.append(("B", start, end - start, sha(raw[start:end])))
        for offset, _, name, method, size, checksum in group:
            rows.append(("F", name, offset, method, size, checksum))


def build_launcher(source, version, dotnet, scratch, publish, root, restore, media, fetch):
    inputs = scratch / "payload"
    inputs.mkdir()
    # Match by content, never substitute a DLL merely because the names agree.
    files = {p.relative_to(publish).as_posix(): p for p in publish.rglob("*") if p.is_file()}
    hashes = {k: sha(p.read_bytes()) for k, p in files.items()}
    external = []
    for key, package, release, expected in sdk_packages:
        name = f"{package}.{release}.nupkg"
        url = f"https://api.nuget.org/v3-flatcontainer/{package}/{release}/{name}"
        payload = next((Path(d) / package / release / name for d in restore["packageFolders"]
                        if (Path(d) / package / release / name).is_file()), None)
        if not payload:
            payload = fetch(name, url, expected)
        if sha(payload.read_bytes()) != expected:
            raise ValueError(f"Unexpected NuGet package: {name}")
        with zipfile.ZipFile(payload) as z:
            by_hash = {sha(z.read(m)): m.filename for m in z.infolist() if not m.is_dir()}
        members = {by_hash[hashes[k]]: k for k in files if hashes[k] in by_hash}
        if not members:
            raise ValueError(f"No matching SDK files in {name}")
        for target in members.values():
            del files[target]
        external.append((key, url, payload, members))

    app = inputs / "app.zip"
    with zipfile.ZipFile(app, "w") as z:
        for name, path in sorted(files.items()):
            z.writestr(zipfile.ZipInfo(name), path.read_bytes(), zipfile.ZIP_DEFLATED, compresslevel=9)
    if "VideoDownloader.exe" not in files or app.stat().st_size > 3_000_000:
        raise ValueError("Check published files and Windows SDK versions before packaging")
    rows = []
    folder = f"app-{version}-{sha(app.read_bytes())[:12]}"
    add_package(rows, "app", folder, "-", app, {k: k for k in files})
    for key, url, payload, members in external:
        add_package(rows, key, folder, url, payload, members)
    for key, path, base, checksum in dotnet_zips:
        name = f"{base}-{runtime}-win-x64.zip"
        url = f"https://builds.dotnet.microsoft.com/dotnet/{path}/{runtime}/{name}"
        payload = fetch(name, url, checksum)
        with zipfile.ZipFile(payload) as z:
            members = {x.filename: x.filename for x in z.infolist() if not x.is_dir()}
            if key == "core":
                dest = root / "licenses" / "Microsoft.NETCore.App"
                dest.mkdir(parents=True)
                for notice in ("LICENSE.txt", "ThirdPartyNotices.txt"):
                    (dest / notice).write_bytes(z.read(notice))
        add_package(rows, key, f"dotnet-{runtime}", url, payload, members)
    for url, payload, members in media:
        targets = {k: Path(v).name for k, v in members.items() if v.startswith("tools/")}
        key = Path(next(iter(targets.values()))).stem
        add_package(rows, key, "tools/" + key + "-" + sha(payload.read_bytes())[:12], url, payload, targets)
    name, url, checksum = webview
    add_package(rows, "webview", "webview", url, fetch(*webview), {None: name})

    manifest = "".join("\t".join(map(str, row)) + "\n" for row in rows)
    (inputs / "install.tsv").write_bytes(manifest.encode("utf-8"))
    subprocess.run([dotnet, "build", str(source / "Bootstrap" / "Bootstrap.csproj"), "-c", "Release",
                    "--artifacts-path", str(scratch / "launcher-obj"), "-o", str(scratch / "launcher"),
                    f"-p:PayloadDir={inputs}", f"-p:Version={version}"], check=True)
    shutil.copyfile(scratch / "launcher" / "VideoDownloader.exe", root / "VideoDownloader.exe")
    return [(row[5], row[3]) for row in rows if row[0] == "P" and row[3] != "-"]
