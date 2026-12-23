# PiCode Video Downloader · 视频下载器

粘贴链接或分享文字，把视频保存为 MP4。遇到 X 上的动图，会自动导出小于 5 MB 的循环 GIF。

Paste a link or shared text to save videos as MP4. Animated GIFs from X are exported as looping GIFs under 5 MB.

## 下载安装 · Downloads

| 系统 | 直接下载 | 安装方法 |
| --- | --- | --- |
| macOS 13+ · Apple Silicon / Intel | [Mac 通用版 DMG · 1.8.2](https://github.com/chosetop/video-downloader/releases/latest/download/VideoDownloader-macOS-universal.dmg) | **推荐**。打开 DMG，首次安装双击黄色包裹 `Install 安装`。已装好依赖可直接把应用拖入「应用程序」。 |
| macOS 13+ · Apple Silicon / Intel | [Mac 通用版 ZIP · 1.8.2](https://github.com/chosetop/video-downloader/releases/latest/download/VideoDownloader-macOS-universal.zip) | 完整解压，双击 `Install 安装.command`。 |
| Windows 10 1809+ / 11 · x64 | [Windows 轻量版 · 1.8.3](https://github.com/chosetop/video-downloader/releases/latest/download/VideoDownloader-Windows-x64.zip) | **推荐**。解压后双击 `VideoDownloader.exe`，首次启动自动补齐依赖。 |
| Windows 10 1809+ / 11 · x64 | [Windows 离线便携版 · 1.8.3](https://github.com/chosetop/video-downloader/releases/latest/download/VideoDownloader-Windows-x64-Offline.zip) | 已含运行库和下载工具。完整解压，保留 `tools` 文件夹，双击 `VideoDownloader.exe`。 |

[发布说明](https://github.com/chosetop/video-downloader/releases/latest) · [下载 SHA-256 校验文件](https://github.com/chosetop/video-downloader/releases/latest/download/SHA256SUMS.txt)

**Mac** 两个安装包内的应用相同，任选其一。更新前请退出旧版。首次使用建议运行安装脚本，它会检查 yt-dlp、FFmpeg 和 ffprobe，按需联网安装。macOS 13 或 14 如未安装 Homebrew，请先准备好这三个工具。安装完成后推出 DMG，从「应用程序」打开「视频下载器」。

Mac 版尚未通过 Apple 公证。可以用上方的 SHA-256 文件核对下载内容。

**Windows** 轻量版约 1.7 MB。已有 WebView2、其余组件都缺少时，首次启动通常还需下载约 230 MB。已就绪的组件会复用，中断后重新打开即可。旧便携版的 `tools` 文件夹可放在 EXE 旁。双主题使用 [Microsoft Edge WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)，缺少时轻量版会尝试安装。无法安装时仍可用基础界面下载。

<details>
<summary>Installation in English</summary>

- **Mac** — Open the DMG. On first install, double-click the yellow `Install 安装` icon to set up the app and tools. If the tools are already installed, drag Video Downloader to Applications. Eject the disk image when done. For the ZIP, extract it and run `Install 安装.command`. Quit the old version before updating. On macOS 13 or 14 without Homebrew, install yt-dlp, ffmpeg and ffprobe first. The Mac build is not notarized by Apple.
- **Windows** — Extract the ZIP and open `VideoDownloader.exe`. The small download checks for installed tools and fetches missing components on first launch. To install without an internet connection, choose the offline ZIP and keep the `tools` folder beside the EXE. Both themes use WebView2.
- **Language** — Open Settings to switch between English and Chinese. The app remembers your choice.

</details>

## 使用方法

1. 粘贴链接、分享文字，或把网址拖进窗口。点「支持平台」可以搜索站点。
2. 选择保存文件夹和画质。默认使用最高可用画质，也可以选 1080p 或 720p。画质选项只影响普通视频。
3. 点击「开始下载」或按回车。下载中可以暂停、继续或取消。完成后点文件夹图标即可定位文件。

**动图** 支持 X 帖子链接和以 `/video/1` 结尾的分享链接。优先保留原尺寸和帧率，超过大小限制时先减少颜色，再按比例缩小。

**主题** 默认是「猫咪快递」，可把邮票拖给猫咪开始下载。切换到「液态玻璃」后，点击或下拉蓝色箭头即可下载。右上角「设置」可以切换主题、中英文和深浅色。Mac 按 `⌘ Shift T`、Windows 按 `Ctrl Shift T` 可在下载中切换主题。

**需要登录时** 请先在自己的浏览器中登录目标网站，并确认可以播放。Mac 会先匿名尝试下载公开的 X 帖子，需要时再读取受支持的默认浏览器登录状态。Windows 可自动重试，也可以指定浏览器或选择本站的 Netscape 格式 `cookies.txt`。请勿分享 Cookie 文件。

## 从源码构建

在项目根目录执行下列命令，产物位于 `build/`。详细的构建环境、源码结构和回归检查见[源码说明](源码说明.txt)。

| 目标 | 命令 |
| --- | --- |
| Mac 本机应用 | `bash build.sh` |
| Mac 通用 DMG | `bash package.sh --dmg`（构建时需安装 `dmgbuild==2.0.0`） |
| Mac 通用 ZIP | `bash package.sh` |
| Windows x64 轻量版 | `python3 Windows/package.py` |
| Windows x64 离线便携版 | `python3 Windows/package.py --offline` |

## 第三方组件与致谢

- [yt-dlp](https://github.com/yt-dlp/yt-dlp) 负责解析链接和下载，[FFmpeg](https://ffmpeg.org/) 与 ffprobe 负责媒体检查、音视频合并和转换。[Deno](https://github.com/denoland/deno) 为 Windows 版提供 JavaScript 运行环境。
- Windows 应用使用 [.NET](https://github.com/dotnet/runtime)、[Windows Forms](https://github.com/dotnet/winforms)、[Windows App SDK](https://github.com/microsoft/WindowsAppSDK) 和 [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/)。Mac 安装脚本按需使用 [Homebrew](https://github.com/Homebrew/brew)。
- Mac 版抖音解析插件的请求签名实现参考了 viking1304 提交的 [yt-dlp PR #17826](https://github.com/yt-dlp/yt-dlp/pull/17826)。

[Windows 组件版本、源码与许可](Windows/第三方组件.txt) · [Lucide 图标及 DM Sans、Nunito、Fredoka 字体许可](Interface/Notices.txt)。Windows 安装包内的 `licenses/` 也附有许可证、第三方声明和构建信息。
