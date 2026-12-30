using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using RightBack.Jellyfin.Api;

namespace RightBack.Jellyfin.Tests;

[ColdStallOrder]
public class LocalAuditV1155RegressionTests
{
    private static string Root
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir != null && !File.Exists(Path.Combine(dir.FullName, "RightBack.sln")))
            {
                dir = dir.Parent;
            }
            return dir?.FullName ?? throw new InvalidOperationException("Repository root not found.");
        }
    }

    // Findings #1 & #2: SetupWizard and HolidayPresets/Apply require RequiresElevation policy
    [Theory]
    [InlineData(nameof(RightBackController.SetupWizardStatus))]
    [InlineData(nameof(RightBackController.SetupWizardApply))]
    [InlineData(nameof(RightBackController.HolidayPresetsApply))]
    public void ControllerEndpoints_RequireElevationPolicy(string methodName)
    {
        var method = typeof(RightBackController).GetMethod(methodName, BindingFlags.Public | BindingFlags.Instance);
        Assert.NotNull(method);
        var attrs = method!.GetCustomAttributes<AuthorizeAttribute>(inherit: true).ToArray();
        Assert.Contains(attrs, a => string.Equals(a.Policy, "RequiresElevation", StringComparison.Ordinal));
    }

    // Finding #6: GetOrStartHls returns null when session is not tracked / after manager is disposed
    [Fact]
    public void OnDemandSessionManager_GetOrStartHls_ReturnsNullForUntrackedSession()
    {
        var asm = typeof(RightBackController).Assembly;
        var mgrType = asm.GetType("RightBack.Jellyfin.LiveTv.OnDemandSessionManager", throwOnError: true)!;
        var sessionType = asm.GetType("RightBack.Jellyfin.LiveTv.OnDemandHostSession", throwOnError: true)!;

        using var mgr = (IDisposable)Activator.CreateInstance(mgrType)!;
        var untracked = Activator.CreateInstance(sessionType)!;
        sessionType.GetProperty("SessionId")!.SetValue(untracked, "detached-session");

        var getOrStartHls = mgrType.GetMethod("GetOrStartHls", BindingFlags.Public | BindingFlags.Instance)!;
        var result = getOrStartHls.Invoke(mgr, new object?[] { untracked, "ffmpeg", null, null, null, null, null });
        Assert.Null(result);
    }

    // Finding #9: Disposing OnDemandMpegTsStream after ShutdownShared does not re-instantiate the manager
    [Fact]
    public void OnDemandMpegTsStream_DisposeAfterShutdown_DoesNotRecreateSingletonManager()
    {
        var asm = typeof(RightBackController).Assembly;
        var mgrType = asm.GetType("RightBack.Jellyfin.LiveTv.OnDemandSessionManager", throwOnError: true)!;
        var sessionType = asm.GetType("RightBack.Jellyfin.LiveTv.OnDemandHostSession", throwOnError: true)!;
        var streamType = asm.GetType("RightBack.Jellyfin.LiveTv.OnDemandMpegTsStream", throwOnError: true)!;

        var shutdown = mgrType.GetMethod("ShutdownShared", BindingFlags.Public | BindingFlags.Static)!;
        var tryGet = mgrType.GetMethod("TryGetExisting", BindingFlags.Public | BindingFlags.Static)!;

        shutdown.Invoke(null, null);
        Assert.Null(tryGet.Invoke(null, null));

        var session = Activator.CreateInstance(sessionType)!;
        using (var wrapper = (Stream)Activator.CreateInstance(streamType, new object?[] { new MemoryStream(), session, null })!)
        {
            Assert.True(wrapper.CanRead);
        }

        // Must still be null after stream disposal — no singleton or Timer recreated during shutdown.
        Assert.Null(tryGet.Invoke(null, null));
    }

    // Finding #8: Jellyfin LiveTvHlsSessionManager.GetOrStart does not dispose sessions inside lock
    [Fact]
    public void Jellyfin_LiveTvHlsSessionManager_DoesNotDisposeInsideLock()
    {
        var hlsMgr = File.ReadAllText(Path.Combine(Root, "src", "RightBack.Jellyfin", "LiveTv", "LiveTvHlsSessionManager.cs"));
        Assert.DoesNotContain("DisposeVictim(PopVictimLocked(", hlsMgr);
        Assert.DoesNotContain("existing.Dispose();", hlsMgr);
    }
}
