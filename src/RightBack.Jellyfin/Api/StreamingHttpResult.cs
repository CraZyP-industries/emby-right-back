using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace RightBack.Jellyfin.Api
{
    /// <summary>Streams a body (text or live MPEG-TS) to the ASP.NET response in chunks.</summary>
    public sealed class StreamingHttpResult : IActionResult
    {
        private readonly Stream _body;
        private readonly bool _flushEachChunk;

        public StreamingHttpResult(Stream body, string contentType, int status = 200, bool flushEachChunk = false)
        {
            _body = body;
            ContentType = contentType;
            Status = status;
            _flushEachChunk = flushEachChunk;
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
            try
            {
                if (ShouldRewrite(ContentType) && _body.CanSeek)
                {
                    using (var reader = new StreamReader(_body, Encoding.UTF8, true, 4096, leaveOpen: true))
                    {
                        var text = JellyfinApiKey.Rewrite(await reader.ReadToEndAsync().ConfigureAwait(false));
                        var bytes = Encoding.UTF8.GetBytes(text ?? string.Empty);
                        await response.Body.WriteAsync(bytes, 0, bytes.Length, cancellationToken).ConfigureAwait(false);
                    }
                }
                else
                {
                    int n;
                    while ((n = await _body.ReadAsync(buffer, 0, buffer.Length, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await response.Body.WriteAsync(buffer, 0, n, cancellationToken).ConfigureAwait(false);
                        if (_flushEachChunk)
                        {
                            await response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Client disconnected.
            }
            catch (IOException)
            {
                // Client disconnected.
            }
            finally
            {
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
