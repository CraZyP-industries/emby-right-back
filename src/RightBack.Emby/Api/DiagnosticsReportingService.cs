using System;
using MediaBrowser.Controller;
using MediaBrowser.Controller.MediaEncoding;
using MediaBrowser.Controller.Net;
using MediaBrowser.Model.Services;
using RightBack.Core.Diagnostics;

namespace RightBack.Emby.Api
{
    [Route("/RightBack/Diagnostics/Preview", "GET", Summary = "Preview the redacted opt-in diagnostics JSON bundle (admin, needs EnableDiagnosticsReporting)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDiagnosticsPreview
    {
    }

    [Route("/RightBack/Diagnostics/Download", "GET", Summary = "Download the redacted opt-in diagnostics JSON bundle (admin, needs EnableDiagnosticsReporting)")]
    [Authenticated(Roles = "Admin")]
    public class GetRightBackDiagnosticsDownload
    {
    }

    [Route("/RightBack/Diagnostics/Clear", "POST", Summary = "Clear the captured crash ring buffer (admin, needs EnableDiagnosticsReporting)")]
    [Authenticated(Roles = "Admin")]
    public class PostRightBackDiagnosticsClear
    {
    }

    /// <summary>
    /// Admin-only, opt-in diagnostics. Returns HTTP 403 when EnableDiagnosticsReporting is false.
    /// Building a bundle never sends data off the server.
    /// </summary>
    public class DiagnosticsReportingService : IService, IRequiresRequest
    {
        private readonly IServerApplicationHost _appHost;
        private readonly IMediaEncoder _mediaEncoder;

        public IRequest Request { get; set; }

        public DiagnosticsReportingService(IServerApplicationHost appHost, IMediaEncoder mediaEncoder)
        {
            _appHost = appHost;
            _mediaEncoder = mediaEncoder;
        }

        private static PluginConfiguration Config => Plugin.Instance?.Configuration ?? new PluginConfiguration();

        public object Get(GetRightBackDiagnosticsPreview request)
        {
            var denied = DenyIfDisabled();
            if (denied != null)
            {
                return denied;
            }
            try
            {
                var input = DiagnosticsHost.BuildInput(_appHost, _mediaEncoder);
                string json = DiagnosticsBundleBuilder.BuildJson(input);
                var result = new StreamingHttpResult(json, "application/json; charset=utf-8");
                result.Headers["X-Wbrb-Issue-Url"] = DiagnosticsGitHubIssueUrlBuilder.Build(input, DiagnosticsBundleBuilder.DownloadFileName(input.GeneratedUtc));
                return result;
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("diagnostics", ex, "/RightBack/Diagnostics/Preview");
                return Error(500, "Could not build the diagnostics preview.");
            }
        }

        public object Get(GetRightBackDiagnosticsDownload request)
        {
            var denied = DenyIfDisabled();
            if (denied != null)
            {
                return denied;
            }
            try
            {
                var input = DiagnosticsHost.BuildInput(_appHost, _mediaEncoder);
                string json = DiagnosticsBundleBuilder.BuildJson(input);
                string fileName = DiagnosticsBundleBuilder.DownloadFileName(input.GeneratedUtc);
                var result = new StreamingHttpResult(json, "application/json; charset=utf-8");
                result.Headers["Content-Disposition"] = "attachment; filename=\"" + fileName + "\"";
                return result;
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("diagnostics", ex, "/RightBack/Diagnostics/Download");
                return Error(500, "Could not build the diagnostics download.");
            }
        }

        public object Post(PostRightBackDiagnosticsClear request)
        {
            var denied = DenyIfDisabled();
            if (denied != null)
            {
                return denied;
            }
            DiagnosticsCollector.Shared.Clear();
            return new StreamingHttpResult("{\"cleared\":true,\"remaining\":0}", "application/json; charset=utf-8");
        }

        private object DenyIfDisabled()
        {
            if (DiagnosticsGate.AllowsAccess(Config.EnableDiagnosticsReporting))
            {
                return null;
            }
            Plugin.Instance?.DebugLog.Warn("diagnostics", "Diagnostics endpoint called while EnableDiagnosticsReporting is false");
            return Error(403, "RightBack diagnostics reporting is disabled (EnableDiagnosticsReporting = false).");
        }

        private object Error(int status, string message)
        {
            if (Request?.Response != null)
            {
                Request.Response.StatusCode = status;
            }
            return new StreamingHttpResult("{\"error\":\"" + (message ?? string.Empty).Replace("\"", "'") + "\"}", "application/json; charset=utf-8", status);
        }
    }
}
