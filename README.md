# 视频下载器

粘贴视频链接或整段分享文字，选择保存位置，即可将视频下载为 MP4。提供原生 macOS 和 Windows 界面，也可从桌面微信下载视频号作品。

## 下载安装

| 系统 | 下载 | 安装方式 |
| --- | --- | --- |
| Windows 10 / 11，x64 | [下载 Windows 便携版 · 1.5.0](https://github.com/chosetop/video-downloader/releases/download/v1.5.0/VideoDownloader-Windows-x64.zip) | 完整解压，双击 `VideoDownloader.exe`。主程序和 `tools` 文件夹需放在一起。 |
| macOS 13 及以上，Apple Silicon 或 Intel | [下载 Mac 通用安装包 · 1.5.0](https://github.com/chosetop/video-downloader/releases/download/v1.5.0/VideoDownloader-macOS-universal.zip) | 解压后双击「双击安装.command」，待终端显示「安装完成」，从提示的位置打开「视频下载器」。 |

Windows 包已包含 .NET 运行时、yt-dlp、FFmpeg、ffprobe、Deno 和微信视频号组件。Mac 初次安装需要联网。脚本会检查 yt-dlp 和 FFmpeg，并下载微信组件。macOS 13 或 14 用户如尚未安装 Homebrew，需先自行准备 yt-dlp、ffmpeg 和 ffprobe，安装脚本会从 `/opt/homebrew/bin` 或 `/usr/local/bin` 查找它们。

其他版本和安装包的 SHA-256 校验文件见 [GitHub Releases](https://github.com/chosetop/video-downloader/releases)。

## 下载视频

1. 在「链接下载」粘贴网址或分享文字。
2. 选择画质。默认按分辨率优先选最高可用画质，也可以选 1080p 或 720p。缺少所选档位时会提示。
3. 点击「开始下载」。点击「更改…」可以选择并记住保存位置。「支持平台」可按名称搜索。

窗口右上角的日月按钮可切换浅色和深色。初次启动跟随系统，手动选择后会记住。

**需要登录的视频**　请先用自己的账号在浏览器中确认视频可以播放。Windows 默认先匿名下载，网站提示需要登录时，会使用系统默认浏览器的登录状态重试一次。如果读取失败，可从「登录」菜单选择其他已登录的浏览器或本站的 Netscape 格式 `cookies.txt`。Mac 会使用受支持的系统默认浏览器，系统可能提示确认钥匙串访问。

**微信视频号**　打开「微信视频号」，启动服务或组件，再从桌面微信打开目标视频。组件会用到本机代理，首次使用可能提示授权证书或管理员权限。下载结束后，在 Mac 应用内停止服务，Windows 用户在组件窗口按 `Ctrl+C` 退出。

## 开源项目与第三方组件

感谢以下项目的作者和维护者。表中的固定版本对应本次 Windows 便携版，Mac 上的 yt-dlp 和 FFmpeg 使用本机安装的版本。

| 项目 | 在下载器中的用途 | 许可与发行说明 |
| --- | --- | --- |
| [yt-dlp](https://github.com/yt-dlp/yt-dlp) | 解析作品链接、列出支持的平台、下载音视频并使用浏览器登录状态 | 项目源码采用 Unlicense。Windows 随附 2026.11.23 官方可执行文件，组合发行物采用 GPLv3+。 |
| [FFmpeg](https://ffmpeg.org/)（含 ffprobe） | ffprobe 检查音视频编码，FFmpeg 合并音轨并按需转换为 MP4 | Windows 随附 9.1 的 Gyan essentials 构建，该构建采用 GPLv3。 |
| [wx_channels_download](https://github.com/ltaoo/wx_channels_download)（ltaoo） | 提供桌面微信视频号下载服务 | 两端使用 v261106。采用 MIT 附 Commons Clause。收费产品或服务若全部或实质上依赖该组件提供价值，须向原作者取得单独许可。 |
| [Deno](https://github.com/denoland/deno) | 为 Windows 版 yt-dlp 提供 JavaScript 运行环境 | 随附 2.9.8，MIT。 |
| [.NET Runtime](https://github.com/dotnet/runtime) 和 [Windows Forms](https://github.com/dotnet/winforms) | 运行 Windows 桌面应用并显示原生界面 | Windows 便携版随附 .NET 8 桌面运行时，主项目采用 MIT，第三方依赖另有声明。 |
| [Homebrew](https://github.com/Homebrew/brew) | Mac 安装脚本按需调用它安装 yt-dlp 和 FFmpeg | 包管理器采用 BSD-2-Clause。 |

Mac 版抖音解析插件的请求签名实现参考了 viking1304 提交的 [yt-dlp PR #17826](https://github.com/yt-dlp/yt-dlp/pull/17826)。

Windows 便携包的 `licenses/` 目录附有许可证、第三方声明和构建信息。各组件对应版本的源码及发行链接见[第三方组件说明](Windows/第三方组件.txt)。

## 从源码构建

- **macOS** 需要 Xcode Command Line Tools。在项目根目录运行 `bash build.sh` 生成本机应用，或运行 `bash package.sh` 打包 Intel 和 Apple Silicon 通用版。
- **Windows x64** 需要 .NET 8 SDK、Python 3 和 curl。在项目根目录运行 `python3 Windows/package.py`（Windows 也可运行 `py Windows/package.py`）。脚本会下载并校验固定版本的组件，再生成便携包。

构建产物在 `build/`。回归检查方法见[源码说明](源码说明.txt)。
