# 视频下载器

粘贴视频链接或整段分享文字，选择保存位置，即可将视频下载为 MP4。提供原生 macOS 和 Windows 界面，也可从桌面微信下载视频号作品。

## 下载安装

| 系统 | 下载 | 安装方式 |
| --- | --- | --- |
| Windows 10 / 11，x64 | [下载 Windows 便携版 · 1.4.3](https://github.com/chosetop/video-downloader/releases/download/v1.4.3/VideoDownloader-Windows-x64.zip) | 完整解压，双击 `VideoDownloader.exe`。主程序和 `tools` 文件夹需放在一起。 |
| macOS 13 及以上，Apple Silicon 或 Intel | [下载 Mac 通用安装包 · 1.4.0](https://github.com/chosetop/video-downloader/releases/download/v1.4.3/VideoDownloader-macOS-universal.zip) | 解压后双击「双击安装.command」，待终端显示「安装完成」，从提示的位置打开「视频下载器」。 |

Windows 包已包含 .NET 运行时、yt-dlp、FFmpeg、ffprobe、Deno 和微信视频号组件。Mac 初次安装需要联网。脚本会检查 yt-dlp 和 FFmpeg，并下载微信组件。macOS 13 或 14 用户如尚未安装 Homebrew，需先自行准备 yt-dlp、ffmpeg 和 ffprobe，安装脚本会从 `/opt/homebrew/bin` 或 `/usr/local/bin` 查找它们。

其他版本和安装包的 SHA-256 校验文件见 [GitHub Releases](https://github.com/chosetop/video-downloader/releases)。

## 下载视频

1. 在「链接下载」粘贴网址或分享文字。
2. 点击「更改…」选择保存位置。应用会记住选择，两个下载入口共用该设置。
3. 点击「下载视频」。想确认某个平台是否有专用解析器，可打开「查看支持平台」，按名称搜索。

**需要登录的视频**　请先用自己的账号在浏览器中确认视频可以播放。Windows 默认先匿名下载，网站提示需要登录时，会使用系统默认浏览器的登录状态重试一次。如果读取失败，可手动选择其他已登录的浏览器或本站的 Netscape 格式 `cookies.txt`。Mac 会使用受支持的系统默认浏览器，系统可能提示确认钥匙串访问。

**微信视频号**　打开「微信视频号」，启动服务或组件，再从桌面微信打开目标视频。组件会用到本机代理，首次使用可能提示授权证书或管理员权限。下载结束后，在 Mac 应用内停止服务，Windows 用户在组件窗口按 `Ctrl+C` 退出。

## 从源码构建

- **macOS** 需要 Xcode Command Line Tools。在项目根目录运行 `bash build.sh` 生成本机应用，或运行 `bash package.sh` 打包 Intel 和 Apple Silicon 通用版。
- **Windows x64** 需要 .NET 8 SDK、Python 3 和 curl。在项目根目录运行 `python3 Windows/package.py`（Windows 也可运行 `py Windows/package.py`）。脚本会下载并校验固定版本的组件，再生成便携包。

构建产物在 `build/`。回归检查方法见[源码说明](源码说明.txt)，随包组件的来源、版本和许可见[第三方组件说明](Windows/第三方组件.txt)。
