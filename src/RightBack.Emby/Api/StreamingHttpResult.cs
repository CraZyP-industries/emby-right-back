using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using MediaBrowser.Model.Services;

namespace RightBack.Emby.Api
{
    /// <summary>
    /// Streams a body (text or live MPEG-TS) to the response in chunks.
    /// Writes through IResponse.OutputWriter by reflection so the plugin assembly does not
    /// reference System.Memory (PipeWriter.WriteAsync takes ReadOnlyMemory&lt;byte&gt;), keeping
    /// RightBack.Emby.dll free of extra runtime dependencies.
    /// </summary>
    public sealed class StreamingHttpResult : IHttpResult, IAsyncStreamWriter
    {
        private readonly Stream _body;
        private readonly bool _flushEachChunk;
        private readonly RightBack.Core.LiveTv.RawLiveStreamHandle _rawWatch;

        public StreamingHttpResult(Stream body, string contentType, int status = 200, bool flushEachChunk = false, bool watchStalledReader = false)
        {
            _body = body;
            ContentType = contentType;
            Status = status;
            StatusCode = (HttpStatusCode)status;
            _flushEachChunk = flushEachChunk;
            if (watchStalledReader && body != null)
            {
                _rawWatch = LiveTv.LiveTvStreamLimiter.WatchRawStream(() =>
                {
                    try { body.Dispose(); } catch (Exception) { }
                });
            }
        }

        public StreamingHttpResult(string text, string contentType, int status = 200)
            : this(new MemoryStream(System.Text.Encoding.UTF8.GetBytes(text ?? string.Empty)), contentType, status)
        {
        }

        public int Status { get; set; }

        public HttpStatusCode StatusCode { get; set; }

        public string ContentType { get; set; }

        public IRequest RequestContext { get; set; }

        public IDictionary<string, string> Headers { get; } = new Dictionary<string, string>();

        public async Task WriteToAsync(IResponse response, CancellationToken cancellationToken)
        {
            response.ContentType = ContentType;
            response.StatusCode = Status;
            response.SendChunked = true;
            foreach (var h in Headers)
            {
                response.AddHeader(h.Key, h.Value);
            }
            // Read OutputWriter by reflection so this assembly does not reference System.IO.Pipelines.
            var prop = response.GetType().GetProperty("OutputWriter");
            var writer = prop == null ? null : prop.GetValue(response);
            if (writer == null)
            {
                _body.Dispose();
                return;
            }
            var writeAsync = FindWriteAsync(writer.GetType());
            var buffer = new byte[32 * 1024];
            CancellationTokenSource linked = null;
            var writeToken = cancellationToken;
            if (_rawWatch != null)
            {
                linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                writeToken = linked.Token;
                _rawWatch.AttachCancel(() =>
                {
                    try { linked.Cancel(); } catch (Exception) { }
                    if (!EmbyConnectionAbort.TryAbort(response))
                    {
                        EmbyConnectionAbort.LogMissingOnce(response);
                    }
                });
                _rawWatch.NoteBodyStarted();
            }
            try
            {
                int n;
                while ((n = await _body.ReadAsync(buffer, 0, buffer.Length, writeToken).ConfigureAwait(false)) > 0)
                {
                    if (writeAsync == null)
                    {
                        throw new InvalidOperationException("Response writer does not support WriteAsync.");
                    }
                    object memory = CreateMemory(writeAsync.GetParameters()[0].ParameterType, buffer, n);
                    if (_rawWatch != null)
                    {
                        _rawWatch.BeginWrite();
                    }
                    await InvokeAsync(writeAsync, writer, new[] { memory, (object)writeToken }).ConfigureAwait(false);
                    if (_flushEachChunk)
                    {
                        var flush = writer.GetType().GetMethod("FlushAsync", new[] { typeof(CancellationToken) });
                        if (flush != null)
                        {
                            await InvokeAsync(flush, writer, new object[] { writeToken }).ConfigureAwait(false);
                        }
                    }
                    if (_rawWatch != null)
                    {
                        _rawWatch.NoteProgress();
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

        private static Task InvokeAsync(MethodInfo method, object target, object[] args)
        {
            try
            {
                return AsTask(method.Invoke(target, args));
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                ExceptionDispatchInfo.Capture(ex.InnerException).Throw();
                throw;
            }
        }

        private static MethodInfo FindWriteAsync(Type writerType)
        {
            foreach (var m in writerType.GetMethods())
            {
                if (m.Name != "WriteAsync")
                {
                    continue;
                }
                var ps = m.GetParameters();
                if (ps.Length == 2 && ps[1].ParameterType == typeof(CancellationToken) && ps[0].ParameterType.IsGenericType)
                {
                    return m;
                }
            }
            return null;
        }

        private static object CreateMemory(Type memoryType, byte[] buffer, int count)
        {
            var ctor = memoryType.GetConstructor(new[] { typeof(byte[]), typeof(int), typeof(int) });
            if (ctor != null)
            {
                return ctor.Invoke(new object[] { buffer, 0, count });
            }
            return Activator.CreateInstance(memoryType, new object[] { buffer });
        }

        private static async Task AsTask(object valueTask)
        {
            if (valueTask == null)
            {
                return;
            }
            var t = valueTask as Task;
            if (t != null)
            {
                await t.ConfigureAwait(false);
                return;
            }
            var m = valueTask.GetType().GetMethod("AsTask", Type.EmptyTypes);
            if (m != null)
            {
                await ((Task)m.Invoke(valueTask, null)).ConfigureAwait(false);
            }
        }
    }
}
