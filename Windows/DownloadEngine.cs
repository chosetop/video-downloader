using static PingCodeDownloader.Language;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PingCodeDownloader;

internal sealed class LoginRequiredException(string message) : IOException(message);

internal enum DownloadQuality { Highest, P1080 = 1080, P720 = 720 }

internal static class DownloadEngine
{
    // The lightweight launcher passes the validated paths only to its child.
    // Offline builds keep looking beside the original single-file executable.
    internal static readonly string ToolsDirectory = Path.Combine(
        Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory, "tools");

    public static string Tool(string name)
    {
        var file = OperatingSystem.IsWindows() ? name + ".exe" : name;
        var selected = Environment.GetEnvironmentVariable("PICODE_" + name.Replace('-', '_').ToUpperInvariant());
        if (OperatingSystem.IsWindows() && selected != null && Path.IsPathFullyQualified(selected)
            && Path.GetFileName(selected).Equals(file, StringComparison.OrdinalIgnoreCase) && File.Exists(selected))
            return selected;
        var folders = new[] { ToolsDirectory,
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                         "Microsoft", "WinGet", "Links") };
        foreach (var folder in folders.Concat((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)))
        {
            if (!Path.IsPathFullyQualified(folder.Trim('"'))) continue;
            var candidate = Path.Combine(folder.Trim('"'), file);
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException(T("找不到 {0}。请将便携包完整解压后，从解压目录打开应用。", name));
    }

    internal static Uri ParseLink(string text)
    {
        text = text.Replace(@"\://", "://");
        var candidate = Regex.Match(text, """https?://[^\s<>"“”‘’，。；！、（）【】《》「」]+""", RegexOptions.IgnoreCase).Value.TrimEnd('.', ',', ';', '!');
        foreach (var (open, close) in new[] { ('(', ')'), ('[', ']'), ('{', '}') })
        {
            if (!candidate.EndsWith(close)) continue;
            int extra = 0, n = candidate.Length;
            foreach (var ch in candidate) extra += ch == close ? 1 : ch == open ? -1 : 0;
            while (extra-- > 0 && candidate[n - 1] == close) n--;
            candidate = candidate[..n];
        }
        if (!Uri.TryCreate(candidate, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "https" && uri.Scheme != "http") || uri.Host.Length == 0 || uri.UserInfo.Length != 0)
            throw new ArgumentException(T("未找到有效的视频链接，请粘贴网址或包含网址的分享文字。"));
        return uri;
    }

    // yt-dlp rejects /video/1 for animated GIFs. Only normalize the first item on X posts.
    internal static Uri DownloadUrl(Uri link)
    {
        if (!Regex.IsMatch(link.Host, @"(^|\.)(x|twitter)\.com$", RegexOptions.IgnoreCase)
            || !Regex.IsMatch(link.AbsolutePath, @"/status/[0-9]+/video/1/?$")) return link;
        return new UriBuilder(link) { Path = Regex.Replace(link.AbsolutePath, @"/video/1/?$", "") }.Uri;
    }

    internal static async Task<string> MakeGif(string input, string ffmpeg, int longEdge, CancellationToken token, TransferControl? transfer = null)
    {
        const long limit = 5_000_000;
        var stage = Path.GetDirectoryName(input)!;
        var palette = Path.Combine(stage, "palette.png");
        var output = Path.Combine(stage, "animation.gif");
        var args = new[] { "-v", "error", "-nostdin", "-xerror", "-y", "-threads", "1", "-filter_threads", "1",
                    "-filter_complex_threads", "1", "-i", input };
        var edge = longEdge;
        for (var attempt = 0; attempt < 9; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var colors = attempt == 0 ? 256 : 128;
            var filter = edge == longEdge ? "null"
                : $"scale={edge}:{edge}:force_original_aspect_ratio=decrease:flags=lanczos";
            // Build the palette separately to avoid buffering every frame in memory.
            await Run(ffmpeg, args.Concat(new[] { "-vf", $"{filter},palettegen=max_colors={colors}",
                "-frames:v", "1", palette }), token, transfer);
            await Run(ffmpeg, args.Concat(new[] { "-i", palette, "-filter_complex",
                $"[0:v:0]{filter}[v];[v][1:v]paletteuse=dither=none:diff_mode=rectangle",
                "-loop", "0", output }), token, transfer);
            var bytes = new FileInfo(output).Length;
            if (bytes <= 0) throw new IOException(T("GIF 转换失败，未生成有效文件。"));
            if (bytes < limit) return output;
            // Keep all frames. Try fewer colors before reducing the image area.
            if (attempt > 0)
            {
                if (edge <= 32) break;
                var ratio = Math.Clamp(Math.Sqrt((double)limit / bytes) * 0.96, 0.5, 0.9);
                edge = Math.Max(32, (int)(edge * ratio));
            }
        }
        throw new IOException(T("无法将这条动图压缩到 5 MB 以内。"));
    }

    private static Task<string> Run(string exe, IEnumerable<string> args, CancellationToken token,
        TransferControl? transfer = null, string? manifest = null)
    {
        return transfer == null ? RunOnce(exe, args, token) :
            transfer.Run(ct => RunOnce(exe, args, ct, transfer, manifest), token);
    }

    private static async Task<string> RunOnce(string exe, IEnumerable<string> args, CancellationToken token,
        TransferControl? transfer = null, string? manifest = null)
    {
        token.ThrowIfCancellationRequested();
        // A paused yt-dlp run may have written a record just before it was stopped.
        if (manifest != null && File.Exists(manifest)) File.Delete(manifest);
        var start = new ProcessStartInfo(exe) {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, CreateNoWindow = true
        };
        var deno = Environment.GetEnvironmentVariable("PICODE_DENO");
        var scripts = OperatingSystem.IsWindows() && deno != null && Path.IsPathFullyQualified(deno)
            ? Path.GetDirectoryName(deno) : ToolsDirectory;
        start.Environment["PATH"] = scripts + Path.PathSeparator + start.Environment["PATH"];
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var child = Process.Start(start) ?? throw new IOException(T("无法启动 ") + Path.GetFileName(exe));
        async Task<string> Output()
        {
            if (transfer == null || manifest == null) return await child.StandardOutput.ReadToEndAsync().ConfigureAwait(false);
            while (await child.StandardOutput.ReadLineAsync().ConfigureAwait(false) is string line) transfer.ReadLine(line);
            return "";
        }
        var output = Output();
        var errors = child.StandardError.ReadToEndAsync();
        using var registration = token.Register(() => {
            try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* Already exited. */ }
            catch (System.ComponentModel.Win32Exception) when (child.HasExited) { }
        });
        await child.WaitForExitAsync().ConfigureAwait(false);
        var stdout = await output.ConfigureAwait(false);
        var stderr = await errors.ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (child.ExitCode != 0) {
            var lines = stderr.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var error = lines.LastOrDefault(line => line.StartsWith("ERROR:", StringComparison.OrdinalIgnoreCase));
            throw new IOException(error ?? lines.LastOrDefault() ?? T("{0} 退出，代码 {1}。", Path.GetFileName(exe), child.ExitCode));
        }
        return stdout;
    }

    private sealed record Catalog(string Path, DateTime Modified, string[] Names);
    private static volatile Catalog? catalog;

    public static async Task<string[]> Platforms(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var exe = new FileInfo(Tool("yt-dlp"));
        var modified = exe.LastWriteTimeUtc;
        if (catalog is { } hit && hit.Path == exe.FullName && hit.Modified == modified) return hit.Names;
        var output = await Run(exe.FullName, new[] { "--ignore-config", "--no-plugin-dirs",
            "--encoding", "utf-8", "--no-color", "--list-extractors" }, token);
        var names = output.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(n => n != "generic" && !n.Contains("(CURRENTLY BROKEN)")).Distinct().ToArray();
        if (names.Length > 0) catalog = new(exe.FullName, modified, names);
        return names;
    }

    public static async Task<string> DownloadAutomatic(string text, string folder, CancellationToken token,
        Func<string?> defaultBrowser, Action<string> onRetry, DownloadQuality quality = DownloadQuality.Highest, TransferControl? transfer = null)
    {
        try {
            return await Download(text, folder, token, quality: quality, transfer: transfer);
        } catch (LoginRequiredException) {
            token.ThrowIfCancellationRequested();
            var browser = defaultBrowser();
            if (browser == null)
                throw new LoginRequiredException(T("网站要求登录，无法识别或使用系统默认浏览器。请选择已登录的浏览器或本站 cookies.txt 后重试。"));
            onRetry(browser);
            return await Download(text, folder, token, browser, quality: quality, transfer: transfer);
        }
    }

    private static bool RequiresLogin(string detail)
    {
        // URLs in errors may themselves contain words like "login" or "cookies".
        var message = Regex.Replace(detail, @"https?://\S+", "", RegexOptions.IgnoreCase);
        return new[] { "sign in", "log in", "login required", "login is required", "requires login",
            "login to", "logged in", "authentication required", "requires authentication", "for the authentication",
            "http error 401", "fresh cookies", "--cookies", "需要登录", "请先登录" }.Any(
                hint => message.Contains(hint, StringComparison.OrdinalIgnoreCase));
    }

    private static string Format(DownloadQuality quality)
    {
        if (quality == DownloadQuality.Highest) return "bv*+ba/bv*/b";
        var resolution = (int)quality;
        // Match the short edge. If a site omits dimensions, confirm the size with ffprobe.
        var video = $"(bv*[height={resolution}][width>=?{resolution}]/bv*[width={resolution}][height>=?{resolution}]/"
            + $"bv*[height<=?0][width>=?{resolution}]/bv*[width<=?0][height>=?{resolution}])";
        return $"{video}+ba/{video}";
    }

    private static IOException UnavailableQuality(DownloadQuality quality) =>
        new(T("此视频没有可用的 {0} 画质，请选「最高可用」或其他画质。", $"{(int)quality}p"));

    public static async Task<string> Download(string text, string folder, CancellationToken token,
        string? browser = null, string? cookieFile = null, DownloadQuality quality = DownloadQuality.Highest, TransferControl? transfer = null)
    {
        var link = DownloadUrl(ParseLink(text));
        if (!Directory.Exists(folder)) throw new DirectoryNotFoundException(T("保存位置不可用，请重新选择文件夹。"));
        var ytdlp = Tool("yt-dlp");
        var ffmpeg = Tool("ffmpeg");
        var ffprobe = Tool("ffprobe");
        var stage = Directory.CreateDirectory(Path.Combine(folder, ".video-download-" + Guid.NewGuid().ToString("N"))).FullName;
        string? cookieCopy = null;
        try
        {
            var manifest = Path.Combine(stage, "result.jsonl");
            var argsDownload = new List<string> { "--ignore-config", "--no-plugin-dirs", "--no-playlist", "--playlist-items", "1", "--no-progress",
                "--quiet", "--no-color", "--no-simulate", "--encoding", "utf-8", "--socket-timeout", "20", "--ffmpeg-location", ffmpeg,
                "--format", Format(quality) + """/b*[url^="https://video.twimg.com/tweet_video/"]""", "--format-sort-force",
                "--format-sort", "res,quality,lang,fps,hdr:12,vcodec:h264,acodec:aac",
                "--windows-filenames", "-P", stage, "-o", "%(title).100B [%(id).32B].%(ext)s",
                "--print-to-file", "after_move:%(.{filepath,url})j", manifest };
            if (transfer != null) {
                argsDownload.Remove("--no-progress");
                argsDownload.AddRange(new[] { "--newline", "--progress", "--progress-delta", "0.2",
                    "--progress-template", "download:PCDL:%(progress._percent_str)s",
                    "--print", "before_dl:PCINFO:%(title)j", "--print", "post_process:PCMERGE" });
            }
            if (cookieFile != null) {
                // yt-dlp writes its cookie jar back on exit. Keep the selected file intact.
                cookieCopy = Path.GetTempFileName();
                File.Copy(cookieFile, cookieCopy, true);
                argsDownload.AddRange(new[] { "--cookies", cookieCopy });
            } else if (browser != null) {
                argsDownload.AddRange(new[] { "--cookies-from-browser", browser });
            }
            argsDownload.AddRange(new[] { "--", link.AbsoluteUri });
            try {
                await Run(ytdlp, argsDownload, token, transfer, manifest);
            } catch (IOException ex) {
                var detail = ex.Message.ToLowerInvariant();
                if (quality != DownloadQuality.Highest && detail.Contains("requested format is not available"))
                    throw UnavailableQuality(quality);
                if (browser != null && new[] { "cookie", "dpapi", "decrypt", "keyring" }.Any(detail.Contains))
                    throw new LoginRequiredException(T("无法使用该浏览器的登录状态。请选择已登录的浏览器或本站 cookies.txt 后重试。"));
                if (RequiresLogin(detail))
                    throw new LoginRequiredException(cookieFile != null ? T("请确认所选文件为本站有效的 Netscape 格式 cookies.txt，并用有权播放视频的账号重试。")
                        : T("此网站要求登录或验证。请先在浏览器中播放视频，再选择相应的登录方式重试。"));
                throw;
            }
            transfer?.Report("check");
            using var record = JsonDocument.Parse(await File.ReadAllTextAsync(manifest, token));
            var input = Path.GetFullPath(record.RootElement.GetProperty("filepath").GetString()
                ?? throw new IOException(T("未找到下载结果。")));
            if (!string.Equals(Path.GetDirectoryName(input), stage, StringComparison.OrdinalIgnoreCase) || !File.Exists(input))
                throw new IOException(T("下载结果路径无效。"));
            using var data = JsonDocument.Parse(await Run(ffprobe, new[] { "-v", "error", "-show_entries",
                "stream=codec_type,codec_name,pix_fmt,width,height", "-of", "json", input }, token, transfer));
            var streams = data.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            var video = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "video");
            if (video.ValueKind == JsonValueKind.Undefined) throw new IOException(T("这条作品只有音频。"));
            var audio = streams.FirstOrDefault(s => s.GetProperty("codec_type").GetString() == "audio");
            var isGif = audio.ValueKind == JsonValueKind.Undefined
                && record.RootElement.TryGetProperty("url", out var url)
                && Uri.TryCreate(url.GetString(), UriKind.Absolute, out var source)
                && source.Host == "video.twimg.com" && source.AbsolutePath.StartsWith("/tweet_video/", StringComparison.Ordinal);
            var width = video.TryGetProperty("width", out var w) ? w.GetInt32() : 0;
            var height = video.TryGetProperty("height", out var h) ? h.GetInt32() : 0;
            if (!isGif && quality != DownloadQuality.Highest && Math.Min(width, height) != (int)quality)
                throw UnavailableQuality(quality);
            var copyVideo = video.GetProperty("codec_name").GetString() == "h264" &&
                video.TryGetProperty("pix_fmt", out var pix) && pix.GetString() == "yuv420p";
            var copyAudio = audio.ValueKind == JsonValueKind.Undefined || audio.GetProperty("codec_name").GetString() == "aac";
            var result = input;
            if (isGif) {
                transfer?.Report("gif");
                result = await MakeGif(input, ffmpeg, Math.Max(width, height), token, transfer);
            }
            else if (!copyVideo || !copyAudio || !Path.GetExtension(input).Equals(".mp4", StringComparison.OrdinalIgnoreCase))
            {
                transfer?.Report("convert");
                result = Path.Combine(stage, Guid.NewGuid() + ".mp4");
                // Bound frame queues for 4K transcodes. Keep the same resolution, preset and CRF.
                bool large = !copyVideo && Math.Max(width, height) >= 3840;
                var args = new List<string> { "-v", "error", "-y", "-nostdin", "-xerror" };
                if (large) args.AddRange(["-threads", "4", "-filter_threads", "4"]);
                args.AddRange(["-i", input, "-map", "0:v:0", "-map", "0:a:0?"]);
                args.AddRange(copyVideo ? new[] { "-c:v", "copy" } : new[] { "-c:v", "libx264", "-preset", "veryfast",
                    "-crf", "18", "-pix_fmt", "yuv420p", "-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2" });
                if (large) args.AddRange(["-x264-params", $"sync-lookahead=1:threads={Math.Min(10, Environment.ProcessorCount)}"]);
                args.AddRange(copyAudio ? new[] { "-c:a", "copy" } : new[] { "-c:a", "aac", "-b:a", "192k" });
                args.AddRange(new[] { "-movflags", "+faststart", result });
                await Run(ffmpeg, args, token, transfer);
            }
            if (transfer != null) {
                var jpg = Path.Combine(stage, Guid.NewGuid() + ".jpg");
                try {
                    await Run(ffmpeg, new[] { "-y", "-nostdin", "-v", "error", "-threads", "1", "-filter_threads", "1", "-i", result, "-frames:v", "1",
                        "-vf", "scale=640:400:force_original_aspect_ratio=decrease", "-q:v", "3", jpg }, token, transfer);
                    if (new FileInfo(jpg).Length is > 0 and < 500000)
                        transfer.Thumbnail = Convert.ToBase64String(await File.ReadAllBytesAsync(jpg, token));
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    // An unavailable thumbnail should never discard a successfully downloaded file.
                }
                await transfer.BeginCommit(token);
            }
            token.ThrowIfCancellationRequested();
            var stem = Path.GetFileNameWithoutExtension(input);
            var extension = isGif ? ".gif" : ".mp4";
            for (var n = 1; ; n++)
            {
                var dest = Path.Combine(folder, n == 1 ? stem + extension : $"{stem} ({n}){extension}");
                try { File.Move(result, dest); return dest; }
                catch (IOException) when (File.Exists(dest)) { }
            }
        }
        finally
        {
            try { if (cookieCopy != null) File.Delete(cookieCopy); }
            finally { Directory.Delete(stage, true); }
        }
    }
}
