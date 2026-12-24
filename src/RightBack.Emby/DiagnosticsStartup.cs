using System;
using MediaBrowser.Controller.Plugins;

namespace RightBack.Emby
{
    /// <summary>Applies diagnostics settings at server start and records startup failures when the administrator opted in.</summary>
    public sealed class DiagnosticsStartup : IServerEntryPoint
    {
        public void Run()
        {
            try
            {
                Plugin.Instance?.ApplyDiagnosticsSettings();
            }
            catch (Exception ex)
            {
                DiagnosticsHost.Record("startup", ex, "IServerEntryPoint.Run");
            }
        }

        public void Dispose()
        {
        }
    }
}
