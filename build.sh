#!/bin/bash
set -euo pipefail

cd "$(dirname "$0")"
app="$PWD/build/视频下载器.app"
mkdir -p "$app/Contents/MacOS"

# Use the SDK paired with the selected Command Line Tools, even if a newer SDK is also present.
developer_dir=$(xcode-select -p)
if [[ -z ${SDKROOT:-} && -d "$developer_dir/SDKs/MacOSX.sdk" ]]; then
  export SDKROOT="$developer_dir/SDKs/MacOSX.sdk"
fi

build_binary() {
  swiftc -parse-as-library -Osize -whole-module-optimization -Xlinker -dead_strip -target "$1-apple-macosx13.0" VideoDownloader.swift Language.swift BrowserCookies.swift WeChatService.swift DownloadInterface.swift TransferControl.swift ThemedWindow.swift -o "$2"
}

binary="$app/Contents/MacOS/VideoDownloader"
mkdir -p "$app/Contents/Resources/egolite-plugins/egolite/yt_dlp_plugins/extractor"
/usr/bin/install -m 644 egolite-plugins/egolite/yt_dlp_plugins/extractor/egolite.py \
  "$app/Contents/Resources/egolite-plugins/egolite/yt_dlp_plugins/extractor/egolite.py"
mkdir -p "$app/Contents/Resources/download-plugins/douyin/yt_dlp_plugins/extractor"
/usr/bin/install -m 644 download-plugins/douyin/yt_dlp_plugins/extractor/douyin.py \
  "$app/Contents/Resources/download-plugins/douyin/yt_dlp_plugins/extractor/douyin.py"
/usr/bin/install -m 644 Resources/PiCode.icns Resources/English.json "$app/Contents/Resources/"
python3 Interface/build.py "$app/Contents/Resources/Interface/PiCode.html" --macos --local-assets
/usr/bin/install -m 644 Resources/platforms.tsv "$app/Contents/Resources/platforms.tsv"
rm -f "$app/Contents/Resources/"{PiCode-dark.png,PiCode-light.png,PiCode.html} "$app/Contents/Resources/credits.json" "$app/Contents/Resources/PingCodeAI.png" "$app/Contents/Resources/PingCodeAI-Light.png"
mkdir -p "$app/Contents/Resources/"{en,zh-Hans}.lproj
cat > "$app/Contents/Resources/en.lproj/InfoPlist.strings" <<'EN'
"CFBundleName" = "Video Downloader";
"CFBundleDisplayName" = "Video Downloader";
"NSDownloadsFolderUsageDescription" = "Save videos and GIFs to your Downloads folder.";
EN
cat > "$app/Contents/Resources/zh-Hans.lproj/InfoPlist.strings" <<'ZH'
"CFBundleName" = "视频下载器";
"CFBundleDisplayName" = "视频下载器";
"NSDownloadsFolderUsageDescription" = "将视频和动图保存到「下载」文件夹。";
ZH
if [[ ${1:-} == --universal ]]; then
  slices=$(mktemp -d "${TMPDIR:-/tmp}/video-downloader-build.XXXXXX")
  trap 'rm -R -- "$slices"' EXIT
  build_binary arm64 "$slices/arm64"
  build_binary x86_64 "$slices/x86_64"
  lipo -create "$slices/arm64" "$slices/x86_64" -output "$binary"
else
  build_binary "$(uname -m)" "$binary"
fi

cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleIdentifier</key><string>local.personal.VideoDownloader</string>
    <key>CFBundleExecutable</key><string>VideoDownloader</string>
    <key>CFBundleName</key><string>视频下载器</string>
    <key>CFBundleDisplayName</key><string>视频下载器</string>
    <key>CFBundleIconFile</key><string>PiCode.icns</string>
    <key>CFBundleDevelopmentRegion</key><string>en</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>1.8.2</string>
    <key>CFBundleVersion</key><string>18</string>
    <key>LSMinimumSystemVersion</key><string>13.0</string>
    <key>NSDownloadsFolderUsageDescription</key><string>将视频保存到「下载」文件夹。</string>
    <key>NSHighResolutionCapable</key><true/>
</dict>
</plist>
PLIST

strip -x "$binary"
codesign --force --sign - "$app"
printf '%s\n' "$app"
