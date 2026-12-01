#!/bin/bash
set -euo pipefail
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin

fail() {
  printf '\n安装未完成。%s\n' "$1" >&2
  exit 1
}

source_dir=$(cd "$(dirname "$0")" && pwd)
app_name='视频下载器.app'
bundle_id='local.personal.VideoDownloader'
source_app="$source_dir/$app_name"
personal_apps="$HOME/Applications"
applications="$personal_apps"
if [[ ${1:-} != --user && -w /Applications && ( -e "/Applications/$app_name" || ! -e "$personal_apps/$app_name" ) ]]; then
  applications=/Applications
fi
destination="$applications/$app_name"
mac_version=$(/usr/bin/sw_vers -productVersion)
mac_major=${mac_version%%.*}
[[ $mac_major -ge 13 ]] || fail '此应用需要 macOS 13 或更高版本。'
[[ -d "$source_app" ]] || fail '请先解压完整安装包，并把脚本和应用放在同一个文件夹。'
/usr/bin/codesign --verify --strict "$source_app" || fail '应用文件不完整，请重新解压安装包。'
source_build=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' "$source_app/Contents/Info.plist")
[[ $source_build =~ ^[1-9][0-9]*$ ]] || fail '安装包中的应用版本无效。'
destination_build=0

is_our_app() {
  [[ ! -L "$1" && -x "$1/Contents/MacOS/VideoDownloader" ]] &&
    [[ $(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$1/Contents/Info.plist" 2>/dev/null) == "$bundle_id" ]]
}

mkdir -p "$personal_apps"
lock="$personal_apps/.video-downloader-install.lock"
mkdir "$lock" 2>/dev/null || fail '已有安装正在进行。请等待它结束后再试。'
temporary=''
app_stage=''
cleanup() {
  if [[ -n "$app_stage" ]]; then
    if [[ -d "$app_stage/previous.app" && ! -e "$destination" && ! -L "$destination" ]]; then
      /bin/mv "$app_stage/previous.app" "$destination" || true
    fi
    if [[ -d "$app_stage/previous.app" && -e "$app_stage/$app_name" ]]; then
      printf '旧应用的备份保存在 %s\n' "$app_stage/previous.app" >&2
    else
      rm -R -- "$app_stage"
    fi
  fi
  if [[ -n "$temporary" ]]; then rm -R -- "$temporary"; fi
  rmdir "$lock"
}
trap cleanup EXIT
trap 'exit 130' INT
trap 'exit 143' TERM

if [[ -e "$destination" || -L "$destination" ]]; then
  is_our_app "$destination" || fail '应用程序文件夹里已有同名项目，请先将它移到别处。'
  /usr/bin/codesign --verify --strict "$destination" || fail '已有应用文件不完整，请先将它移到别处。'
  destination_build=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' "$destination/Contents/Info.plist")
  [[ $destination_build =~ ^[1-9][0-9]*$ ]] || fail '已有应用的版本无效。'
  if [[ $destination_build -lt $source_build ]] && /usr/bin/pgrep -u "$(id -u)" -x VideoDownloader >/dev/null; then
    fail '请先退出视频下载器，再运行安装脚本。'
  fi
fi

temporary=$(mktemp -d "$personal_apps/.video-downloader-setup.XXXXXX")

find_tool() {
  local directory
  for directory in /opt/homebrew/bin /usr/local/bin; do
    if [[ -x "$directory/$1" ]]; then
      printf '%s\n' "$directory/$1"
      return 0
    fi
  done
  return 1
}

set --
find_tool yt-dlp >/dev/null || set -- "$@" yt-dlp
if ! find_tool ffmpeg >/dev/null || ! find_tool ffprobe >/dev/null; then
  set -- "$@" ffmpeg
fi

if (( $# > 0 )); then
  brew=$(find_tool brew || true)
  if [[ -z "$brew" ]]; then
    [[ $mac_major -ge 15 ]] || fail '当前 Homebrew 安装要求 macOS 15 或更高版本。已有 yt-dlp 和 FFmpeg 的 Mac 可在 macOS 13 或 14 使用此应用。'
    printf '缺少 Homebrew，接下来运行 Homebrew 官方安装程序。首次安装可能需要管理员确认。\n'
    brew_installer="$temporary/homebrew-install.sh"
    /usr/bin/curl -fsSL --retry 2 -o "$brew_installer" https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh \
      || fail '无法获取 Homebrew 安装程序，请检查网络后重试。'
    /bin/bash "$brew_installer" || fail 'Homebrew 安装未完成，请按终端提示处理后重试。'
    brew=$(find_tool brew) || fail '找不到 Homebrew，请确认安装完成。'
  fi
  printf '正在安装依赖：%s\n' "$*"
  "$brew" install "$@" || fail '依赖安装失败，请查看上方 Homebrew 的提示。'
fi

yt_dlp=$(find_tool yt-dlp) && "$yt_dlp" --version >/dev/null || fail 'yt-dlp 无法运行。'
ffmpeg=$(find_tool ffmpeg) && "$ffmpeg" -version >/dev/null || fail 'FFmpeg 无法运行。'
ffprobe=$(find_tool ffprobe) && "$ffprobe" -version >/dev/null || fail 'ffprobe 无法运行。'

wechat="$personal_apps/wx_channels_download"
[[ ! -L "$wechat" ]] || fail '微信下载组件目录是链接，请先移开它。'
mkdir -p -m 700 "$wechat"
wx_binary="$wechat/wx_video_download"
if [[ ! -x "$wx_binary" ]]; then
  [[ ! -e "$wx_binary" && ! -L "$wx_binary" ]] || fail '已有微信下载组件不可执行，请先将它移到别处。'
  machine=$(/usr/bin/uname -m)
  if [[ $(/usr/sbin/sysctl -n hw.optional.arm64 2>/dev/null || true) == 1 ]]; then machine=arm64; fi
  case "$machine" in
    arm64) digest=bc5b73744fcf9d9b055d61582850a5cd300c0be42788ec6ad80a2f5ecef2c1b3 ;;
    x86_64) digest=50a69a4a066d97baaddfa9a32c16808837d061263a6373c4da7d81ff75128bea ;;
    *) fail '不支持此 Mac 的处理器。' ;;
  esac
  printf '正在从 GitHub 下载微信视频号组件…\n'
  release=v261106
  asset="wx_video_download_${release}_darwin_${machine}.zip"
  /usr/bin/curl -fLsS --retry 2 --connect-timeout 15 --max-time 300 -o "$temporary/$asset" \
    "https://github.com/ltaoo/wx_channels_download/releases/download/$release/$asset" \
    || fail '微信组件下载失败，请检查能否访问 GitHub 后重试。'
  printf '%s  %s\n' "$digest" "$temporary/$asset" | /usr/bin/shasum -a 256 -c - \
    || fail '微信组件校验失败，请重试。'
  /usr/bin/unzip -p "$temporary/$asset" wx_video_download > "$temporary/wx_video_download"
  /usr/bin/unzip -p "$temporary/$asset" LICENSE > "$temporary/wx-LICENSE"
  chmod 755 "$temporary/wx_video_download"
  # The official Intel binary is unsigned. Both builds are checked against the pinned release digest.
  if [[ "$machine" == arm64 ]]; then
    /usr/bin/codesign --verify --strict "$temporary/wx_video_download" || fail '微信组件签名校验失败。'
  fi
  /bin/mv -n "$temporary/wx-LICENSE" "$wechat/LICENSE"
  /bin/mv -n "$temporary/wx_video_download" "$wx_binary"
fi

cert_dir="$wechat/certs"
if [[ ! -e "$cert_dir" && ! -L "$cert_dir" ]]; then
  printf '正在生成此 Mac 专用的微信下载证书…\n'
  mkdir -m 700 "$temporary/certs"
  cat > "$temporary/cert.conf" <<'CONFIG'
[req]
distinguished_name=dn
x509_extensions=ca
[dn]
[ca]
basicConstraints=critical,CA:TRUE,pathlen:0
keyUsage=critical,digitalSignature,keyCertSign,cRLSign
CONFIG
  cert_id=$(/usr/bin/openssl rand -hex 8)
  (umask 077; /usr/bin/openssl req -x509 -newkey rsa:2048 -nodes -sha256 -days 365 \
    -config "$temporary/cert.conf" -subj "/CN=VideoDownloader WeChat $cert_id" \
    -keyout "$temporary/certs/local-ca.key" -out "$temporary/certs/local-ca.pem") \
    2>"$temporary/cert.log" || fail '生成本机证书失败。'
  /bin/mv -n "$temporary/certs" "$wechat/"
fi
[[ ! -L "$cert_dir" ]] || fail '微信证书目录是链接，请先移开它。'
cert_public=$(/usr/bin/openssl x509 -in "$cert_dir/local-ca.pem" -noout -pubkey 2>/dev/null) \
  || fail '微信证书文件缺失或无法读取。已有证书文件已保留。'
key_public=$(/usr/bin/openssl pkey -in "$cert_dir/local-ca.key" -pubout 2>/dev/null) \
  || fail '微信证书私钥缺失或无法读取。已有证书文件已保留。'
[[ "$cert_public" == "$key_public" ]] || fail '已有微信证书和私钥不匹配，请检查后再试。'

if [[ $destination_build -lt $source_build ]]; then
  app_stage=$(mktemp -d "$applications/.video-downloader-install.XXXXXX")
  /usr/bin/ditto "$source_app" "$app_stage/$app_name"
  /usr/bin/codesign --verify --strict "$app_stage/$app_name" || fail '无法校验待安装的应用。'
  if [[ $destination_build -gt 0 ]]; then
    /bin/mv "$destination" "$app_stage/previous.app"
  fi
  /bin/mv -n "$app_stage/$app_name" "$applications/"
  [[ ! -e "$app_stage/$app_name" ]] && is_our_app "$destination" || fail '无法写入应用程序文件夹。'
fi

printf '\n安装完成。可在 Finder 中打开：\n%s\n' "$destination"
printf '首次使用微信视频号时，请在应用内点「启动服务」，并在 macOS 提示中确认本机证书授权。\n'
