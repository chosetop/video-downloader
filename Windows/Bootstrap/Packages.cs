using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace PiCode.Setup;

// Only the embedded manifest defines where bytes may be installed. No paths or
// commands come from downloaded archives, redirects, or user preferences.
internal sealed class Package
{
    internal string Id, Folder, Url, Hash;
    internal long Length;
    internal readonly List<Block> Blocks = new();
    internal IEnumerable<Target> Files => Blocks.SelectMany(b => b.Files);

    internal sealed class Block
    {
        internal long Offset, Length;
        internal string Hash;
        internal readonly List<Target> Files = new();
    }

    internal sealed class Target
    {
        internal string Path, Hash;
        internal long Offset, Length;
        internal bool Deflated, Ready;

        internal string Stamp(string file)
        {
            var info = new FileInfo(file);
            return info.Exists && info.Length == Length ? Hash + ":" + info.LastWriteTimeUtc.Ticks : null;
        }
    }

    internal static Dictionary<string, Package> Read(string root)
    {
        using var input = new StreamReader(Resource("install.tsv"));
        var packages = new Dictionary<string, Package>();
        Package package = null;
        Block block = null;
        while (input.ReadLine() is string line)
        {
            var v = line.Split('\t');
            switch (v[0])
            {
                case "P":
                    package = new Package { Id = v[1], Folder = Path.Combine(root, v[2]), Url = v[3],
                        Length = long.Parse(v[4]), Hash = v[5] };
                    packages.Add(package.Id, package);
                    break;
                case "B":
                    block = new Block { Offset = long.Parse(v[1]), Length = long.Parse(v[2]), Hash = v[3] };
                    package.Blocks.Add(block);
                    break;
                case "F":
                    block.Files.Add(new Target { Path = Path.Combine(package.Folder, v[1]),
                        Offset = long.Parse(v[2]), Deflated = v[3] == "8", Length = long.Parse(v[4]), Hash = v[5] });
                    break;
                default: throw new InvalidDataException("install.tsv");
            }
        }
        return packages;
    }

    private static Stream Resource(string name) =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream(name) ?? throw new InvalidDataException(name);

    internal static string Digest(Stream input)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
    }

    internal static bool Matches(string file, string hash)
    {
        using var stream = File.OpenRead(file);
        return Digest(stream) == hash;
    }

    // Don't read hundreds of MB on every launch. Recheck hashes if the
    // installation record is missing or a file's size or timestamp changed.
    private string Receipt => Path.Combine(Folder, "." + Id + ".ready");
    internal bool Check()
    {
        var previous = File.Exists(Receipt) ? File.ReadAllLines(Receipt) : Array.Empty<string>();
        var actual = Files.Select(f => f.Stamp(f.Path)).ToArray();
        int i = 0;
        foreach (var f in Files)
        {
            f.Ready = actual[i] != null && ((i < previous.Length && actual[i] == previous[i]) || Matches(f.Path, f.Hash));
            i++;
        }
        if (!Files.All(f => f.Ready)) return false;
        if (!previous.SequenceEqual(actual)) File.WriteAllLines(Receipt, actual);
        return true;
    }

    // A completed file survives cancellation, transfer errors and restarts.
    // Temporary output is never used as an executable.
    private static void Extract(Stream input, long start, IEnumerable<Target> targets, CancellationToken token)
    {
        var buffer = new byte[81920];
        foreach (var f in targets.Where(f => !f.Ready))
        {
            token.ThrowIfCancellationRequested();
            input.Position = f.Offset - start;
            using var inflated = f.Deflated ? new DeflateStream(input, CompressionMode.Decompress, true) : null;
            Stream data = inflated ?? input;
            var directory = Directory.CreateDirectory(Path.GetDirectoryName(f.Path)).FullName;
            var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using (var output = File.Create(temp))
                {
                    long left = f.Length;
                    while (left > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        int count = data.Read(buffer, 0, (int)Math.Min(buffer.Length, left));
                        if (count == 0) throw new EndOfStreamException();
                        output.Write(buffer, 0, count);
                        left -= count;
                    }
                }
                if (!Matches(temp, f.Hash)) throw new InvalidDataException("SHA-256: " + Path.GetFileName(f.Path));
                token.ThrowIfCancellationRequested();
                if (File.Exists(f.Path)) File.Replace(temp, f.Path, null);
                else File.Move(temp, f.Path);
                f.Ready = true;
            }
            finally { File.Delete(temp); }
        }
    }

    // NuGet's local package and older application directories are optional
    // sources. Their bytes must match the same pinned hashes as online installs.
    private bool ReuseSdk(CancellationToken token)
    {
        var source = new Uri(Url);
        var cache = Environment.GetEnvironmentVariable("NUGET_PACKAGES");
        if (!Detection.Absolute(cache))
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".nuget", "packages");
        string nupkg = Path.Combine(cache, source.Segments[2].TrimEnd('/'), source.Segments[3].TrimEnd('/'), source.Segments[4]);
        try
        {
            if (File.Exists(nupkg))
            {
                using var archive = File.OpenRead(nupkg);
                if (archive.Length == Length && Digest(archive) == Hash)
                {
                    Extract(archive, 0, Files, token);
                    return true;
                }
            }
            foreach (var directory in Detection.PreviousApps(Path.GetDirectoryName(Folder)))
            {
                if (directory == Folder) continue;
                foreach (var target in Files.Where(t => !t.Ready))
                {
                    token.ThrowIfCancellationRequested();
                    var path = Path.Combine(directory, target.Path.Substring(Folder.Length + 1));
                    if (target.Stamp(path) == null) continue;
                    using var old = File.OpenRead(path);
                    if (Digest(old) != target.Hash) continue;
                    Extract(old, 0, new[] { new Target { Path = target.Path, Length = target.Length, Hash = target.Hash } }, token);
                    target.Ready = true;
                }
                if (Files.All(t => t.Ready)) return true;
            }
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        return false;
    }

    internal async Task Install(Downloader downloader, Action<long, long> progress, CancellationToken token)
    {
        Directory.CreateDirectory(Folder);
        if (Id == "app")
        {
            using var embedded = Resource("app.zip");
            if (Digest(embedded) != Hash) throw new InvalidDataException("SHA-256: app.zip");
            Extract(embedded, 0, Files, token);
        }
        else if (!(Url.StartsWith("https://api.nuget.org/v3-flatcontainer/", StringComparison.Ordinal) && ReuseSdk(token)))
        {
            var pending = Blocks.Where(b => b.Files.Any(f => !f.Ready)).ToList();
            long completed = 0, total = pending.Sum(b => b.Length);
            foreach (var b in pending)
            {
                using var temp = new FileStream(Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".part"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
                bool full = await downloader.Fetch(this, b, temp, (done, size) =>
                    progress(completed + done, size == Length ? completed + size : total), token);
                Extract(temp, full ? 0 : b.Offset, full ? Files : b.Files, token);
                if (full) break;
                completed += b.Length;
            }
        }
        if (!Files.All(f => f.Ready)) throw new InvalidDataException(Id);
        File.WriteAllLines(Receipt, Files.Select(f => f.Stamp(f.Path)));
    }
}
