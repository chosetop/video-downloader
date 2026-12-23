using System.Globalization;
using System.Text.Json;

namespace PingCodeDownloader;

internal sealed record TransferUpdate(string Phase, int? Percent = null, string? Title = null);

/// A pause stops only the current tool. yt-dlp can reuse partial downloads in its private directory.
/// A paused conversion restarts the current pass.
internal sealed class TransferControl(IProgress<TransferUpdate> progress)
{
    private readonly object gate = new();
    private TaskCompletionSource? hold;
    private CancellationTokenSource? attempt;
    private bool committing;
    public string? Thumbnail { get; set; }
    public bool IsPaused { get { lock (gate) return hold != null; } }

    public bool Pause()
    {
        lock (gate)
        {
            if (committing || hold != null) return false;
            hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            attempt?.Cancel();
            return true;
        }
    }

    public bool Resume()
    {
        lock (gate)
        {
            if (hold == null) return false;
            hold.TrySetResult();
            hold = null;
            return true;
        }
    }

    public void Report(string phase, int? percent = null, string? title = null) =>
        progress.Report(new TransferUpdate(phase, percent, title));

    public void ReadLine(string line)
    {
        if (line.StartsWith("PCDL:", StringComparison.Ordinal)) {
            var value = line[5..].Trim(' ', '\t', '%', '~');
            int? n = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && double.IsFinite(number) ? (int)Math.Clamp(number, 0, 100) : null;
            Report("fetch", n);
        } else if (line.StartsWith("PCINFO:", StringComparison.Ordinal)) {
            try {
                var title = JsonSerializer.Deserialize<string>(line[7..]) ?? "";
                Report("fetch", title: title[..Math.Min(title.Length, 300)]);
            } catch (JsonException) { return; }
        } else if (line == "PCMERGE") Report("merge");
    }

    public async Task<string> Run(Func<CancellationToken, Task<string>> invoke, CancellationToken lifetime)
    {
        while (true) {
            lifetime.ThrowIfCancellationRequested();
            Task? wait;
            using var child = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
            lock (gate) {
                wait = hold?.Task;
                if (wait == null) attempt = child;
            }
            if (wait != null) { await wait.WaitAsync(lifetime); continue; }
            try {
                return await invoke(child.Token);
            } catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && child.IsCancellationRequested) {
                // Pause and resume can both arrive before the previous process has exited.
            } finally {
                lock (gate) attempt = null;
            }
        }
    }

    public async Task BeginCommit(CancellationToken lifetime)
    {
        while (true) {
            lifetime.ThrowIfCancellationRequested();
            Task? wait;
            lock (gate) {
                wait = hold?.Task;
                if (wait == null) { committing = true; return; }
            }
            await wait.WaitAsync(lifetime);
        }
    }
}
