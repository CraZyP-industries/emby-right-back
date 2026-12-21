define(['loading'], function (loading) {
    'use strict';

    var pluginId = 'b7d484d4-4e2a-45b2-af81-be8376a07cee';

    var fallbackCatalog = [
        { Id: 'pluto', Name: 'Pluto TV', ChannelBand: '5000+', Description: 'Free ad-supported movies, news, sports, and classic TV channels.' },
        { Id: 'plex', Name: 'Plex US', ChannelBand: '6000+', Description: 'Plex Live TV US FAST lineup.' },
        { Id: 'xumo', Name: 'Xumo', ChannelBand: '11000+', Description: '400+ US FAST channels including local news, sports, and classic TV.' },
        { Id: 'tubi', Name: 'Tubi', ChannelBand: '13000+', Description: 'US FAST lineup with local news, sports, and classic TV.', Caveat: 'Stream tokens refresh daily upstream.' },
        { Id: 'tcl', Name: 'TCL TV+', ChannelBand: '15000+', Description: '300+ US FAST channels including classic TV, movies, and Reuters.' },
        { Id: 'localnow', Name: 'Local Now', ChannelBand: '17000+', Description: '500+ channels heavy on US local news.', Caveat: 'Short few-hour upstream guide window.' },
        { Id: 'pbs', Name: 'PBS', ChannelBand: '19000+', Description: 'Free US PBS 1080p HLS streams.', Caveat: 'Shared EPG covers a subset of stations.' },
        { Id: 'lg', Name: 'LG Channels', ChannelBand: '21000+', Description: 'LG webOS US FAST channels.', Caveat: 'Short ~6-hour upstream guide window; shiftAll enabled.' },
        { Id: 'vizio', Name: 'Vizio WatchFree', ChannelBand: '23000+', Description: 'Vizio WatchFree+ US FAST channels.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'stirr', Name: 'STIRR', ChannelBand: '25000+', Description: 'Free US local news and specialty FAST channels.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'firetv', Name: 'Fire TV', ChannelBand: '27000+', Description: 'Free Amazon Fire TV US FAST streams.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'airy', Name: 'AIRY', ChannelBand: '29000+', Description: 'Free US classic TV, comedy, and movie channels.' }
    ];

    function parseEnabledSet(raw) {
        var set = {};
        if (!raw) return set;
        var s = String(raw).trim();
        if (s.indexOf('[') === 0) {
            try {
                var arr = JSON.parse(s);
                if (Array.isArray(arr)) {
                    arr.forEach(function (v) { if (v) set[String(v).trim().toLowerCase()] = true; });
                    return set;
                }
            } catch (e) { }
        }
        s.split(/[,;\s]+/).forEach(function (v) {
            if (v) set[v.trim().toLowerCase()] = true;
        });
        return set;
    }

    function renderCatalog(page, items, enabledRaw) {
        var container = page.querySelector('#catalogSourceList');
        if (!container) return;
        var enabledSet = parseEnabledSet(enabledRaw);
        container.innerHTML = '';
        items.forEach(function (item) {
            var id = (item.Id || item.id || '').toLowerCase();
            var name = item.Name || item.name || id;
            var band = item.ChannelBand || item.channelBand || ((item.Offset || item.offset || 5000) + '+');
            var desc = item.Description || item.description || '';
            var caveat = item.Caveat || item.caveat || '';
            var hasOverride = !!(item.HasCustomOverride || item.hasCustomOverride);
            var checked = !!enabledSet[id];

            var wrap = document.createElement('div');
            wrap.className = 'checkboxContainer checkboxContainer-withDescription';

            var label = document.createElement('label');
            var cb = document.createElement('input');
            cb.type = 'checkbox';
            cb.setAttribute('is', 'emby-checkbox');
            cb.className = 'wbrbCatalogSourceCheckbox';
            cb.setAttribute('data-source-id', id);
            cb.checked = checked;

            var span = document.createElement('span');
            span.textContent = name + ' (' + band + ')' + (hasOverride ? ' [custom JSON override active]' : '');

            label.appendChild(cb);
            label.appendChild(span);
            wrap.appendChild(label);

            var descDiv = document.createElement('div');
            descDiv.className = 'fieldDescription';
            descDiv.textContent = caveat ? (desc + ' Note: ' + caveat) : desc;
            wrap.appendChild(descDiv);

            container.appendChild(wrap);
        });
    }

    function collectCatalogIds(page) {
        var ids = [];
        var boxes = page.querySelectorAll('.wbrbCatalogSourceCheckbox');
        for (var i = 0; i < boxes.length; i++) {
            if (boxes[i].checked) {
                var id = boxes[i].getAttribute('data-source-id');
                if (id) ids.push(id);
            }
        }
        return ids.join(',');
    }

    var cableState = { presets: [], providerId: '' };

    function cableUrl(page) {
        var mode = page.querySelector('#selCableNumberingMode').value || 'digital';
        var provider = page.querySelector('#selCableProvider').value || '';
        var zip = (page.querySelector('#txtDefaultZipCode').value || '').trim();
        var dma = (page.querySelector('#txtDefaultDmaOverride').value || '').trim();
        var q = 'mode=' + encodeURIComponent(mode);
        if (provider) q += '&provider=' + encodeURIComponent(provider);
        if (zip) q += '&zip=' + encodeURIComponent(zip);
        else if (dma) q += '&dma=' + encodeURIComponent(dma);
        return ApiClient.getUrl('RightBack/LiveTv/CablePresets?' + q);
    }

    function renderCableProviders(page, resp) {
        var sel = page.querySelector('#selCableProvider');
        if (!sel) return;
        var list = (resp && (resp.AvailableProviders || resp.availableProviders)) || [];
        var selected = (resp && (resp.SelectedProviderId || resp.selectedProviderId)) || '';
        sel.innerHTML = '';
        list.forEach(function (p) {
            var opt = document.createElement('option');
            opt.value = p.ProviderId || p.providerId;
            var name = p.ProviderName || p.providerName || opt.value;
            opt.textContent = name + ((p.IsDefault || p.isDefault) && list.length > 1 ? ' (default)' : '');
            sel.appendChild(opt);
        });
        if (list.length === 0) {
            var none = document.createElement('option');
            none.value = '';
            none.textContent = 'National Classic Cable';
            sel.appendChild(none);
        }
        sel.value = selected;
        cableState.providerId = selected;
        var info = page.querySelector('#cableProviderInfo');
        if (info) {
            var note = (resp && (resp.SelectedProviderNote || resp.selectedProviderNote)) || '';
            info.textContent = selected ? ('Dial source: ' + note) : '';
        }
    }

    function renderCablePresets(page, resp, preferSuggested) {
        var container = page.querySelector('#cablePresetList');
        if (!container) return;
        container.innerHTML = '';
        renderCableProviders(page, resp);
        cableState.presets = (resp && (resp.Presets || resp.presets)) || [];
        var market = resp && (resp.MarketName || resp.marketName);
        var locals = (resp && (resp.MarketLocalNumbers || resp.marketLocalNumbers)) || [];
        var info = page.querySelector('#cableMarketInfo');
        if (info) {
            info.textContent = market
                ? ('Home market: ' + market + '. Local channels avoided: ' + (locals.length ? locals.join(', ') : 'none') + '.')
                : 'No home market found. Enter a ZIP code or DMA above (Local lineup settings) to make the numbers market-aware.';
        }
        cableState.presets.forEach(function (p) {
            var id = p.Id || p.id;
            var enabled = !!(p.Enabled || p.enabled);
            var current = p.CurrentNumber || p.currentNumber;
            var suggested = p.SuggestedNumber || p.suggestedNumber || '';
            var wrap = document.createElement('div');
            wrap.className = 'checkboxContainer checkboxContainer-withDescription';
            wrap.style.display = 'flex';
            wrap.style.alignItems = 'center';
            wrap.style.gap = '12px';

            var label = document.createElement('label');
            var cb = document.createElement('input');
            cb.type = 'checkbox';
            cb.setAttribute('is', 'emby-checkbox');
            cb.className = 'wbrbCablePresetCheckbox';
            cb.setAttribute('data-preset-id', id);
            cb.checked = enabled;
            var span = document.createElement('span');
            span.textContent = (p.Name || p.name || id);
            label.appendChild(cb);
            label.appendChild(span);
            wrap.appendChild(label);

            var num = document.createElement('input');
            num.type = 'text';
            num.className = 'wbrbCablePresetNumber';
            num.setAttribute('data-preset-id', id);
            num.setAttribute('data-suggested', suggested);
            num.setAttribute('aria-label', 'Channel number for ' + (p.Name || id));
            num.style.width = '5em';
            num.value = (!preferSuggested && enabled && current) ? current : suggested;
            wrap.appendChild(num);

            var desc = document.createElement('div');
            desc.className = 'fieldDescription';
            var note = (p.Note || p.note) ? (' ' + (p.Note || p.note)) : '';
            desc.textContent = (p.Description || p.description || '') + note;
            wrap.appendChild(desc);
            container.appendChild(wrap);
        });
    }

    function loadCablePresets(page, preferSuggested) {
        if (!(ApiClient.getJSON && ApiClient.getUrl)) return;
        ApiClient.getJSON(cableUrl(page)).then(function (resp) {
            renderCablePresets(page, resp, !!preferSuggested);
        }).catch(function () {
            var info = page.querySelector('#cableMarketInfo');
            if (info) info.textContent = 'Could not load the cable presets (admin login required).';
        });
    }

    function applyCablePresets(page) {
        var ids = [];
        var custom = {};
        var boxes = page.querySelectorAll('.wbrbCablePresetCheckbox');
        for (var i = 0; i < boxes.length; i++) {
            var id = boxes[i].getAttribute('data-preset-id');
            if (!boxes[i].checked || !id) continue;
            ids.push(id);
            var input = page.querySelector('.wbrbCablePresetNumber[data-preset-id="' + id + '"]');
            var typed = input ? String(input.value || '').trim() : '';
            if (typed) custom[id] = typed;
        }
        var zip = (page.querySelector('#txtDefaultZipCode').value || '').trim();
        var dma = (page.querySelector('#txtDefaultDmaOverride').value || '').trim();
        var body = {
            Mode: page.querySelector('#selCableNumberingMode').value || 'digital',
            ProviderId: page.querySelector('#selCableProvider').value || '',
            PresetIds: ids,
            CustomNumbers: custom,
            RemoveUnselected: true,
            FallbackToAllWhenEmpty: page.querySelector('#chkCableFallbackToAll').checked
        };
        if (zip) body.Zip = zip;
        else if (dma && !isNaN(parseInt(dma, 10))) body.Dma = parseInt(dma, 10);
        var status = page.querySelector('#cableApplyStatus');
        loading.show();
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/LiveTv/CablePresets/Apply'),
            data: JSON.stringify(body),
            contentType: 'application/json',
            dataType: 'json'
        }).then(function (resp) {
            loading.hide();
            page.querySelector('#txtLiveTvChannelsJson').value = resp.LiveTvChannelsJson || '';
            var msg = 'Saved. Added ' + (resp.AddedIds || []).length + ', updated ' + (resp.UpdatedIds || []).length + ', removed ' + (resp.RemovedIds || []).length + '.';
            if ((resp.Notes || []).length) msg += ' ' + resp.Notes.join(' ');
            if (status) status.textContent = msg;
            loadCablePresets(page);
        }).catch(function () {
            loading.hide();
            if (status) status.textContent = 'Could not apply the cable presets.';
        });
    }

    function load(page, config) {
        page.querySelector('#chkDryRunPreviewOnly').checked = !!config.DryRunPreviewOnly;
        page.querySelector('#chkEnableDebugEndpoints').checked = !!config.EnableDebugEndpoints;
        page.querySelector('#txtFillerLibraryName').value = config.FillerLibraryName || '';
        page.querySelector('#txtSnapshotDirectory').value = config.SnapshotDirectory || '';
        page.querySelector('#txtCommercialCooldownMinutes').value = config.CommercialCooldownMinutes;
        page.querySelector('#txtDefaultBreakSeconds').value = config.DefaultBreakSeconds;
        page.querySelector('#txtMovieBreakIntervalSeconds').value = config.MovieBreakIntervalSeconds;
        page.querySelector('#txtBlackMinDurationSeconds').value = config.BlackMinDurationSeconds;
        page.querySelector('#txtSilenceNoiseDb').value = config.SilenceNoiseDb;
        page.querySelector('#txtMinSpacingSeconds').value = config.MinSpacingSeconds;
        page.querySelector('#txtDefaultZipCode').value = config.DefaultZipCode || '';
        page.querySelector('#txtDefaultDmaOverride').value = config.DefaultDmaOverride || '';
        page.querySelector('#txtZipDmaTablePath').value = config.ZipDmaTablePath || '';
        page.querySelector('#chkEnableOvernightFillerConvert').checked = !!config.EnableOvernightFillerConvert;
        page.querySelector('#chkFillerConvertDryRun').checked = config.FillerConvertDryRun !== false;
        page.querySelector('#chkFillerQuarantineCorruptFiles').checked = !!config.FillerQuarantineCorruptFiles;
        page.querySelector('#txtFillerConvertMaxItemsPerRun').value = config.FillerConvertMaxItemsPerRun;
        page.querySelector('#selFillerConvertProfile').value = config.FillerConvertProfile || 'UniversalMp4';
        page.querySelector('#txtFillerConvertHour').value = config.FillerConvertHour;
        page.querySelector('#txtFillerQuarantineFolder').value = config.FillerQuarantineFolder || '';
        page.querySelector('#txtFfprobePath').value = config.FfprobePath || '';
        page.querySelector('#chkEnableLiveTvChannels').checked = config.EnableLiveTvChannels !== false;
        page.querySelector('#txtLiveTvMaxConcurrentStreams').value = config.LiveTvMaxConcurrentStreams;
        page.querySelector('#txtLiveTvDefaultBreakSeconds').value = config.LiveTvDefaultBreakSeconds;
        page.querySelector('#txtLiveTvChannelsJson').value = config.LiveTvChannelsJson || '';
        page.querySelector('#txtM3uProxySourcesJson').value = config.M3uProxySourcesJson || '';

        page.querySelector('#chkEnablePeriodicStreamHealthCheck').checked = config.EnablePeriodicStreamHealthCheck !== false;
        page.querySelector('#chkAutoHideOfflineStreams').checked = !!config.AutoHideOfflineStreams;
        page.querySelector('#txtStreamHealthCheckIntervalHours').value = config.StreamHealthCheckIntervalHours || 6;
        page.querySelector('#txtStreamHealthFailureThreshold').value = config.StreamHealthFailureThreshold || 2;
        page.querySelector('#txtStreamHealthMaxConcurrency').value = config.StreamHealthMaxConcurrency || 4;
        page.querySelector('#chkEnableCombinedChannelDeduplication').checked = !!config.EnableCombinedChannelDeduplication;

        var base = ApiClient.getUrl ? ApiClient.getUrl('') : '';
        page.querySelector('#lblLiveTvM3u').textContent = base + '/RightBack/LiveTv/channels.m3u';
        page.querySelector('#lblLiveTvGuide').textContent = base + '/RightBack/LiveTv/guide.xmltv';
        page.querySelector('#lblCombinedM3u').textContent = base + '/RightBack/LiveTv/Combined/channels.m3u';
        page.querySelector('#lblCombinedGuide').textContent = base + '/RightBack/LiveTv/Combined/guide.xmltv';
        page.querySelector('#lblClientLineup').textContent = base + '/RightBack/Client/Lineup';
        page.querySelector('#lblClientTopShelf').textContent = base + '/RightBack/Client/TopShelf';
        page.querySelector('#lblClientHealth').textContent = base + '/RightBack/Client/Health';

        renderCatalog(page, fallbackCatalog, config.EnabledCatalogSourceIds || '');
        loadCablePresets(page);
        if (ApiClient.getJSON && ApiClient.getUrl) {
            ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/Proxy/Catalog')).then(function (resp) {
                var list = (resp && (resp.Catalog || resp.catalog)) || null;
                if (Array.isArray(list) && list.length > 0) {
                    renderCatalog(page, list, config.EnabledCatalogSourceIds || '');
                }
            }).catch(function () { /* fallback list already rendered */ });
        }
    }

    function num(page, id, fallback) {
        var v = parseFloat(page.querySelector(id).value);
        return isNaN(v) ? fallback : v;
    }

    return function (view) {
        view.addEventListener('viewshow', function () {
            var page = this;
            loading.show();
            ApiClient.getPluginConfiguration(pluginId).then(function (config) {
                page.rightBackConfig = config;
                load(page, config);
                loading.hide();
            }).catch(function () {
                loading.hide();
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert('Could not load settings.');
                }
            });
        });

        view.querySelector('#selCableNumberingMode').addEventListener('change', function () {
            loadCablePresets(view, true);
        });
        view.querySelector('#selCableProvider').addEventListener('change', function () {
            loadCablePresets(view, true);
        });
        view.querySelector('#txtDefaultZipCode').addEventListener('change', function () {
            view.querySelector('#selCableProvider').value = '';
            loadCablePresets(view, true);
        });
        view.querySelector('#txtDefaultDmaOverride').addEventListener('change', function () {
            view.querySelector('#selCableProvider').value = '';
            loadCablePresets(view, true);
        });
        view.querySelector('#btnApplyCablePresets').addEventListener('click', function () {
            applyCablePresets(view);
        });

        view.querySelector('.rightBackConfigForm').addEventListener('submit', function (e) {
            e.preventDefault();
            var page = view;
            loading.show();
            ApiClient.getPluginConfiguration(pluginId).then(function (config) {
                config.DryRunPreviewOnly = page.querySelector('#chkDryRunPreviewOnly').checked;
                config.EnableDebugEndpoints = page.querySelector('#chkEnableDebugEndpoints').checked;
                config.FillerLibraryName = page.querySelector('#txtFillerLibraryName').value;
                config.SnapshotDirectory = page.querySelector('#txtSnapshotDirectory').value;
                config.CommercialCooldownMinutes = Math.round(num(page, '#txtCommercialCooldownMinutes', config.CommercialCooldownMinutes));
                config.DefaultBreakSeconds = Math.round(num(page, '#txtDefaultBreakSeconds', config.DefaultBreakSeconds));
                config.MovieBreakIntervalSeconds = Math.round(num(page, '#txtMovieBreakIntervalSeconds', config.MovieBreakIntervalSeconds));
                config.BlackMinDurationSeconds = num(page, '#txtBlackMinDurationSeconds', config.BlackMinDurationSeconds);
                config.SilenceNoiseDb = num(page, '#txtSilenceNoiseDb', config.SilenceNoiseDb);
                config.MinSpacingSeconds = num(page, '#txtMinSpacingSeconds', config.MinSpacingSeconds);
                config.DefaultZipCode = page.querySelector('#txtDefaultZipCode').value;
                config.DefaultDmaOverride = page.querySelector('#txtDefaultDmaOverride').value;
                config.ZipDmaTablePath = page.querySelector('#txtZipDmaTablePath').value;
                config.EnableOvernightFillerConvert = page.querySelector('#chkEnableOvernightFillerConvert').checked;
                config.FillerConvertDryRun = page.querySelector('#chkFillerConvertDryRun').checked;
                config.FillerQuarantineCorruptFiles = page.querySelector('#chkFillerQuarantineCorruptFiles').checked;
                config.FillerConvertMaxItemsPerRun = Math.max(0, Math.min(500, Math.round(num(page, '#txtFillerConvertMaxItemsPerRun', config.FillerConvertMaxItemsPerRun))));
                config.FillerConvertProfile = page.querySelector('#selFillerConvertProfile').value || 'UniversalMp4';
                config.FillerConvertHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtFillerConvertHour', config.FillerConvertHour))));
                config.FillerQuarantineFolder = page.querySelector('#txtFillerQuarantineFolder').value;
                config.FfprobePath = page.querySelector('#txtFfprobePath').value;
                config.EnableLiveTvChannels = page.querySelector('#chkEnableLiveTvChannels').checked;
                config.LiveTvMaxConcurrentStreams = Math.max(1, Math.min(8, Math.round(num(page, '#txtLiveTvMaxConcurrentStreams', config.LiveTvMaxConcurrentStreams))));
                config.LiveTvDefaultBreakSeconds = Math.max(15, Math.min(300, Math.round(num(page, '#txtLiveTvDefaultBreakSeconds', config.LiveTvDefaultBreakSeconds))));
                config.LiveTvChannelsJson = page.querySelector('#txtLiveTvChannelsJson').value;
                config.M3uProxySourcesJson = page.querySelector('#txtM3uProxySourcesJson').value;

                config.EnabledCatalogSourceIds = collectCatalogIds(page);
                config.EnablePeriodicStreamHealthCheck = page.querySelector('#chkEnablePeriodicStreamHealthCheck').checked;
                config.AutoHideOfflineStreams = page.querySelector('#chkAutoHideOfflineStreams').checked;
                config.StreamHealthCheckIntervalHours = Math.max(1, Math.min(168, Math.round(num(page, '#txtStreamHealthCheckIntervalHours', config.StreamHealthCheckIntervalHours || 6))));
                config.StreamHealthFailureThreshold = Math.max(1, Math.min(10, Math.round(num(page, '#txtStreamHealthFailureThreshold', config.StreamHealthFailureThreshold || 2))));
                config.StreamHealthMaxConcurrency = Math.max(1, Math.min(16, Math.round(num(page, '#txtStreamHealthMaxConcurrency', config.StreamHealthMaxConcurrency || 4))));
                config.EnableCombinedChannelDeduplication = page.querySelector('#chkEnableCombinedChannelDeduplication').checked;

                return ApiClient.updatePluginConfiguration(pluginId, config);
            }).then(function () {
                loading.hide();
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert('Settings saved.');
                }
            }).catch(function () {
                loading.hide();
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert('Could not save settings.');
                }
            });
            return false;
        });
    };
});
