using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

namespace PiCode.Setup;

internal static class Detection
{
    internal static readonly string Local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static string RegistryString(string name, string key)
    {
        try { return Registry.GetValue(name, key, null) as string; }
        catch (Exception e) when (e is UnauthorizedAccessException || e is System.Security.SecurityException) { return null; }
    }

    internal static bool HasWebView()
    {
        const string clients = @"\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}";
        return new[] { @"HKEY_CURRENT_USER\Software", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node" }
            .Any(key => Version.TryParse(RegistryString(key + clients, "pv"), out var v) && v.Major > 0);
    }

    internal static IEnumerable<string> RuntimeRoots()
    {
        yield return Environment.GetEnvironmentVariable("DOTNET_ROOT_X64");
        yield return Environment.GetEnvironmentVariable("DOTNET_ROOT");
        foreach (var prefix in new[] { @"HKEY_LOCAL_MACHINE\SOFTWARE", @"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node" })
            yield return RegistryString(prefix + @"\dotnet\Setup\InstalledVersions\x64", "InstallLocation");
        var standard = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "dotnet");
        yield return standard;
        yield return Path.Combine(standard, "x64");
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet");
    }

    internal static IEnumerable<string> ToolFolders()
    {
        yield return Path.Combine(Local, "Microsoft", "WinGet", "Links");
        foreach (var path in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
            yield return path.Trim().Trim('"');
    }

    // Avoid executing dotnet from PATH or accepting an x86, Core-only, or preview runtime.
    private static bool X64(string binary)
    {
        if (!File.Exists(binary)) return false;
        using var file = new BinaryReader(File.OpenRead(binary));
        if (file.ReadUInt16() != 0x5a4d) return false;
        file.BaseStream.Position = 0x3c;
        file.BaseStream.Position = file.ReadUInt32();
        return file.ReadUInt32() == 0x4550 && file.ReadUInt16() == 0x8664;
    }

    internal static bool RuntimeOK(string root)
    {
        try
        {
            if (!Absolute(root) || !X64(Path.Combine(root, "dotnet.exe"))) return false;
            bool Has(string path, string native, params string[] files) =>
                Directory.EnumerateDirectories(Path.Combine(root, path)).Any(dir =>
                    Version.TryParse(Path.GetFileName(dir), out var v) &&
                    (files.Length == 0 ? v.Major >= 8 : v.Major == 8 && v.Minor == 0)
                    && (native == null || X64(Path.Combine(dir, native)))
                    && files.All(name => File.Exists(Path.Combine(dir, name))));
            return Has(Path.Combine("host", "fxr"), "hostfxr.dll")
                && Has(Path.Combine("shared", "Microsoft.NETCore.App"), "coreclr.dll",
                    "hostpolicy.dll", "System.Private.CoreLib.dll", "Microsoft.NETCore.App.deps.json")
                && Has(Path.Combine("shared", "Microsoft.WindowsDesktop.App"), null,
                    "System.Windows.Forms.dll", "Microsoft.WindowsDesktop.App.deps.json", "Microsoft.WindowsDesktop.App.runtimeconfig.json");
        }
        catch (Exception e) when (FileError(e)) { return false; }
    }

    internal static bool Absolute(string path) => !string.IsNullOrEmpty(path)
        && (Path.DirectorySeparatorChar == '/' ? path[0] == '/' :
            path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && (path[2] == '\\' || path[2] == '/'));

    private static bool FileError(Exception e) =>
        e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException;

    // Look only in this product's previous installs and the .NET single-file
    // extraction cache. The caller independently verifies the exact SDK hashes.
    internal static IEnumerable<string> PreviousApps(string root)
    {
        string cache = Environment.GetEnvironmentVariable("DOTNET_BUNDLE_EXTRACT_BASE_DIR");
        if (!Absolute(cache)) cache = Path.Combine(Path.GetTempPath(), ".net");
        foreach (var path in new[] { root, Path.Combine(cache, "VideoDownloader") })
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(path, path == root ? "app-*" : "*"); }
            catch (Exception e) when (FileError(e)) { continue; }
            foreach (var dir in dirs.OrderByDescending(x => x, StringComparer.OrdinalIgnoreCase).Take(8))
                yield return dir;
        }
    }

    private static string Probe(string path, string arguments, CancellationToken token)
    {
        var info = new ProcessStartInfo(path, arguments) {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(path)
        };
        using var child = Process.Start(info);
        var output = child.StandardOutput.ReadToEndAsync();
        var errors = child.StandardError.ReadToEndAsync();
        for (int ticks = 0; !child.WaitForExit(100); ticks++)
        {
            if (ticks < 99 && !token.IsCancellationRequested) continue;
            try { child.Kill(); } catch (InvalidOperationException) { }
            token.ThrowIfCancellationRequested();
            return "";
        }
        return child.ExitCode == 0 && output.Wait(1500) && errors.Wait(1500) ? output.Result : "";
    }

    private static bool Supports(string key, string directory, CancellationToken token)
    {
        var exe = Path.Combine(directory, key + ".exe");
        if (key == "yt-dlp")
        {
            var version = Probe(exe, "--ignore-config --no-plugin-dirs --version", token).Trim();
            return Version.TryParse(version, out var v) && v >= new Version(2026, 11, 23);
        }
        if (key == "deno")
        {
            var match = Regex.Match(Probe(exe, "--version", token), @"^deno (\d+\.\d+\.\d+)");
            return Version.TryParse(match.Groups[1].Value, out var v) && v >= new Version(2, 3, 0);
        }
        var encoders = Probe(exe, "-hide_banner -encoders", token);
        var filters = Probe(exe, "-hide_banner -filters", token);
        return encoders.Contains(" libx264 ") && encoders.Contains(" aac ")
            && filters.Contains(" palettegen ") && filters.Contains(" paletteuse ")
            && Probe(Path.Combine(directory, "ffprobe.exe"), "-version", token).StartsWith("ffprobe version");
    }

    // Sibling tools from the previous portable ZIP must match the pinned
    // binaries. Only probe commands from the user's configured search paths.
    internal static string FindTool(Package p, string sibling, IEnumerable<string> folders,
                                    string state, CancellationToken token)
    {
        if (p.Check()) return p.Folder;
        var names = p.Files.Select(f => Path.GetFileName(f.Path)).ToArray();
        var receipt = Path.Combine(state, "." + p.Id + ".external");
        var known = File.Exists(receipt) ? File.ReadAllLines(receipt) : Array.Empty<string>();
        foreach (var dir in new[] { sibling }.Concat(folders).Where(Absolute).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            token.ThrowIfCancellationRequested();
            try
            {
                var info = names.Select(name => new FileInfo(Path.Combine(dir, name))).ToArray();
                if (!info.All(f => f.Exists && f.Length > 0)) continue;
                var stamp = info.Select(f => p.Hash + "|" + f.FullName + "|" + f.Length + "|" + f.LastWriteTimeUtc.Ticks).ToArray();
                if (known.SequenceEqual(stamp)) return dir;
                bool valid = dir == sibling
                    ? p.Files.Zip(info, (entry, f) => entry.Length == f.Length && Package.Matches(f.FullName, entry.Hash)).All(x => x)
                    : Supports(p.Id, dir, token);
                if (!valid) continue;
                File.WriteAllLines(receipt, stamp);
                return dir;
            }
            catch (Exception e) when (FileError(e) || e is Win32Exception || e is InvalidOperationException || e is AggregateException) { }
        }
        return null;
    }
}
