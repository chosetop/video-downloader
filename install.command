#!/bin/bash
set -euo pipefail
export PATH=/opt/homebrew/bin:/usr/local/bin:/usr/bin:/bin:/usr/sbin:/sbin

language=$(/usr/bin/defaults read -g AppleLanguages 2>/dev/null | /usr/bin/sed -n '2p' || true)
message() {
  if [[ ${language:-${LANG:-en}} == *zh* ]]; then printf '%s' "$1"; else printf '%s' "$2"; fi
}

fail() {
  printf '\n%s %s\n' "$(message '安装未完成。' 'Installation failed.')" "$1" >&2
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
[[ $mac_major -ge 13 ]] || fail "$(message '此应用需要 macOS 13 或更高版本。' 'Requires macOS 13 or later.')"
[[ -d "$source_app" ]] || fail "$(message '请先解压完整安装包，并把脚本和应用放在同一个文件夹。' 'Extract the entire ZIP. Keep the installer and app together.')"
/usr/bin/codesign --verify --strict "$source_app" || fail "$(message '应用文件不完整，请重新解压安装包。' 'The app is incomplete. Extract the ZIP again.')"
source_build=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' "$source_app/Contents/Info.plist")
[[ $source_build =~ ^[1-9][0-9]*$ ]] || fail "$(message '安装包中的应用版本无效。' 'Invalid app version in the installer.')"
destination_build=0

is_our_app() {
  [[ ! -L "$1" && -x "$1/Contents/MacOS/VideoDownloader" ]] &&
    [[ $(/usr/libexec/PlistBuddy -c 'Print :CFBundleIdentifier' "$1/Contents/Info.plist" 2>/dev/null) == "$bundle_id" ]]
}

mkdir -p "$personal_apps"
lock="$personal_apps/.video-downloader-install.lock"
mkdir "$lock" 2>/dev/null || fail "$(message '已有安装正在进行。请等待它结束后再试。' 'Another installation is running. Try again when it finishes.')"
temporary=''
app_stage=''
cleanup() {
  if [[ -n "$app_stage" ]]; then
    if [[ -d "$app_stage/previous.app" && ! -e "$destination" && ! -L "$destination" ]]; then
      /bin/mv "$app_stage/previous.app" "$destination" || true
    fi
    if [[ -d "$app_stage/previous.app" && -e "$app_stage/$app_name" ]]; then
      printf '%s %s\n' "$(message '旧应用的备份保存在' 'Previous app backed up at')" "$app_stage/previous.app" >&2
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
  is_our_app "$destination" || fail "$(message '应用程序文件夹里已有同名项目，请先将它移到别处。' 'An unrelated item has the same name in Applications. Move it first.')"
  /usr/bin/codesign --verify --strict "$destination" || fail "$(message '已有应用文件不完整，请先将它移到别处。' 'The existing app is damaged. Move it first.')"
  destination_build=$(/usr/libexec/PlistBuddy -c 'Print :CFBundleVersion' "$destination/Contents/Info.plist")
  [[ $destination_build =~ ^[1-9][0-9]*$ ]] || fail "$(message '已有应用的版本无效。' 'The installed app has an invalid version.')"
  if [[ $destination_build -lt $source_build ]] && /usr/bin/pgrep -u "$(id -u)" -x VideoDownloader >/dev/null; then
    fail "$(message '请先退出视频下载器，再运行安装脚本。' 'Quit Video Downloader before installing the update.')"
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
    [[ $mac_major -ge 15 ]] || fail "$(message '当前 Homebrew 安装要求 macOS 15 或更高版本。已有 yt-dlp 和 FFmpeg 的 Mac 可在 macOS 13 或 14 使用此应用。' 'On macOS 13 or 14, install yt-dlp and FFmpeg before running this installer.')"
    printf '%s\n' "$(message '即将安装 Homebrew，可能需要管理员确认。' 'Installing Homebrew. You may be asked for administrator permission.')"
    brew_installer="$temporary/homebrew-install.sh"
    /usr/bin/curl -fsSL --retry 2 -o "$brew_installer" https://raw.githubusercontent.com/Homebrew/install/HEAD/install.sh \
      || fail "$(message '无法获取 Homebrew 安装程序，请检查网络后重试。' 'Could not download Homebrew. Check your connection and try again.')"
    /bin/bash "$brew_installer" || fail "$(message 'Homebrew 安装未完成，请按终端提示处理后重试。' 'Homebrew installation did not finish. Check the Terminal output.')"
    brew=$(find_tool brew) || fail "$(message '找不到 Homebrew，请确认安装完成。' 'Homebrew is missing. Check the installation.')"
  fi
  printf '%s %s\n' "$(message '正在安装依赖' 'Installing dependencies')" "$*"
  "$brew" install "$@" || fail "$(message '依赖安装失败，请查看上方 Homebrew 的提示。' 'Could not install dependencies. Check the Homebrew output above.')"
fi

yt_dlp=$(find_tool yt-dlp) && "$yt_dlp" --version >/dev/null || fail "$(message 'yt-dlp 无法运行。' 'yt-dlp could not start.')"
ffmpeg=$(find_tool ffmpeg) && "$ffmpeg" -version >/dev/null || fail "$(message 'FFmpeg 无法运行。' 'ffmpeg could not start.')"
ffprobe=$(find_tool ffprobe) && "$ffprobe" -version >/dev/null || fail "$(message 'ffprobe 无法运行。' 'ffprobe could not start.')"

if [[ $destination_build -lt $source_build ]]; then
  app_stage=$(mktemp -d "$applications/.video-downloader-install.XXXXXX")
  /usr/bin/ditto "$source_app" "$app_stage/$app_name"
  /usr/bin/codesign --verify --strict "$app_stage/$app_name" || fail "$(message '无法校验待安装的应用。' 'Could not verify the new app.')"
  if [[ $destination_build -gt 0 ]]; then
    /bin/mv "$destination" "$app_stage/previous.app"
  fi
  /bin/mv -n "$app_stage/$app_name" "$applications/"
  [[ ! -e "$app_stage/$app_name" ]] && is_our_app "$destination" || fail "$(message '无法写入应用程序文件夹。' 'Could not write to Applications.')"
fi

printf '\n%s\n%s\n' "$(message '安装完成。可在 Finder 中打开以下应用。' 'Installation complete. Open the app in Finder.')" "$destination"
