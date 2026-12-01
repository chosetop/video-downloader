@echo off
chcp 65001 >nul
where winget >nul 2>nul || goto :missing
where yt-dlp >nul 2>nul || winget install --exact --id yt-dlp.yt-dlp --source winget
if not "%errorlevel%"=="0" goto :failed
where ffmpeg >nul 2>nul && where ffprobe >nul 2>nul || winget install --exact --id Gyan.FFmpeg --source winget
if not "%errorlevel%"=="0" goto :failed
where deno >nul 2>nul || winget install --exact --id DenoLand.Deno --source winget
if not "%errorlevel%"=="0" goto :failed
echo 依赖已就绪。关闭此窗口，重新打开 VideoDownloader.exe。
pause
exit /b 0
:missing
echo 请先通过 Microsoft Store 安装 App Installer，再运行本脚本。
goto :end
:failed
echo 依赖安装未完成，请查看上方 WinGet 提示。
:end
pause
exit /b 1
