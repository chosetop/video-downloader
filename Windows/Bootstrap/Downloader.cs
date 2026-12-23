using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace PiCode.Setup;

internal sealed class Downloader : IDisposable
{
    private readonly HttpClient client;

    internal Downloader(HttpMessageHandler handler = null)
    {
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("PiCode-Video-Downloader/1.8");
        client.Timeout = TimeSpan.FromSeconds(45);
    }

    public void Dispose() => client.Dispose();

    private async Task<HttpResponseMessage> Open(Uri url, Package.Block range, CancellationToken token)
    {
        for (int i = 0; i < 8; i++)
        {
            if (url.Scheme != Uri.UriSchemeHttps || url.UserInfo != "") throw new InvalidDataException("HTTPS");
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            if (range != null) request.Headers.Range = new RangeHeaderValue(range.Offset, range.Offset + range.Length - 1);
            var reply = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)reply.StatusCode < 300 || (int)reply.StatusCode >= 400 || reply.Headers.Location == null) return reply;
            using (reply) url = new Uri(url, reply.Headers.Location);
        }
        throw new HttpRequestException("HTTP redirect limit");
    }

    // True indicates a complete archive. Hosts without byte-range support
    // can return HTTP 200, so verify that against the full archive hash.
    internal async Task<bool> Fetch(Package package, Package.Block block, Stream destination,
                                    Action<long, long> progress, CancellationToken token)
    {
        var url = new Uri(package.Url);
        var range = block.Length == package.Length ? null : block;
        for (int attempt = 0; ; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                using var response = await Open(url, range, token);
                response.EnsureSuccessStatusCode();
                bool full = response.StatusCode == HttpStatusCode.OK;
                var content = response.Content;
                var span = content.Headers.ContentRange;
                long expected = full ? package.Length : block.Length;
                if (!full && (response.StatusCode != HttpStatusCode.PartialContent || range == null
                    || span?.From != block.Offset || span.To != block.Offset + block.Length - 1
                    || span.Length != package.Length))
                    throw new InvalidDataException("HTTP Content-Range");
                if (content.Headers.ContentLength is long size && size != expected)
                    throw new InvalidDataException("HTTP Content-Length");

                destination.SetLength(0);
                destination.Position = 0;
                using var stream = await content.ReadAsStreamAsync();
                using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
                using var abort = idle.Token.Register(response.Dispose);
                var timer = Stopwatch.StartNew();
                var buffer = new byte[81920];
                progress(0, expected);
                while (destination.Position < expected)
                {
                    idle.CancelAfter(TimeSpan.FromSeconds(45));
                    int n = await stream.ReadAsync(buffer, 0, buffer.Length, idle.Token);
                    if (n == 0) throw new EndOfStreamException();
                    if (destination.Position + n > expected) throw new InvalidDataException("HTTP Content-Length");
                    destination.Write(buffer, 0, n);
                    if (timer.ElapsedMilliseconds < 100) continue;
                    progress(destination.Position, expected);
                    timer.Restart();
                }
                idle.CancelAfter(Timeout.Infinite);
                token.ThrowIfCancellationRequested();
                destination.Position = 0;
                if (Package.Digest(destination) != (full ? package.Hash : block.Hash))
                    throw new InvalidDataException("SHA-256: " + package.Id);
                progress(expected, expected);
                return full;
            }
            catch (Exception ex) when (attempt < 2 && (ex is HttpRequestException || ex is IOException
                || ex is OperationCanceledException || ex is ObjectDisposedException || ex is InvalidDataException))
            {
                token.ThrowIfCancellationRequested();
                if (url.Host == "builds.dotnet.microsoft.com")
                    url = new UriBuilder(url) { Host = "dotnetcli.blob.core.windows.net" }.Uri;
                if (attempt == 1 || ex is InvalidDataException) range = null;
                await Task.Delay(700 * (attempt + 1), token);
            }
        }
    }
}
