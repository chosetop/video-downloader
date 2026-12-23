using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PiCode.Setup;

internal sealed class Installation
{
    private readonly string root;
    private readonly Action<string, long, long> report;
    private readonly Dictionary<string, Package> packages;
    internal string Current { get; private set; }

    internal Installation(string root, Action<string, long, long> report)
    {
        this.root = root;
        this.report = report;
        packages = Package.Read(root);
    }

    private async Task<FileStream> Lock(CancellationToken token)
    {
        Directory.CreateDirectory(root);
        while (true)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(Path.Combine(root, "install.lock"), FileMode.OpenOrCreate,
                    FileAccess.ReadWrite, FileShare.None);
            }
            // Sharing/lock violations on Windows, EWOULDBLOCK in portable tests.
            catch (IOException e) when ((e.HResult & 0xffff) is 32 or 33 ||
                (Path.DirectorySeparatorChar == '/' && e.HResult is 11 or 35))
            {
                report("wait", 0, 0);
                await Task.Delay(500, token);
            }
        }
    }

    internal async Task<ProcessStartInfo> Prepare(Downloader downloads, string sibling, IEnumerable<string> paths,
        IEnumerable<string> runtimes, Func<bool> hasWebView, CancellationToken token, bool skipWebView = false)
    {
        using var guard = await Lock(token);
        var app = packages["app"].Folder;
        var start = new ProcessStartInfo(Path.Combine(app, "VideoDownloader.exe")) {
            UseShellExecute = false, WorkingDirectory = app
        };
        var runtime = runtimes.FirstOrDefault(Detection.RuntimeOK);
        var missing = new List<Package>();
        foreach (string key in new[] { "app", "foundation", "windowing", "winrt", "core", "desktop" })
        {
            if (runtime != null && (key == "core" || key == "desktop")) continue;
            if (!packages[key].Check()) missing.Add(packages[key]);
        }
        runtime ??= packages["core"].Folder;
        start.EnvironmentVariables["DOTNET_ROOT_X64"] = runtime;
        start.EnvironmentVariables["DOTNET_ROOT"] = runtime;

        foreach (string key in new[] { "yt-dlp", "ffmpeg", "deno" })
        {
            var package = packages[key];
            var directory = Detection.FindTool(package, sibling, paths, root, token);
            if (directory == null) missing.Add(package);
            foreach (var tool in package.Files)
            {
                var name = Path.GetFileNameWithoutExtension(tool.Path).Replace('-', '_').ToUpperInvariant();
                start.EnvironmentVariables["PICODE_" + name] =
                    Path.Combine(directory ?? package.Folder, Path.GetFileName(tool.Path));
            }
        }

        async Task Install(Package p)
        {
            Current = p.Id;
            report(Current, 0, 0);
            await p.Install(downloads, (done, size) => report(Current, done, size), token);
        }
        foreach (var package in missing) await Install(package);
        if (!skipWebView && !hasWebView())
        {
            Current = "webview";
            var web = packages[Current];
            if (!web.Check()) await Install(web);
            var setup = web.Files.Single();
            report("installWebView", 0, 0);
            token.ThrowIfCancellationRequested();
            // Never run an unchecked installer, even when reusing its cache.
            using var verified = File.OpenRead(setup.Path);
            if (Package.Digest(verified) != setup.Hash) throw new InvalidDataException("SHA-256: WebView2");
            using var process = Process.Start(new ProcessStartInfo(setup.Path, "/silent /install") {
                UseShellExecute = false, WorkingDirectory = web.Folder, CreateNoWindow = true
            });
            var elapsed = Stopwatch.StartNew();
            while (!process.WaitForExit(300))
            {
                token.ThrowIfCancellationRequested();
                if (elapsed.Elapsed.TotalMinutes >= 10) throw new TimeoutException("WebView2");
            }
            if (!hasWebView()) throw new IOException($"Microsoft WebView2 (0x{process.ExitCode:X8})");
        }
        Current = "app";
        token.ThrowIfCancellationRequested();
        return start;
    }
}
