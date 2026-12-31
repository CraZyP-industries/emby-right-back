using System.Threading.Tasks;
using MediaBrowser.Common.Api;
using MediaBrowser.Controller.Chapters;
using MediaBrowser.Controller.Library;
using MediaBrowser.Controller.MediaEncoding;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RightBack.Jellyfin.LiveTv;

namespace RightBack.Jellyfin.Api
{
    /// <summary>Jellyfin HTTP endpoints for We'll Be Right Back. Jellyfin 12 has no /emby prefix.</summary>
    [ApiController]
    [Authorize]
    public sealed class RightBackController : ControllerBase
    {
        private readonly ILibraryManager _libraryManager;
        private readonly IChapterManager _chapters;
        private readonly IMediaEncoder _mediaEncoder;
        private readonly HostJson _json;

        public RightBackController(ILibraryManager libraryManager, IChapterManager chapters, IMediaEncoder mediaEncoder, HostJson json)
        {
            _libraryManager = libraryManager;
            _chapters = chapters;
            _mediaEncoder = mediaEncoder;
            _json = json;
        }

        [HttpGet("/RightBack/Capabilities")]
        public IActionResult Capabilities()
        {
            return Write(new CapabilitiesService().Get(new GetRightBackCapabilities()), null);
        }

        [HttpGet("/RightBack/Lineup")]
        public async Task<IActionResult> Lineup()
        {
            var call = HostCall.From(HttpContext);
            var svc = new ExportAndLineupService(_libraryManager, _chapters) { Call = call };
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackLineup>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/Lineup/ApplyYear")]
        public async Task<IActionResult> LineupApplyYear()
        {
            var call = HostCall.From(HttpContext);
            var svc = new ExportAndLineupService(_libraryManager, _chapters) { Call = call };
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackLineupApplyYear>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/Filler/Clips")]
        public async Task<IActionResult> FillerClips()
        {
            var call = HostCall.From(HttpContext);
            var svc = new FillerService(_libraryManager) { Call = call };
            return Write(svc.Get(await HostBinder.BindAsync<GetFillerClips>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/Filler/Break")]
        public async Task<IActionResult> FillerBreak()
        {
            var call = HostCall.From(HttpContext);
            var svc = new FillerService(_libraryManager) { Call = call };
            return Write(svc.Get(await HostBinder.BindAsync<GetFillerBreak>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/Filler/Staging/Preview")]
        public IActionResult FillerStagingPreview()
        {
            var svc = new FillerStagingService(_libraryManager, _mediaEncoder);
            return Write(svc.Get(new GetRightBackFillerStagingPreview()), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/Filler/Staging/Scan")]
        public async Task<IActionResult> FillerStagingScan()
        {
            var svc = new FillerStagingService(_libraryManager, _mediaEncoder);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackFillerStagingScan>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/BreakShare/Preview")]
        public IActionResult BreakSharePreview()
        {
            var svc = new BreakMarkShareService(_libraryManager, _chapters);
            return Write(svc.Get(new GetRightBackBreakSharePreview()), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/BreakShare/Export")]
        public async Task<IActionResult> BreakShareExport()
        {
            var svc = new BreakMarkShareService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackBreakShareExport>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/BreakShare/Import")]
        public async Task<IActionResult> BreakShareImport()
        {
            var svc = new BreakMarkShareService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackBreakShareImport>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/Filler/Staging/Apply")]
        public async Task<IActionResult> FillerStagingApply()
        {
            var svc = new FillerStagingService(_libraryManager, _mediaEncoder);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackFillerStagingApply>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpGet("/RightBack/Client/Lineup")]
        public async Task<IActionResult> ClientLineup()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackClientLineup>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/Client/TopShelf")]
        public async Task<IActionResult> ClientTopShelf()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackClientTopShelf>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/Client/Health")]
        public async Task<IActionResult> ClientHealth()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackClientHealth>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpPost("/RightBack/OnDemand/Sessions")]
        public async Task<IActionResult> OnDemandCreate()
        {
            var call = HostCall.From(HttpContext);
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackOnDemandSessions>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/OnDemand/{sessionId}/stream")]
        public async Task<IActionResult> OnDemandStream(string sessionId)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackOnDemandStream>(HttpContext).ConfigureAwait(false);
            request.SessionId = sessionId;
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Get(request), call);
        }

        [HttpGet("/RightBack/OnDemand/{sessionId}/live.m3u8")]
        public async Task<IActionResult> OnDemandHlsPlaylist(string sessionId)
        {
            return await OnDemandHls(sessionId, "live.m3u8").ConfigureAwait(false);
        }

        [HttpGet("/RightBack/OnDemand/{sessionId}/channels.m3u")]
        public async Task<IActionResult> OnDemandM3u(string sessionId)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackOnDemandM3u>(HttpContext).ConfigureAwait(false);
            request.SessionId = sessionId;
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Get(request), call);
        }

        [HttpGet("/RightBack/OnDemand/{sessionId}/{segmentFile}")]
        public async Task<IActionResult> OnDemandHlsSegment(string sessionId, string segmentFile)
        {
            return await OnDemandHls(sessionId, segmentFile).ConfigureAwait(false);
        }

        [HttpGet("/RightBack/OnDemand/{sessionId}")]
        public IActionResult OnDemandStatus(string sessionId)
        {
            var call = HostCall.From(HttpContext);
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Get(new GetRightBackOnDemandSession { SessionId = sessionId }), call);
        }

        [HttpPost("/RightBack/OnDemand/{sessionId}/Stop")]
        public IActionResult OnDemandStop(string sessionId)
        {
            var call = HostCall.From(HttpContext);
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Post(new PostRightBackOnDemandStop { SessionId = sessionId }), call);
        }

        [HttpGet("/RightBack/LiveTv/Channels")]
        public IActionResult LiveTvChannels()
        {
            var call = HostCall.From(HttpContext);
            return Write(LiveTv(call).Get(new GetRightBackLiveTvChannels()), call);
        }

        [HttpGet("/RightBack/LiveTv/HardwareAccel")]
        public async Task<IActionResult> HardwareAccel()
        {
            var call = HostCall.From(HttpContext);
            return Write(LiveTv(call).Get(await HostBinder.BindAsync<GetRightBackLiveTvHardwareAccel>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/LiveTv/channels.m3u")]
        public async Task<IActionResult> LiveTvM3u()
        {
            var call = HostCall.From(HttpContext);
            return Write(LiveTv(call).Get(await HostBinder.BindAsync<GetRightBackLiveTvM3u>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/LiveTv/guide.xml")]
        [HttpGet("/RightBack/LiveTv/guide")]
        [HttpGet("/RightBack/LiveTv/guide.xmltv")]
        public IActionResult LiveTvGuide()
        {
            var call = HostCall.From(HttpContext);
            return Write(LiveTv(call).Get(new GetRightBackLiveTvGuide()), call);
        }

        [HttpGet("/RightBack/LiveTv/stream/{channelId}")]
        public async Task<IActionResult> LiveTvStream(string channelId)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackLiveTvStream>(HttpContext).ConfigureAwait(false);
            request.ChannelId = channelId;
            return Write(LiveTv(call).Get(request), call);
        }

        [HttpGet("/RightBack/LiveTv/hls/{channelId}/live.m3u8")]
        public async Task<IActionResult> HlsPlaylist(string channelId)
        {
            return await Hls(channelId, "live.m3u8").ConfigureAwait(false);
        }

        [HttpGet("/RightBack/LiveTv/hls/{channelId}/{segmentFile}")]
        public async Task<IActionResult> HlsSegment(string channelId, string segmentFile)
        {
            return await Hls(channelId, segmentFile).ConfigureAwait(false);
        }

        [HttpPost("/RightBack/LiveTv/hls/{channelId}/role")]
        public async Task<IActionResult> HlsRole(string channelId)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<PostRightBackLiveTvHlsRole>(HttpContext).ConfigureAwait(false);
            request.ChannelId = channelId;
            var svc = new LiveTvHlsService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Post(request), call);
        }

        [HttpPost("/RightBack/LiveTv/hls/{channelId}/release")]
        public async Task<IActionResult> HlsRelease(string channelId)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<PostRightBackLiveTvHlsRelease>(HttpContext).ConfigureAwait(false);
            request.ChannelId = channelId;
            var svc = new LiveTvHlsService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Post(request), call);
        }

        [HttpPost("/RightBack/LiveTv/hls/release")]
        public async Task<IActionResult> HlsReleaseAll()
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<PostRightBackLiveTvHlsReleaseAll>(HttpContext).ConfigureAwait(false);
            var svc = new LiveTvHlsService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Post(request), call);
        }

        [HttpGet("/RightBack/LiveTv/Combined/channels.m3u")]
        public async Task<IActionResult> CombinedM3u()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackCombinedM3u>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/LiveTv/Combined/guide.xmltv")]
        public async Task<IActionResult> CombinedGuide()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackCombinedGuide>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/LiveTv/Combined/Preview")]
        public async Task<IActionResult> CombinedPreview()
        {
            var call = HostCall.From(HttpContext);
            return Write(Combined(call).Get(await HostBinder.BindAsync<GetRightBackCombinedPreview>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/LiveTv/Proxy/Catalog")]
        public IActionResult ProxyCatalog()
        {
            return Write(new M3uProxyService().Get(new GetRightBackM3uProxyCatalog()), null);
        }

        [HttpGet("/RightBack/LiveTv/Proxy/m3u")]
        public async Task<IActionResult> ProxyM3u()
        {
            var call = HostCall.From(HttpContext);
            return Write(new M3uProxyService { Call = call }.Get(await HostBinder.BindAsync<GetRightBackM3uProxyM3u>(HttpContext).ConfigureAwait(false)), call);
        }

        [HttpGet("/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/live.m3u8")]
        public async Task<IActionResult> ProxyHlsPlaylist(string sourceId, string channelNumber)
        {
            return await ProxyHls(sourceId, channelNumber, "live.m3u8").ConfigureAwait(false);
        }

        [HttpGet("/RightBack/LiveTv/Proxy/hls/{sourceId}/{channelNumber}/{segmentFile}")]
        public async Task<IActionResult> ProxyHlsSegment(string sourceId, string channelNumber, string segmentFile)
        {
            return await ProxyHls(sourceId, channelNumber, segmentFile).ConfigureAwait(false);
        }

        [HttpGet("/RightBack/LiveTv/Holidays")]
        public IActionResult Holidays()
        {
            return Write(new HolidayService().Get(new GetRightBackHolidays()), null);
        }

        [HttpGet("/RightBack/Weather/Current")]
        public async Task<IActionResult> Weather()
        {
            return Write(new WeatherService().Get(await HostBinder.BindAsync<GetRightBackWeatherCurrent>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/SetupWizard/Status")]
        public async Task<IActionResult> SetupWizardStatus()
        {
            var svc = new SetupWizardService(_libraryManager, _chapters);
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackSetupWizardStatus>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/SetupWizard/Apply")]
        public async Task<IActionResult> SetupWizardApply()
        {
            var svc = new SetupWizardService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackSetupWizardApply>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpGet("/RightBack/LiveTv/ChannelMatches")]
        public IActionResult ChannelMatches()
        {
            var svc = new ChannelMatchService(_libraryManager, _chapters);
            return Write(svc.Get(new GetRightBackChannelMatches()), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/ChannelMatches/Override")]
        public async Task<IActionResult> ChannelMatchOverride()
        {
            var svc = new ChannelMatchService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackChannelMatchOverride>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/ChannelMatches/Automatic")]
        public async Task<IActionResult> ChannelMatchAutomatic()
        {
            var svc = new ChannelMatchService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackChannelMatchAutomatic>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpGet("/RightBack/LiveTv/EraChannels")]
        public IActionResult EraChannelsPreview()
        {
            var svc = new StationEraService();
            return Write(svc.Get(new GetRightBackEraChannels()), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/EraChannels/Apply")]
        public async Task<IActionResult> EraChannelsApply()
        {
            var svc = new StationEraService();
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackEraChannelsApply>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpGet("/RightBack/HolidayPresets/Preview")]
        public async Task<IActionResult> HolidayPresetsPreview()
        {
            var svc = new HolidayPresetService(_libraryManager, _chapters);
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackHolidayPresetsPreview>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpPost("/RightBack/HolidayPresets/Preview")]
        public async Task<IActionResult> HolidayPresetsPreviewPost()
        {
            var svc = new HolidayPresetService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<GetRightBackHolidayPresetsPreview>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/HolidayPresets/Apply")]
        public async Task<IActionResult> HolidayPresetsApply()
        {
            var svc = new HolidayPresetService(_libraryManager, _chapters);
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackHolidayPresetsApply>(HttpContext).ConfigureAwait(false)), null);
        }

        [HttpGet("/RightBack/ChannelPack/Export")]
        public IActionResult ChannelPackExport()
        {
            var call = HostCall.From(HttpContext);
            var svc = new ChannelPackService { Call = call };
            return Write(svc.Get(new GetRightBackChannelPackExport()), call);
        }

        [HttpGet("/RightBack/LiveTv/FieldStation42/Export")]
        public async Task<IActionResult> Fs42Export()
        {
            var call = HostCall.From(HttpContext);
            var svc = new Fs42Service { Call = call };
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackFs42StationExport>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/Export/FieldStation42")]
        public async Task<IActionResult> ExportBreaks()
        {
            var call = HostCall.From(HttpContext);
            var svc = new ExportAndLineupService(_libraryManager, _chapters) { Call = call };
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackFs42Export>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/LiveTv/CablePresets")]
        public async Task<IActionResult> CablePresets()
        {
            var svc = new CablePresetsService();
            return Write(svc.Get(await HostBinder.BindAsync<GetRightBackCablePresets>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/CablePresets/Apply")]
        public async Task<IActionResult> CablePresetsApply()
        {
            var svc = new CablePresetsService();
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackCablePresetsApply>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/Dayparts/ApplyDefaults")]
        public async Task<IActionResult> DaypartsApply()
        {
            var svc = new CablePresetsService();
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackDaypartsApplyDefaults>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/Holidays/ApplyDefaults")]
        public async Task<IActionResult> HolidaysApply()
        {
            var svc = new HolidayService();
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackHolidaysApplyDefaults>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/ChannelPack/Import")]
        public async Task<IActionResult> ChannelPackImport()
        {
            var call = HostCall.From(HttpContext);
            var svc = new ChannelPackService { Call = call };
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackChannelPackImport>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/FieldStation42/Sync")]
        public async Task<IActionResult> Fs42Sync()
        {
            var call = HostCall.From(HttpContext);
            var svc = new Fs42Service { Call = call };
            return Write(svc.Post(await HostBinder.BindAsync<PostRightBackFs42StationSync>(HttpContext).ConfigureAwait(false)), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/FieldStation42/Push")]
        public async Task<IActionResult> Fs42Push()
        {
            var call = HostCall.From(HttpContext);
            var svc = new Fs42Service { Call = call };
            var result = await svc.Post(await HostBinder.BindAsync<PostRightBackFs42StationPush>(HttpContext).ConfigureAwait(false)).ConfigureAwait(false);
            return Write(result, call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/LiveTv/Proxy/Sources")]
        public IActionResult ProxySources()
        {
            return Write(new M3uProxyService().Get(new GetRightBackM3uProxySources()), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/LiveTv/Proxy/Preview")]
        public async Task<IActionResult> ProxyPreview()
        {
            return Write(new M3uProxyService().Get(await HostBinder.BindAsync<GetRightBackM3uProxyPreview>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/LiveTv/Proxy/Channels")]
        public async Task<IActionResult> ProxyChannels()
        {
            return Write(new M3uProxyService().Get(await HostBinder.BindAsync<GetRightBackM3uProxyChannels>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/Proxy/Channels/DetectLanguage")]
        public async Task<IActionResult> ProxyDetectLanguage()
        {
            return Write(new M3uProxyService().Post(await HostBinder.BindAsync<PostRightBackM3uProxyDetectLanguage>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/LiveTv/Proxy/Channels/Language")]
        public async Task<IActionResult> ProxyChannelLanguage()
        {
            return Write(new M3uProxyService().Post(await HostBinder.BindAsync<PostRightBackM3uProxyChannelLanguage>(HttpContext).ConfigureAwait(false)), null);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpPost("/RightBack/Diagnostics/SelfTest")]
        public IActionResult SelfTest()
        {
            var call = HostCall.From(HttpContext);
            var svc = new DiagnosticsSelfTestService(_libraryManager, _mediaEncoder, _chapters) { Call = call };
            return Write(svc.Post(new PostRightBackDiagnosticsSelfTest()), call);
        }

        [Authorize(Policy = Policies.RequiresElevation)]
        [HttpGet("/RightBack/Diagnostics/BreakAudit")]
        public IActionResult BreakAudit()
        {
            var call = HostCall.From(HttpContext);
            var svc = new DiagnosticsSelfTestService(_libraryManager, _mediaEncoder, _chapters) { Call = call };
            return Write(svc.Get(new GetRightBackDiagnosticsBreakAudit()), call);
        }

        private async Task<IActionResult> OnDemandHls(string sessionId, string segmentFile)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackOnDemandHls>(HttpContext).ConfigureAwait(false);
            request.SessionId = sessionId;
            request.SegmentFile = segmentFile;
            var svc = new OnDemandBroadcastService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Get(request), call);
        }

        private async Task<IActionResult> Hls(string channelId, string segmentFile)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackLiveTvHls>(HttpContext).ConfigureAwait(false);
            request.ChannelId = channelId;
            request.SegmentFile = segmentFile;
            var svc = new LiveTvHlsService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
            return Write(svc.Get(request), call);
        }

        private LiveTvService LiveTv(HostCall call)
        {
            return new LiveTvService(_libraryManager, _chapters, _mediaEncoder) { Call = call };
        }

        private CombinedLiveTvService Combined(HostCall call)
        {
            return new CombinedLiveTvService(_libraryManager, _chapters, _json) { Call = call };
        }

        private async Task<IActionResult> ProxyHls(string sourceId, string channelNumber, string segmentFile)
        {
            var call = HostCall.From(HttpContext);
            var request = await HostBinder.BindAsync<GetRightBackProxyHlsRemux>(HttpContext).ConfigureAwait(false);
            request.SourceId = sourceId;
            request.ChannelNumber = channelNumber;
            request.SegmentFile = segmentFile;
            var svc = new ProxyHlsRemuxService(_mediaEncoder) { Call = call };
            return Write(svc.Get(request), call);
        }

        private IActionResult Write(object result, HostCall call)
        {
            if (result is StreamingHttpResult stream)
            {
                if (call?.Response?.Headers != null)
                {
                    foreach (var header in call.Response.Headers)
                    {
                        stream.Headers[header.Key] = header.Value;
                    }
                }
                return stream;
            }
            if (result is IActionResult action)
            {
                return action;
            }
            // JSON results do not go through StreamingHttpResult, so copy service headers here.
            // /RightBack/LiveTv/Channels sets X-Wbrb-Cache on Call.Response.
            if (call?.Response?.Headers != null)
            {
                foreach (var header in call.Response.Headers)
                {
                    Response.Headers[header.Key] = header.Value;
                }
            }
            var status = call?.Response?.StatusCode ?? 200;
            if (status != 200)
            {
                return StatusCode(status, result);
            }
            return Ok(result);
        }
    }

    /// <summary>Built-in channel logos. Image loaders can fetch these without a token.</summary>
    [ApiController]
    [AllowAnonymous]
    public sealed class RightBackLogoController : ControllerBase
    {
        [HttpGet("/RightBack/Logos/{key}")]
        [HttpGet("/RightBack/Logos/{key}.png")]
        public IActionResult Logo(string key)
        {
            var result = new ChannelLogoService().Get(new GetRightBackChannelLogo { Key = key });
            return result as IActionResult ?? Ok(result);
        }
    }
}
