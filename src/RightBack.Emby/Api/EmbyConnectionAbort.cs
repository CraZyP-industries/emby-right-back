using System;
using System.Reflection;

namespace RightBack.Emby.Api
{
    /// <summary>
    /// Aborts the Kestrel connection behind an Emby response. Emby 4.8 and 4.10 expose no public
    /// abort API, so the HttpContext is reached by reflection. A missing route leaves the caller
    /// on the existing cancel-and-dispose close.
    /// </summary>
    internal static class EmbyConnectionAbort
    {
        private static int _loggedMissing;

        public static bool TryAbort(object response)
        {
            if (response == null)
            {
                return false;
            }
            try
            {
                var context = FindHttpContext(response);
                if (context == null)
                {
                    return false;
                }
                var abort = context.GetType().GetMethod("Abort", Type.EmptyTypes);
                if (abort == null)
                {
                    return false;
                }
                abort.Invoke(context, null);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void LogMissingOnce(object response)
        {
            if (System.Threading.Interlocked.Exchange(ref _loggedMissing, 1) != 0)
            {
                return;
            }
            try
            {
                var request = response?.GetType().GetProperty("Request")?.GetValue(response);
                var logger = request?.GetType().GetProperty("Logger")?.GetValue(request);
                var warn = logger?.GetType().GetMethod("Warn", new[] { typeof(string), typeof(object[]) });
                if (warn != null)
                {
                    warn.Invoke(logger, new object[] { "RightBack could not abort a stalled live stream connection. The write was cancelled and the previous close behavior was kept.", new object[0] });
                    return;
                }
            }
            catch (Exception)
            {
            }
            try
            {
                Plugin.Instance?.DebugLog?.Warn("livetv", "RightBack could not abort a stalled live stream connection. The write was cancelled and the previous close behavior was kept.");
            }
            catch (Exception)
            {
            }
        }

        private static object FindHttpContext(object response)
        {
            var request = response.GetType().GetProperty("Request")?.GetValue(response);
            var fromRequest = FindContextField(request);
            if (fromRequest != null)
            {
                return fromRequest;
            }
            var responseField = FindFieldValue(response, "response");
            if (responseField == null)
            {
                return null;
            }
            var httpContext = responseField.GetType().GetProperty("HttpContext")?.GetValue(responseField);
            if (httpContext != null && httpContext.GetType().GetMethod("Abort", Type.EmptyTypes) != null)
            {
                return httpContext;
            }
            return null;
        }

        private static object FindContextField(object request)
        {
            if (request == null)
            {
                return null;
            }
            var direct = FindFieldValue(request, "context");
            if (direct != null && direct.GetType().GetMethod("Abort", Type.EmptyTypes) != null)
            {
                return direct;
            }
            return null;
        }

        private static object FindFieldValue(object target, string name)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                if (field != null)
                {
                    return field.GetValue(target);
                }
            }
            return null;
        }
    }
}
