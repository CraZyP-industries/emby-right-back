using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Api
{
    /// <summary>Streams a body (text or live MPEG-TS) to the ASP.NET response in chunks.</summary>
    public sealed class StreamingHttpResult : IActionResult
    {
        private readonly Stream _body;
        private readonly bool _flushEachChunk;
        private readonly RightBack.Core.LiveTv.RawLiveStreamHandle _rawWatch;

        public StreamingHttpResult(Stream body, string contentType, int status = 200, bool flushEachChunk = false, bool watchStalledReader = false)
        {
            _body = body;
            ContentType = contentType;
            Status = status;
            _flushEachChunk = flushEachChunk;
            if (watchStalledReader && body != null)
            {
                _rawWatch = LiveTvStreamLimiter.WatchRawStream(() =>
                {
                    try { body.Dispose(); } catch (Exception) { }
                });
            }
        }

        public StreamingHttpResult(string text, string contentType, int status = 200)
            : this(new MemoryStream(Encoding.UTF8.GetBytes(RewriteIfText(text, contentType))), contentType, status)
        {
        }

        public int Status { get; set; }

        public string ContentType { get; set; }

        public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>();

        public async Task ExecuteResultAsync(ActionContext context)
        {
            var response = context.HttpContext.Response;
            response.StatusCode = Status;
            response.ContentType = ContentType;
            foreach (var h in Headers)
            {
                response.Headers[h.Key] = h.Value;
            }

            var buffer = new byte[32 * 1024];
            var cancellationToken = context.HttpContext.RequestAborted;
            CancellationTokenSource linked = null;
            var writeToken = cancellationToken;
            if (_rawWatch != null)
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                writeToken = linked.Token;
                _rawWatch.AttachCancel(() =>
                {
                    try { linked.Cancel(); } catch (Exception) { }
                });
                _rawWatch.NoteBodyStarted();
            }
            var diag = RightBack.Jellyfin.LiveTv.StallDiag.Enabled ? RightBack.Jellyfin.LiveTv.StallDiag.Current.Value : null;
            if (diag != null) diag.BodyStartedUtc = DateTime.UtcNow;
            try
            {
                if (ShouldRewrite(ContentType) && _body.CanSeek)
                {
                    using (var reader = new StreamReader(_body, Encoding.UTF8, true, 4096, leaveOpen: true))
                    {
                        var text = JellyfinApiKey.Rewrite(await reader.ReadToEndAsync().ConfigureAwait(false));
                        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
                        await response.Body.WriteAsync(bytes, 0, bytes.Length, writeToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    int n;
                    while ((n = await _body.ReadAsync(buffer, 0, buffer.Length, writeToken).ConfigureAwait(false)) > 0)
                    {
                        if (_rawWatch != null)
                        {
                            _rawWatch.BeginWrite();
                        }
                        if (diag != null)
                        {
                            diag.WritePending = true;
                            diag.WriteEnterUtc = DateTime.UtcNow;
                        }
                        await response.Body.WriteAsync(buffer, 0, n, writeToken).ConfigureAwait(false);
                        if (diag != null)
                        {
                            diag.SocketBytesWritten += n;
                            diag.WriteDoneUtc = DateTime.UtcNow;
                        }
                        if (_flushEachChunk)
                        {
                            await response.Body.FlushAsync(writeToken).ConfigureAwait(false);
                            if (diag != null)
                            {
                                diag.SocketBytesFlushed += n;
                                diag.FlushDoneUtc = DateTime.UtcNow;
                            }
                        }
                        if (diag != null) diag.WritePending = false;
                        if (_rawWatch != null)
                        {
                            _rawWatch.NoteProgress();
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Client disconnected, or the reader stopped taking data.
            }
            catch (IOException)
            {
                // Client disconnected.
            }
            catch (ObjectDisposedException)
            {
                // Stall reclaim closed the body while this writer was blocked.
            }
            finally
            {
                if (_rawWatch != null)
                {
                    _rawWatch.Complete();
                }
                if (linked != null)
                {
                    linked.Dispose();
                }
                _body.Dispose();
            }
        }

        private static bool ShouldRewrite(string contentType)
        {
            if (string.IsNullOrEmpty(contentType))
            {
                return false;
            }
            return contentType.IndexOf("mpegurl", StringComparison.OrdinalIgnoreCase) >= 0
                || contentType.IndexOf("xml", StringComparison.OrdinalIgnoreCase) >= 0
                || contentType.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string RewriteIfText(string text, string contentType)
        {
            return ShouldRewrite(contentType) ? JellyfinApiKey.Rewrite(text) : text;
        }
    }
}
