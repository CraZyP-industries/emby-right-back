define(['loading'], function (loading) {
    'use strict';

    var pluginId = 'b7d484d4-4e2a-45b2-af81-be8376a07cee';

    var fallbackCatalog = [
        { Id: 'pluto', Name: 'Pluto TV', ChannelBand: '5000-14999', Description: 'Free ad-supported movies, news, sports, and classic TV channels.' },
        { Id: 'plex', Name: 'Plex US', ChannelBand: '6000-15999', Description: 'Plex Live TV US FAST lineup.' },
        { Id: 'xumo', Name: 'Xumo', ChannelBand: '11000-20999', Description: '400+ US FAST channels including local news, sports, and classic TV.' },
        { Id: 'tubi', Name: 'Tubi', ChannelBand: '13000-22999', Description: 'US FAST lineup with local news, sports, and classic TV.', Caveat: 'Stream tokens refresh daily upstream.' },
        { Id: 'tcl', Name: 'TCL TV+', ChannelBand: '15000-24999', Description: '300+ US FAST channels including classic TV, movies, and Reuters.' },
        { Id: 'localnow', Name: 'Local Now', ChannelBand: '17000-26999', Description: '500+ channels heavy on US local news.', Caveat: 'Short few-hour upstream guide window.' },
        { Id: 'pbs', Name: 'PBS', ChannelBand: '19000-28999', Description: 'Free US PBS 1080p HLS streams.', Caveat: 'Shared EPG covers a subset of stations.' },
        { Id: 'lg', Name: 'LG Channels', ChannelBand: '21000-30999', Description: 'LG webOS US FAST channels.', Caveat: 'Short ~6-hour upstream guide window; shiftAll enabled.' },
        { Id: 'vizio', Name: 'Vizio WatchFree', ChannelBand: '23000-32999', Description: 'Vizio WatchFree+ US FAST channels.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'stirr', Name: 'STIRR', ChannelBand: '25000-34999', Description: 'Free US local news and specialty FAST channels.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'firetv', Name: 'Fire TV', ChannelBand: '27000-36999', Description: 'Free Amazon Fire TV US FAST streams.', Caveat: 'Shared EPG covers a subset of channels.' },
        { Id: 'airy', Name: 'AIRY', ChannelBand: '29000-38999', Description: 'Free US classic TV, comedy, and movie channels.' }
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
            var band = item.ChannelBand || item.channelBand || ((item.Offset || item.offset || 5000) + '-' + ((item.Offset || item.offset || 5000) + 9999));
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

    function parseOverrideList(raw) {
        if (!raw) return [];
        try {
            var arr = JSON.parse(raw);
            return Array.isArray(arr) ? arr : [];
        } catch (e) {
            return [];
        }
    }

    function writeOverrideList(page, list) {
        var el = page.querySelector('#txtProxyChannelOverridesJson');
        if (el) el.value = JSON.stringify(list || []);
    }

    function upsertOverride(page, sourceId, key, enabled) {
        var list = parseOverrideList(page.querySelector('#txtProxyChannelOverridesJson').value);
        var next = [];
        var found = false;
        for (var i = 0; i < list.length; i++) {
            var item = list[i] || {};
            var itemKey = item.key || item.Key || '';
            if (itemKey === key) {
                found = true;
                next.push({ sourceId: sourceId, key: key, enabled: enabled });
            } else if (itemKey) {
                next.push(item);
            }
        }
        if (!found) {
            next.push({ sourceId: sourceId, key: key, enabled: enabled });
        }
        writeOverrideList(page, next);
    }

    function renderLanguageCounts(page, counts) {
        var el = page.querySelector('#lblProxyLanguageCounts');
        if (!el) return;
        if (!counts) {
            el.textContent = '';
            return;
        }
        var byLang = counts.ByLanguage || counts.byLanguage || {};
        var bySrc = counts.BySource || counts.bySource || {};
        var langParts = [];
        Object.keys(byLang).sort().forEach(function (k) { langParts.push(k + ': ' + byLang[k]); });
        var srcParts = [];
        Object.keys(bySrc).sort().forEach(function (k) { srcParts.push(k + ': ' + bySrc[k]); });
        el.textContent = 'Detected languages: ' + (langParts.join(', ') || 'none')
            + '. Sources: ' + (srcParts.join(', ') || 'none')
            + '. Included ' + (counts.Included || counts.included || 0)
            + ' of ' + (counts.Total || counts.total || 0) + '.';
    }

    function renderProxyLanguageChannels(page, channels) {
        var container = page.querySelector('#proxyLanguageChannelList');
        if (!container) return;
        container.innerHTML = '';
        (channels || []).forEach(function (ch) {
            var key = ch.Key || ch.key || '';
            var sourceId = ch.SourceId || ch.sourceId || '';
            var included = !!(ch.Included || ch.included);
            var row = document.createElement('div');
            row.style.cssText = 'display:flex;align-items:center;gap:8px;margin:4px 0;flex-wrap:wrap;';
            var cb = document.createElement('input');
            cb.type = 'checkbox';
            cb.checked = included;
            cb.addEventListener('change', function () {
                upsertOverride(page, sourceId, key, cb.checked);
            });
            var name = document.createElement('span');
            name.textContent = (ch.Number || ch.number || '') + ' ' + (ch.Name || ch.name || key);
            var pill = document.createElement('span');
            var confidence = ch.LanguageConfidence || ch.languageConfidence || 0;
            pill.textContent = (ch.LanguageLabel || ch.languageLabel || ch.Language || ch.language || 'Unknown')
                + ' · ' + (ch.LanguageSource || ch.languageSource || 'unknown')
                + (confidence ? ' · ' + confidence : '');
            pill.style.cssText = 'font-size:12px;padding:1px 8px;border-radius:10px;background:rgba(127,127,127,.2);';
            var langInput = document.createElement('input');
            langInput.type = 'text';
            langInput.placeholder = 'en, es, fr';
            langInput.value = (ch.Language || ch.language || '') === 'unknown' ? '' : (ch.Language || ch.language || '');
            langInput.style.cssText = 'width:72px;';
            var saveLang = document.createElement('button');
            saveLang.type = 'button';
            saveLang.textContent = 'Save tag';
            saveLang.addEventListener('click', function () {
                setProxyChannelLanguage(page, sourceId, key, (langInput.value || '').trim());
            });
            var clearLang = document.createElement('button');
            clearLang.type = 'button';
            clearLang.textContent = 'Clear tag';
            clearLang.addEventListener('click', function () {
                setProxyChannelLanguage(page, sourceId, key, '');
            });
            row.appendChild(cb);
            row.appendChild(name);
            row.appendChild(pill);
            row.appendChild(langInput);
            row.appendChild(saveLang);
            row.appendChild(clearLang);
            container.appendChild(row);
        });
    }

    function loadProxyLanguageChannels(page) {
        var status = page.querySelector('#lblProxyLanguageCounts');
        if (status) status.textContent = 'Loading proxy channels...';
        if (!ApiClient.getJSON || !ApiClient.getUrl) return;
        ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/Proxy/Channels')).then(function (resp) {
            renderLanguageCounts(page, resp && (resp.LanguageCounts || resp.languageCounts));
            renderProxyLanguageChannels(page, (resp && (resp.Channels || resp.channels)) || []);
        }).catch(function () {
            if (status) status.textContent = 'Could not load proxy channels. Enable a FAST/IPTV source first.';
        });
    }

    function detectAndTagProxyLanguages(page) {
        var status = page.querySelector('#lblProxyLanguageCounts');
        if (status) status.textContent = 'Detecting language tags...';
        if (!ApiClient.ajax || !ApiClient.getUrl) return;
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/LiveTv/Proxy/Channels/DetectLanguage'),
            data: JSON.stringify({}),
            contentType: 'application/json',
            dataType: 'json'
        }).then(function (resp) {
            renderLanguageCounts(page, resp && (resp.LanguageCounts || resp.languageCounts));
            renderProxyLanguageChannels(page, (resp && (resp.Channels || resp.channels)) || []);
            if (status) {
                status.textContent = (status.textContent || '') + ' Tagged ' + ((resp && (resp.Tagged || resp.tagged)) || 0) + ' channels.';
            }
        }).catch(function () {
            if (status) status.textContent = 'Could not detect language tags.';
        });
    }

    function setProxyChannelLanguage(page, sourceId, key, language) {
        if (!ApiClient.ajax || !ApiClient.getUrl) return;
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/LiveTv/Proxy/Channels/Language'),
            data: JSON.stringify({ SourceId: sourceId, Key: key, Language: language }),
            contentType: 'application/json',
            dataType: 'json'
        }).then(function (resp) {
            renderLanguageCounts(page, resp && (resp.LanguageCounts || resp.languageCounts));
            renderProxyLanguageChannels(page, (resp && (resp.Channels || resp.channels)) || []);
        }).catch(function () {
            var status = page.querySelector('#lblProxyLanguageCounts');
            if (status) status.textContent = 'Could not save the channel language tag.';
        });
    }

    var cableState = { presets: [], providerId: '' };

    // The Channels JSON exactly as the server has it saved. The Apply buttons below work on the SAVED channel list
    // on the server and then replace the text box with the result, so any unsaved edit in the box has to be saved
    // first (v1.3.1) or it would be lost.
    var savedChannelsJson = '';

    // Resolves true when the text box matches the server (or was just saved), false when it holds invalid JSON.
    function saveEditedChannelsJson(page) {
        var current = page.querySelector('#txtLiveTvChannelsJson').value || '';
        if (current === savedChannelsJson) return Promise.resolve(true);
        var trimmed = current.trim();
        if (trimmed) {
            try {
                if (!Array.isArray(JSON.parse(trimmed))) return Promise.resolve(false);
            } catch (e) {
                return Promise.resolve(false);
            }
        }
        return ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            config.LiveTvChannelsJson = current;
            return ApiClient.updatePluginConfiguration(pluginId, config);
        }).then(function () {
            savedChannelsJson = current;
            return true;
        });
    }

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
            var dp = p.Dayparts || p.dayparts || [];
            var dpText = dp.length ? (' Dayparts: ' + dp.join(' | ') + '.') : '';
            desc.textContent = (p.Description || p.description || '') + note + dpText;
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
        if (!syncDaypartEditor(page, true)) {
            if (status) status.textContent = 'Fix the daypart JSON first (see the message under the daypart editor).';
            return;
        }
        loading.show();
        saveEditedChannelsJson(page).then(function (ok) {
            if (!ok) {
                throw new Error('channels-json-invalid');
            }
            return ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/LiveTv/CablePresets/Apply'),
                data: JSON.stringify(body),
                contentType: 'application/json',
                dataType: 'json'
            });
        }).then(function (resp) {
            loading.hide();
            savedChannelsJson = resp.LiveTvChannelsJson || '';
            page.querySelector('#txtLiveTvChannelsJson').value = savedChannelsJson;
            renderDaypartEditor(page);
            var msg = 'Saved. Added ' + (resp.AddedIds || []).length + ', updated ' + (resp.UpdatedIds || []).length + ', removed ' + (resp.RemovedIds || []).length + '.';
            if ((resp.Notes || []).length) msg += ' ' + resp.Notes.join(' ');
            if (status) status.textContent = msg;
            loadCablePresets(page);
        }).catch(function (err) {
            loading.hide();
            if (status) {
                status.textContent = (err && err.message === 'channels-json-invalid')
                    ? 'The Channels JSON above is not valid JSON, so nothing was applied. Fix it first.'
                    : 'Could not apply the cable presets.';
            }
        });
    }


    function previewEraChannels(page, dryRun) {
        var status = page.querySelector('#eraChannelStatus');
        if (!(ApiClient.ajax && ApiClient.getUrl)) return;
        loading.show();
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/LiveTv/EraChannels/Apply'),
            data: JSON.stringify({ DryRun: !!dryRun }),
            contentType: 'application/json',
            dataType: 'json'
        }).then(function (resp) {
            loading.hide();
            var preview = resp.Preview || {};
            var channels = preview.Channels || preview.channels || [];
            var names = channels.map(function (c) { return (c.Number || c.number) + ' ' + (c.Name || c.name); });
            var msg = dryRun
                ? (names.length ? ('Would add: ' + names.join(', ') + '.') : 'No missing old-branding or streaming channels.')
                : ('Added ' + (resp.ChannelsAdded || 0) + ' channel(s).');
            if (preview.RenameTo || preview.renameTo) {
                msg += ' Channel 9 can be renamed to ' + (preview.RenameTo || preview.renameTo) + '.';
            }
            var notes = preview.Notes || preview.notes || [];
            if (notes.length) msg += ' ' + notes.join(' ');
            if (!dryRun && resp.LiveTvChannelsJson) {
                savedChannelsJson = resp.LiveTvChannelsJson;
                page.querySelector('#txtLiveTvChannelsJson').value = savedChannelsJson;
            }
            var migration = page.rightBackMigrationNotes || '';
            if (migration) msg += ' ' + migration;
            if (status) status.textContent = msg;
        }).catch(function () {
            loading.hide();
            if (status) status.textContent = 'Could not load the old-branding channel offer (admin login required).';
        });
    }

    function loadHiddenChannels(page) {
        var list = page.querySelector('#hiddenChannelList');
        if (!(ApiClient.getJSON && ApiClient.getUrl) || !list) return;
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/Channels')).then(function (resp) {
            loading.hide();
            list.innerHTML = '';
            var rows = Array.isArray(resp) ? resp : ((resp && (resp.Channels || resp.channels)) || []);
            var empty = rows.filter(function (row) {
                var reason = row.AvailabilityReason || row.availabilityReason;
                var enabled = row.Enabled;
                if (enabled === undefined) enabled = row.enabled;
                return enabled !== false && !!reason && reason !== 'manually disabled';
            });
            if (!empty.length) {
                list.textContent = 'No enabled channel is empty.';
                return;
            }
            empty.forEach(function (row) {
                var line = document.createElement('div');
                var number = row.Number || row.number || '';
                var name = row.Name || row.name || '';
                var reason = row.AvailabilityReason || row.availabilityReason || 'no fitting programming';
                var live = row.EffectivelyEnabled;
                if (live === undefined) live = row.effectivelyEnabled;
                line.textContent = number + ' ' + name + ' — ' + reason + (live === false ? ' (hidden)' : ' (stand-by screen)');
                list.appendChild(line);
            });
        }).catch(function () {
            loading.hide();
            list.textContent = 'Could not load hidden channels.';
        });
    }

    function loadChannelMatches(page) {
        var list = page.querySelector('#channelMatchList');
        if (!(ApiClient.getJSON && ApiClient.getUrl) || !list) return;
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/ChannelMatches')).then(function (resp) {
            loading.hide();
            renderChannelMatches(page, resp);
        }).catch(function () {
            loading.hide();
            list.textContent = 'Could not load channel matches.';
        });
    }

    function renderChannelMatches(page, resp) {
        var list = page.querySelector('#channelMatchList');
        if (!list) return;
        list.innerHTML = '';
        var rows = (resp && (resp.Matches || resp.matches)) || [];
        if (!rows.length) {
            list.textContent = 'No library titles to match.';
            return;
        }
        rows.forEach(function (row) {
            var line = document.createElement('div');
            var title = row.Title || row.title || '';
            var channel = row.ChannelName || row.channelName || (row.NeedsChannel || row.needsChannel ? 'Needs a channel' : '');
            var reason = row.Reason || row.reason || '';
            var confidence = row.Confidence || row.confidence || '';
            line.textContent = title + ' — ' + channel + ' — ' + reason + ' (' + confidence + ') ';
            var key = row.Key || row.key;
            var change = document.createElement('button');
            change.type = 'button';
            change.textContent = 'Change';
            change.addEventListener('click', function () {
                var channelId = window.prompt('Channel id for ' + title, row.ChannelId || row.channelId || '');
                if (!channelId) return;
                ApiClient.ajax({
                    type: 'POST',
                    url: ApiClient.getUrl('RightBack/LiveTv/ChannelMatches/Override'),
                    data: JSON.stringify({ Key: key, ChannelId: channelId, Title: title }),
                    contentType: 'application/json',
                    dataType: 'json'
                }).then(function (next) { renderChannelMatches(page, next); });
            });
            line.appendChild(change);
            if (row.OwnerChoice || row.ownerChoice) {
                var auto = document.createElement('button');
                auto.type = 'button';
                auto.textContent = 'Return to automatic';
                auto.addEventListener('click', function () {
                    ApiClient.ajax({
                        type: 'POST',
                        url: ApiClient.getUrl('RightBack/LiveTv/ChannelMatches/Automatic'),
                        data: JSON.stringify({ Key: key }),
                        contentType: 'application/json',
                        dataType: 'json'
                    }).then(function (next) { renderChannelMatches(page, next); });
                });
                line.appendChild(auto);
            }
            list.appendChild(line);
        });
    }

    // ---- v1.3: bumpers / idents toggles and daypart schedule editor ----

    var DAYPART_DAY_NAMES = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];

    function describeDaypart(d) {
        if (!d) return '';
        var days = (d.daysOfWeek && d.daysOfWeek.length) ? d.daysOfWeek.map(function (x) {
            var name = String(x);
            // Full day names shorten to three letters; "weekdays" / "weekend" stay as written.
            return DAYPART_DAY_NAMES.indexOf(name.charAt(0).toUpperCase() + name.substring(1).toLowerCase()) >= 0 ? name.substring(0, 3) : name;
        }).join('/') : 'Every day';
        function hh(n) { n = parseInt(n, 10); if (isNaN(n)) return '??'; n = n % 24; return (n < 10 ? '0' : '') + n; }
        var text = (d.name || 'Block') + ': ' + days + ' ' + hh(d.startHour) + ':00-' + hh(d.endHour) + ':00';
        var extra = [];
        if (d.includeGenres && d.includeGenres.length) extra.push(d.includeGenres.join(', '));
        if (d.contentType) extra.push(d.contentType);
        if (d.decade) extra.push(d.decade);
        return extra.length ? text + ' (' + extra.join('; ') + ')' : text;
    }

    function validateDaypart(d) {
        if (!d || typeof d !== 'object') return 'each daypart must be an object';
        var s = parseInt(d.startHour, 10), e = parseInt(d.endHour, 10);
        if (isNaN(s) || s < 0 || s > 23) return 'startHour must be 0-23';
        if (isNaN(e) || e < 1 || e > 24) return 'endHour must be 1-24';
        if (s === e) return 'startHour and endHour cannot be the same';
        if (d.daysOfWeek && !Array.isArray(d.daysOfWeek)) return 'daysOfWeek must be a list such as ["Saturday","Sunday"]';
        if (d.marathonBlockSize !== undefined && d.marathonBlockSize !== null && (isNaN(parseInt(d.marathonBlockSize, 10)) || parseInt(d.marathonBlockSize, 10) < 1 || parseInt(d.marathonBlockSize, 10) > 6)) return 'marathonBlockSize must be 1-6';
        return null;
    }

    function parseChannelsJson(page) {
        var raw = (page.querySelector('#txtLiveTvChannelsJson').value || '').trim();
        if (!raw) return { blank: true, list: [] };
        try {
            var list = JSON.parse(raw);
            return Array.isArray(list) ? { list: list } : { error: true, list: [] };
        } catch (e) {
            return { error: true, list: [] };
        }
    }

    // v1.6 helpers: comma / line separated text <-> list
    function listToText(arr, sep) {
        return Array.isArray(arr) ? arr.filter(function (x) { return typeof x === 'string' && x.trim(); }).join(sep || ', ') : '';
    }

    function textToList(text, splitter) {
        return String(text || '').split(splitter).map(function (x) { return x.trim(); }).filter(function (x) { return x; });
    }

    function addTextField(parent, tag, cls, label, value, flex, rows) {
        var w = document.createElement('div');
        w.style.flex = flex || '1 1 260px';
        var el = document.createElement(tag === 'textarea' ? 'textarea' : 'input');
        if (tag === 'textarea') {
            el.rows = rows || 3;
            el.setAttribute('is', 'emby-textarea');
        } else {
            el.type = 'text';
            el.setAttribute('is', 'emby-input');
        }
        el.className = cls;
        el.setAttribute('label', label);
        el.value = value || '';
        w.appendChild(el);
        parent.appendChild(w);
        return el;
    }

    // Key in the Channels JSON, class prefix of the two boxes, label.
    var FILLER_POOLS = [['commercials', 'wbrbChPoolCommercials', 'Commercial'], ['bumpers', 'wbrbChPoolBumpers', 'Bumper'], ['idents', 'wbrbChPoolIdents', 'Ident']];

    function readFillerPools(wrap) {
        var pools = {};
        FILLER_POOLS.forEach(function (p) {
            var source = {};
            var tags = textToList(wrap.querySelector('.' + p[1] + 'Tags').value, /[,;\n]+/);
            var collections = textToList(wrap.querySelector('.' + p[1] + 'Collections').value, /[,;\n]+/);
            if (tags.length) source.tags = tags;
            if (collections.length) source.collections = collections;
            if (tags.length || collections.length) pools[p[0]] = source;
        });
        return Object.keys(pools).length ? pools : null;
    }

    function renderDaypartEditor(page) {
        var box = page.querySelector('#daypartChannelList');
        if (!box) return;
        box.innerHTML = '';
        var parsed = parseChannelsJson(page);
        if (parsed.blank) {
            box.textContent = 'No channels are saved yet (the defaults 101 and 102 are in use). Add or apply channels first, then set their bumpers and dayparts here.';
            return;
        }
        if (parsed.error) {
            box.textContent = 'The Channels JSON above is not valid JSON, so the daypart editor is off until it is fixed.';
            return;
        }
        parsed.list.forEach(function (c) {
            if (!c || !c.id) return;
            var wrap = document.createElement('div');
            wrap.className = 'wbrbDaypartChannel';
            wrap.setAttribute('data-channel-id', c.id);
            wrap.style.margin = '0 0 18px 0';

            var title = document.createElement('div');
            title.style.fontWeight = 'bold';
            title.textContent = (c.number ? c.number + '  ' : '') + (c.name || c.id) + (c.tier ? '  (' + c.tier + ')' : '');
            wrap.appendChild(title);

            [['Bumpers', 'wbrbChBumpers', c.enableBumpers !== false, 'We\u2019ll be right back / Now back to our show bumpers around breaks'],
             ['Idents', 'wbrbChIdents', c.enableIdents !== false, 'Station ident between programs']].forEach(function (t) {
                var row = document.createElement('div');
                row.className = 'checkboxContainer checkboxContainer-withDescription';
                var label = document.createElement('label');
                var cb = document.createElement('input');
                cb.type = 'checkbox';
                cb.setAttribute('is', 'emby-checkbox');
                cb.className = t[1];
                cb.checked = t[2];
                var span = document.createElement('span');
                span.textContent = t[0] + ' on';
                label.appendChild(cb);
                label.appendChild(span);
                row.appendChild(label);
                var desc = document.createElement('div');
                desc.className = 'fieldDescription';
                desc.textContent = t[3] + '. Used only when your Filler library has matching clips.';
                row.appendChild(desc);
                wrap.appendChild(row);
            });

            // v1.4: on-screen channel bug / watermark quick editor (preserves all other channel fields).
            var bug = (c.bug && typeof c.bug === 'object') ? c.bug : {};
            var bugBox = document.createElement('div');
            bugBox.className = 'wbrbBugEditor';
            bugBox.style.margin = '6px 0 10px 0';
            bugBox.style.padding = '8px 10px';
            bugBox.style.borderLeft = '3px solid rgba(255,255,255,0.2)';

            var bugToggleRow = document.createElement('div');
            bugToggleRow.className = 'checkboxContainer';
            var bugToggleLabel = document.createElement('label');
            var bugCb = document.createElement('input');
            bugCb.type = 'checkbox';
            bugCb.setAttribute('is', 'emby-checkbox');
            bugCb.className = 'wbrbChBugEnabled';
            bugCb.checked = !!bug.enabled;
            var bugSpan = document.createElement('span');
            bugSpan.textContent = 'On-screen channel bug / watermark';
            bugToggleLabel.appendChild(bugCb);
            bugToggleLabel.appendChild(bugSpan);
            bugToggleRow.appendChild(bugToggleLabel);
            bugBox.appendChild(bugToggleRow);

            var bugFields = document.createElement('div');
            bugFields.style.display = 'flex';
            bugFields.style.flexWrap = 'wrap';
            bugFields.style.gap = '10px';
            bugFields.style.alignItems = 'flex-end';

            var pathWrap = document.createElement('div');
            pathWrap.style.flex = '2 1 240px';
            var pathInput = document.createElement('input');
            pathInput.type = 'text';
            pathInput.setAttribute('is', 'emby-input');
            pathInput.className = 'wbrbChBugImagePath';
            pathInput.setAttribute('label', 'Bug PNG/WebP path (on Emby server)');
            pathInput.placeholder = '/fieldstation42/bugs/' + c.id + '.png';
            pathInput.value = bug.imagePath || '';
            pathWrap.appendChild(pathInput);
            bugFields.appendChild(pathWrap);

            var cornerWrap = document.createElement('div');
            cornerWrap.style.flex = '1 1 130px';
            var cornerSel = document.createElement('select');
            cornerSel.setAttribute('is', 'emby-select');
            cornerSel.className = 'wbrbChBugCorner';
            cornerSel.setAttribute('label', 'Corner');
            [['BottomRight', 'Bottom Right'], ['TopRight', 'Top Right'], ['TopLeft', 'Top Left'], ['BottomLeft', 'Bottom Left']].forEach(function (optInfo) {
                var o = document.createElement('option');
                o.value = optInfo[0];
                o.textContent = optInfo[1];
                cornerSel.appendChild(o);
            });
            cornerSel.value = bug.corner || 'BottomRight';
            cornerWrap.appendChild(cornerSel);
            bugFields.appendChild(cornerWrap);

            var opWrap = document.createElement('div');
            opWrap.style.flex = '0 1 95px';
            var opInput = document.createElement('input');
            opInput.type = 'number';
            opInput.step = '0.05';
            opInput.min = '0.1';
            opInput.max = '1.0';
            opInput.setAttribute('is', 'emby-input');
            opInput.className = 'wbrbChBugOpacity';
            opInput.setAttribute('label', 'Opacity');
            opInput.value = (typeof bug.opacity === 'number' && !isNaN(bug.opacity)) ? bug.opacity : 0.7;
            opWrap.appendChild(opInput);
            bugFields.appendChild(opWrap);

            var hideWrap = document.createElement('div');
            hideWrap.style.flex = '0 1 115px';
            var hideInput = document.createElement('input');
            hideInput.type = 'number';
            hideInput.min = '0';
            hideInput.setAttribute('is', 'emby-input');
            hideInput.className = 'wbrbChBugHideAfter';
            hideInput.setAttribute('label', 'Hide after (s, 0=never)');
            hideInput.value = (typeof bug.hideAfterSeconds === 'number' && !isNaN(bug.hideAfterSeconds)) ? bug.hideAfterSeconds : 0;
            hideWrap.appendChild(hideInput);
            bugFields.appendChild(hideWrap);

            bugBox.appendChild(bugFields);

            var hideBreakRow = document.createElement('div');
            hideBreakRow.className = 'checkboxContainer';
            hideBreakRow.style.marginTop = '4px';
            var hideBreakLabel = document.createElement('label');
            var hideBreakCb = document.createElement('input');
            hideBreakCb.type = 'checkbox';
            hideBreakCb.setAttribute('is', 'emby-checkbox');
            hideBreakCb.className = 'wbrbChBugHideDuringBreaks';
            hideBreakCb.checked = bug.hideDuringBreaks !== false;
            var hideBreakSpan = document.createElement('span');
            hideBreakSpan.textContent = 'Hide bug during commercial breaks, bumpers & idents';
            hideBreakLabel.appendChild(hideBreakCb);
            hideBreakLabel.appendChild(hideBreakSpan);
            hideBreakRow.appendChild(hideBreakLabel);
            bugBox.appendChild(hideBreakRow);

            wrap.appendChild(bugBox);

            // v1.5: per-channel programming overrides. Blank = use the global default from the Marathons / Pacing section.
            var prog = document.createElement('div');
            prog.className = 'wbrbProgrammingRow';
            prog.style.margin = '6px 0';
            var progTitle = document.createElement('div');
            progTitle.className = 'fieldDescription';
            progTitle.textContent = 'Programming (blank = use the global default):';
            prog.appendChild(progTitle);
            var progFields = document.createElement('div');
            progFields.style.display = 'flex';
            progFields.style.flexWrap = 'wrap';
            progFields.style.gap = '12px';
            progFields.style.alignItems = 'flex-end';
            [['Marathon size (1-6)', 'wbrbChMarathon', c.marathonBlockSize, 1, 6],
             ['Filler cooldown (clips)', 'wbrbChCooldown', c.fillerCooldownCount, 0, 50],
             ['Unscanned break every (min, 0=off)', 'wbrbChFallback', c.unscannedFallbackBreakIntervalMinutes, 0, 30]].forEach(function (f) {
                var w = document.createElement('div');
                w.style.flex = '0 1 190px';
                var inp = document.createElement('input');
                inp.type = 'number';
                inp.min = String(f[3]);
                inp.max = String(f[4]);
                inp.setAttribute('is', 'emby-input');
                inp.className = f[1];
                inp.setAttribute('label', f[0]);
                inp.value = (typeof f[2] === 'number' && !isNaN(f[2])) ? f[2] : '';
                w.appendChild(inp);
                progFields.appendChild(w);
            });
            var alignWrap = document.createElement('div');
            alignWrap.style.flex = '0 1 190px';
            var alignSel = document.createElement('select');
            alignSel.setAttribute('is', 'emby-select');
            alignSel.className = 'wbrbChClockAlign';
            alignSel.setAttribute('label', 'Clock-aligned pacing');
            [['', 'Global default'], ['0', 'Off'], ['30', ':00 / :30'], ['15', 'Every 15 min'], ['60', 'Hourly']].forEach(function (o) {
                var opt = document.createElement('option');
                opt.value = o[0];
                opt.textContent = o[1];
                alignSel.appendChild(opt);
            });
            alignSel.value = (typeof c.clockAlignMinutes === 'number') ? String(c.clockAlignMinutes) : '';
            alignWrap.appendChild(alignSel);
            progFields.appendChild(alignWrap);
            prog.appendChild(progFields);
            var holRow = document.createElement('div');
            holRow.className = 'checkboxContainer';
            holRow.style.marginTop = '4px';
            var holLabel = document.createElement('label');
            var holCb = document.createElement('input');
            holCb.type = 'checkbox';
            holCb.setAttribute('is', 'emby-checkbox');
            holCb.className = 'wbrbChHolidays';
            holCb.checked = c.useHolidayOverrides !== false;
            var holSpan = document.createElement('span');
            holSpan.textContent = 'Follow holiday / seasonal overrides' + (Array.isArray(c.holidayOverrides) && c.holidayOverrides.length ? ' (' + c.holidayOverrides.length + ' channel rule(s) in the Channels JSON)' : '');
            holLabel.appendChild(holCb);
            holLabel.appendChild(holSpan);
            holRow.appendChild(holLabel);
            prog.appendChild(holRow);
            wrap.appendChild(prog);

            // v1.6: collection / playlist sources, channel logo and the multi-clip sign-off sequence.
            var src = document.createElement('div');
            src.className = 'wbrbSourcesRow';
            src.style.margin = '6px 0';
            var srcTitle = document.createElement('div');
            srcTitle.className = 'fieldDescription';
            srcTitle.textContent = 'Sources & sign-off (v1.6). Blank = the whole library, and the single sign-off clip from v1.3:';
            src.appendChild(srcTitle);
            var srcFields = document.createElement('div');
            srcFields.style.display = 'flex';
            srcFields.style.flexWrap = 'wrap';
            srcFields.style.gap = '12px';
            addTextField(srcFields, 'input', 'wbrbChCollections', 'Emby Collections (comma separated, e.g. 90s Nicktoons)', listToText(c.collectionNames));
            addTextField(srcFields, 'input', 'wbrbChPlaylists', 'Emby Playlists (comma separated)', listToText(c.playlistNames));
            addTextField(srcFields, 'input', 'wbrbChSourceIds', 'Collection / Playlist ids (optional, comma separated)', listToText(c.sourceCollectionIds), '1 1 200px');
            addTextField(srcFields, 'input', 'wbrbChLogoUrl', 'Channel logo for the guide (http(s) URL or /path on this server)', c.logoUrl || '', '1 1 260px');
            addTextField(srcFields, 'input', 'wbrbChGroupTitle', 'M3U group for IPTV apps (blank = automatic)', c.groupTitle || '', '1 1 200px');
            src.appendChild(srcFields);
            var soBox = document.createElement('div');
            soBox.style.marginTop = '4px';
            addTextField(soBox, 'textarea', 'wbrbChSignOffSeq', 'Sign-off sequence, one step per line (needs a sign-off window). Example: station-id, anthem, color-bars. The last step loops until sign-on.', listToText(c.signOffSequence, '\n'), '1 1 100%', 3);
            src.appendChild(soBox);
            wrap.appendChild(src);

            var pools = document.createElement('div');
            pools.className = 'wbrbFillerPoolsRow';
            pools.style.margin = '6px 0';
            var poolsTitle = document.createElement('div');
            poolsTitle.className = 'fieldDescription';
            poolsTitle.textContent = 'Filler pools: pick this channel\'s filler by Emby tag or collection. Blank, or no usable clips = the normal Filler library.';
            pools.appendChild(poolsTitle);
            FILLER_POOLS.forEach(function (p) {
                var source = (c.fillerPools || {})[p[0]] || {};
                var row = document.createElement('div');
                row.style.display = 'flex';
                row.style.flexWrap = 'wrap';
                row.style.gap = '12px';
                addTextField(row, 'input', p[1] + 'Tags', p[2] + ' tags (comma separated)', listToText(source.tags));
                addTextField(row, 'input', p[1] + 'Collections', p[2] + ' Collections (comma separated)', listToText(source.collections));
                pools.appendChild(row);
            });
            wrap.appendChild(pools);

            var summary = document.createElement('div');
            summary.className = 'fieldDescription wbrbDaypartSummary';
            var dps = Array.isArray(c.dayparts) ? c.dayparts : [];
            summary.textContent = dps.length ? ('Daypart schedule: ' + dps.map(describeDaypart).join(' | ')) : 'No dayparts: this channel plays its normal programming all day.';
            wrap.appendChild(summary);

            var ta = document.createElement('textarea');
            ta.setAttribute('is', 'emby-textarea');
            ta.className = 'wbrbChDayparts';
            ta.rows = dps.length ? Math.min(12, 3 + dps.length * 2) : 2;
            ta.setAttribute('label', 'Dayparts JSON for ' + (c.name || c.id) + ' (blank or [] = none)');
            ta.value = dps.length ? JSON.stringify(dps, null, 1) : '';
            wrap.appendChild(ta);
            box.appendChild(wrap);
        });
    }

    // Copies the editor (toggles + dayparts JSON) into the Channels JSON box. Returns false when a daypart list is invalid.
    function syncDaypartEditor(page, quiet) {
        var status = page.querySelector('#daypartStatus');
        var wraps = page.querySelectorAll('.wbrbDaypartChannel');
        if (!wraps.length) return true;
        var parsed = parseChannelsJson(page);
        if (parsed.error || parsed.blank) return true;
        var byId = {};
        parsed.list.forEach(function (c) { if (c && c.id) byId[c.id] = c; });
        var changed = 0;
        for (var i = 0; i < wraps.length; i++) {
            var id = wraps[i].getAttribute('data-channel-id');
            var c = byId[id];
            if (!c) continue;
            var bumpers = wraps[i].querySelector('.wbrbChBumpers').checked;
            var idents = wraps[i].querySelector('.wbrbChIdents').checked;
            var text = (wraps[i].querySelector('.wbrbChDayparts').value || '').trim();
            var dps = [];
            if (text) {
                try {
                    dps = JSON.parse(text);
                } catch (e) {
                    if (status) status.textContent = 'Dayparts for ' + (c.name || id) + ' are not valid JSON. Fix them, then try again.';
                    return false;
                }
                if (!Array.isArray(dps)) {
                    if (status) status.textContent = 'Dayparts for ' + (c.name || id) + ' must be a list: [ { ... }, { ... } ].';
                    return false;
                }
                for (var k = 0; k < dps.length; k++) {
                    // Hours typed as "9" or "21" would not load as whole numbers on the server, so store real numbers.
                    if (dps[k] && typeof dps[k] === 'object') {
                        if (typeof dps[k].startHour === 'string' && !isNaN(parseInt(dps[k].startHour, 10))) dps[k].startHour = parseInt(dps[k].startHour, 10);
                        if (typeof dps[k].endHour === 'string' && !isNaN(parseInt(dps[k].endHour, 10))) dps[k].endHour = parseInt(dps[k].endHour, 10);
                    }
                    var problem = validateDaypart(dps[k]);
                    if (problem) {
                        if (status) status.textContent = 'Dayparts for ' + (c.name || id) + ', block ' + (k + 1) + ': ' + problem + '.';
                        return false;
                    }
                }
            }
            var bugEnabledEl = wraps[i].querySelector('.wbrbChBugEnabled');
            var bugPathEl = wraps[i].querySelector('.wbrbChBugImagePath');
            var bugCornerEl = wraps[i].querySelector('.wbrbChBugCorner');
            var bugOpacityEl = wraps[i].querySelector('.wbrbChBugOpacity');
            var bugHideAfterEl = wraps[i].querySelector('.wbrbChBugHideAfter');
            var bugHideBreakEl = wraps[i].querySelector('.wbrbChBugHideDuringBreaks');
            var nextBug = null;
            if (bugEnabledEl && bugPathEl) {
                var bEnabled = !!bugEnabledEl.checked;
                var bPath = (bugPathEl.value || '').trim();
                var prevBug = (c.bug && typeof c.bug === 'object') ? c.bug : null;
                if (bEnabled || bPath || prevBug) {
                    var bOp = parseFloat(bugOpacityEl ? bugOpacityEl.value : '0.7');
                    if (isNaN(bOp)) bOp = 0.7;
                    bOp = Math.max(0.1, Math.min(1.0, bOp));
                    var bHide = parseInt(bugHideAfterEl ? bugHideAfterEl.value : '0', 10);
                    if (isNaN(bHide) || bHide < 0) bHide = 0;
                    nextBug = {
                        enabled: bEnabled,
                        imagePath: bPath,
                        corner: (bugCornerEl && bugCornerEl.value) ? bugCornerEl.value : 'BottomRight',
                        opacity: bOp,
                        widthPercent: (prevBug && typeof prevBug.widthPercent === 'number') ? prevBug.widthPercent : 10,
                        marginPx: (prevBug && typeof prevBug.marginPx === 'number') ? prevBug.marginPx : 24,
                        hideAfterSeconds: bHide,
                        hideDuringBreaks: bugHideBreakEl ? !!bugHideBreakEl.checked : true
                    };
                    if (!bEnabled && !bPath) {
                        nextBug = null;
                    }
                }
            }

            // v1.5: per-channel programming overrides (blank = global default).
            var progBefore = JSON.stringify([c.marathonBlockSize, c.fillerCooldownCount, c.unscannedFallbackBreakIntervalMinutes, c.clockAlignMinutes, c.useHolidayOverrides]);
            [['.wbrbChMarathon', 'marathonBlockSize', 1, 6], ['.wbrbChCooldown', 'fillerCooldownCount', 0, 50], ['.wbrbChFallback', 'unscannedFallbackBreakIntervalMinutes', 0, 30]].forEach(function (f) {
                var el = wraps[i].querySelector(f[0]);
                if (!el) return;
                var raw = (el.value || '').trim();
                var n = parseInt(raw, 10);
                if (raw === '' || isNaN(n)) { delete c[f[1]]; return; }
                c[f[1]] = Math.max(f[2], Math.min(f[3], n));
            });
            var alignEl = wraps[i].querySelector('.wbrbChClockAlign');
            if (alignEl) {
                if (alignEl.value === '') delete c.clockAlignMinutes; else c.clockAlignMinutes = parseInt(alignEl.value, 10);
            }
            var holEl = wraps[i].querySelector('.wbrbChHolidays');
            if (holEl) {
                if (holEl.checked) delete c.useHolidayOverrides; else c.useHolidayOverrides = false;
            }
            var progAfter = JSON.stringify([c.marathonBlockSize, c.fillerCooldownCount, c.unscannedFallbackBreakIntervalMinutes, c.clockAlignMinutes, c.useHolidayOverrides]);
            // v1.6: sources, logo and sign-off sequence.
            var srcBefore = JSON.stringify([c.collectionNames, c.playlistNames, c.sourceCollectionIds, c.signOffSequence, c.logoUrl, c.groupTitle]);
            [['.wbrbChCollections', 'collectionNames'], ['.wbrbChPlaylists', 'playlistNames'], ['.wbrbChSourceIds', 'sourceCollectionIds']].forEach(function (f) {
                var el = wraps[i].querySelector(f[0]);
                if (!el) return;
                var list = textToList(el.value, /[,;\n]+/);
                if (list.length) c[f[1]] = list; else delete c[f[1]];
            });
            var logoEl = wraps[i].querySelector('.wbrbChLogoUrl');
            if (logoEl) {
                var logo = (logoEl.value || '').trim();
                if (logo) c.logoUrl = logo; else delete c.logoUrl;
            }
            var groupEl = wraps[i].querySelector('.wbrbChGroupTitle');
            if (groupEl) {
                var group = (groupEl.value || '').trim();
                if (group) c.groupTitle = group; else delete c.groupTitle;
            }
            var soEl = wraps[i].querySelector('.wbrbChSignOffSeq');
            if (soEl) {
                var steps = textToList(soEl.value, /[\n;]+|->/);
                if (steps.length) c.signOffSequence = steps; else delete c.signOffSequence;
            }
            var srcAfter = JSON.stringify([c.collectionNames, c.playlistNames, c.sourceCollectionIds, c.signOffSequence, c.logoUrl, c.groupTitle]);
            var poolsBefore = JSON.stringify(c.fillerPools || null);
            var nextPools = readFillerPools(wraps[i]);
            if (nextPools) c.fillerPools = nextPools; else delete c.fillerPools;
            var progChanged = progBefore !== progAfter || srcBefore !== srcAfter || poolsBefore !== JSON.stringify(nextPools);
            if (progChanged || (c.enableBumpers !== false) !== bumpers || (c.enableIdents !== false) !== idents ||
                JSON.stringify(c.dayparts || []) !== JSON.stringify(dps) ||
                JSON.stringify(c.bug || null) !== JSON.stringify(nextBug)) {
                changed++;
            }
            c.enableBumpers = bumpers;
            c.enableIdents = idents;
            if (dps.length) c.dayparts = dps; else delete c.dayparts;
            if (nextBug) c.bug = nextBug; else delete c.bug;
        }
        if (changed > 0) {
            page.querySelector('#txtLiveTvChannelsJson').value = JSON.stringify(parsed.list);
        }
        if (status && !quiet) {
            status.textContent = changed > 0 ? ('Updated ' + changed + ' channel(s) in the Channels JSON. Press Save to keep the changes.') : 'No changes.';
        }
        return true;
    }

    function addDefaultDayparts(page, overwrite) {
        var status = page.querySelector('#daypartStatus');
        if (!syncDaypartEditor(page, true)) return;
        loading.show();
        saveEditedChannelsJson(page).then(function (ok) {
            if (!ok) {
                throw new Error('channels-json-invalid');
            }
            return ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/LiveTv/Dayparts/ApplyDefaults'),
                data: JSON.stringify({ Overwrite: !!overwrite }),
                contentType: 'application/json',
                dataType: 'json'
            });
        }).then(function (resp) {
            loading.hide();
            var ids = resp.ChangedIds || resp.changedIds || [];
            var json = resp.LiveTvChannelsJson || resp.liveTvChannelsJson;
            if (json) {
                savedChannelsJson = json;
                page.querySelector('#txtLiveTvChannelsJson').value = json;
            }
            renderDaypartEditor(page);
            if (status) status.textContent = ids.length ? ('Saved. Added classic dayparts to ' + ids.length + ' channel(s): ' + ids.join(', ') + '.') : 'Nothing to add: every local and cable channel that has a default already has dayparts.';
        }).catch(function (err) {
            loading.hide();
            if (status) {
                status.textContent = (err && err.message === 'channels-json-invalid')
                    ? 'The Channels JSON above is not valid JSON, so nothing was changed. Fix it first.'
                    : 'Could not add the default dayparts (admin login required).';
            }
        });
    }


    // v1.5: holiday / seasonal overrides. Like the Channels JSON, the box can hold unsaved edits, so they are saved to the server
    // before the presets are applied (the server merges the presets into what it has saved, then the box shows the result).
    var savedHolidayJson = '';

    function holidayJsonValid(text) {
        var trimmed = (text || '').trim();
        if (!trimmed) return true;
        try {
            return Array.isArray(JSON.parse(trimmed));
        } catch (e) {
            return false;
        }
    }

    function saveEditedHolidayJson(page) {
        var current = page.querySelector('#txtHolidayOverridesJson').value || '';
        if (current === savedHolidayJson) return Promise.resolve(true);
        if (!holidayJsonValid(current)) return Promise.resolve(false);
        return ApiClient.getPluginConfiguration(pluginId).then(function (config) {
            config.HolidayOverridesJson = current;
            return ApiClient.updatePluginConfiguration(pluginId, config);
        }).then(function () {
            savedHolidayJson = current;
            return true;
        });
    }

    function loadHolidayStatus(page) {
        var el = page.querySelector('#holidayActiveNow');
        if (!el || !ApiClient.getJSON) return;
        ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/Holidays')).then(function (resp) {
            var chans = (resp.Channels || resp.channels || []);
            var on = chans.filter(function (c) { return c.ActiveHoliday || c.activeHoliday; });
            var tz = resp.TimeZoneId || resp.timeZoneId || '';
            var date = resp.LocalDate || resp.localDate || '';
            el.textContent = on.length
                ? ('On now (' + date + ' ' + tz + '): ' + on.map(function (c) { return (c.Name || c.name) + ' = ' + (c.ActiveHoliday || c.activeHoliday); }).join('; '))
                : ('No holiday override is on today (' + date + ' ' + tz + ').');
        }).catch(function () {
            el.textContent = '';
        });
    }

    function applyHolidayPresets(page) {
        var status = page.querySelector('#holidayStatus');
        if (!syncDaypartEditor(page, true)) {
            if (status) status.textContent = 'Fix the daypart JSON first, then try again.';
            return;
        }
        if (!holidayJsonValid(page.querySelector('#txtHolidayOverridesJson').value)) {
            if (status) status.textContent = 'The holiday overrides JSON above is not a valid list, so nothing was changed. Fix it first.';
            return;
        }
        loading.show();
        saveEditedChannelsJson(page).then(function (ok) {
            if (!ok) {
                throw new Error('channels-json-invalid');
            }
            return saveEditedHolidayJson(page);
        }).then(function () {
            return ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/LiveTv/Holidays/ApplyDefaults'),
                data: JSON.stringify({ Overwrite: false }),
                contentType: 'application/json',
                dataType: 'json'
            });
        }).then(function (resp) {
            loading.hide();
            var names = resp.ChangedNames || resp.changedNames || [];
            var json = resp.HolidayOverridesJson || resp.holidayOverridesJson;
            if (json) {
                savedHolidayJson = json;
                page.querySelector('#txtHolidayOverridesJson').value = json;
            }
            if (status) status.textContent = names.length ? ('Saved. Added ' + names.length + ' classic holiday rule(s): ' + names.join(', ') + '.') : 'Nothing to add: all five classic holiday rules are already in the list.';
            loadHolidayStatus(page);
        }).catch(function (err) {
            loading.hide();
            if (status) {
                status.textContent = (err && err.message === 'channels-json-invalid')
                    ? 'The Channels JSON above is not valid JSON, so nothing was changed. Fix it first.'
                    : 'Could not apply the holiday presets (admin login required).';
            }
        });
    }

    // ---- v1.6: FieldStation42 export / sync ----

    function readFs42Fields(page, config) {
        config.Fs42ConfDirectory = (page.querySelector('#txtFs42ConfDirectory').value || '').trim();
        config.Fs42ContentRoot = (page.querySelector('#txtFs42ContentRoot').value || '').trim() || 'content';
        config.Fs42CommercialDir = (page.querySelector('#txtFs42CommercialDir').value || '').trim() || 'commercials';
        config.Fs42BumpDir = (page.querySelector('#txtFs42BumpDir').value || '').trim() || 'bumps';
        config.Fs42SignOffVideo = (page.querySelector('#txtFs42SignOffVideo').value || '').trim();
        config.Fs42OffAirVideo = (page.querySelector('#txtFs42OffAirVideo').value || '').trim();
        config.Fs42ScheduleIncrement = page.querySelector('#selFs42ScheduleIncrement').value === '60' ? 60 : 30;
        config.Fs42ApiBaseUrl = (page.querySelector('#txtFs42ApiBaseUrl').value || '').trim();
        config.Fs42ApiKey = (page.querySelector('#txtFs42ApiKey').value || '').trim();
    }

    // Saves the typed FS42 settings (and any edited Channels JSON) so the server builds the preview from what is on screen.
    function saveForFs42(page) {
        if (!syncDaypartEditor(page, true)) return Promise.reject(new Error('dayparts-invalid'));
        return saveEditedChannelsJson(page).then(function (ok) {
            if (!ok) throw new Error('channels-json-invalid');
            return ApiClient.getPluginConfiguration(pluginId);
        }).then(function (config) {
            readFs42Fields(page, config);
            return ApiClient.updatePluginConfiguration(pluginId, config);
        });
    }

    function fs42Error(err) {
        if (err && err.message === 'channels-json-invalid') return 'The Channels JSON above is not valid JSON, so nothing was done. Fix it first.';
        if (err && err.message === 'dayparts-invalid') return 'Fix the daypart / channel edits above first (see the message there).';
        return 'That did not work (admin login is needed for Sync).';
    }

    function previewFs42Streaming(page) {
        var status = page.querySelector('#fs42Status');
        var box = page.querySelector('#txtFs42Preview');
        loading.show();
        saveForFs42(page).then(function () {
            return ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/FieldStation42/Export', { Mode: 'streaming', Profile: 'crt' }));
        }).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            var stations = resp.stations || [];
            status.textContent = 'Streaming preview ready: ' + stations.length + ' FS42 streaming station(s) pointing at WBRB HLS CRT feeds.';
        }).catch(function (err) {
            loading.hide();
            status.textContent = fs42Error(err);
        });
    }

    function pushFs42Api(page, dryRun) {
        var status = page.querySelector('#fs42Status');
        var box = page.querySelector('#txtFs42Preview');
        if (!dryRun && window.confirm && !window.confirm('Push streaming station configs to FieldStation42 Station API?')) return;
        loading.show();
        saveForFs42(page).then(function () {
            return ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/FieldStation42/Push'),
                data: JSON.stringify({ DryRun: dryRun, Mode: 'streaming', Profile: 'crt' }),
                contentType: 'application/json',
                dataType: 'json'
            });
        }).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            if (!resp.success) {
                status.textContent = 'Station API push failed: ' + (resp.error || 'see details below.');
            } else if (dryRun) {
                status.textContent = 'Dry run: ' + (resp.planned || 0) + ' station(s) planned for ' + (resp.baseUrl || '') + ' (API key configured: ' + (resp.apiKeyConfigured ? 'yes' : 'no') + ').';
            } else {
                status.textContent = 'Pushed to FieldStation42: ' + (resp.created || 0) + ' created, ' + (resp.updated || 0) + ' updated, ' + (resp.failed || 0) + ' failed.';
            }
        }).catch(function (err) {
            loading.hide();
            status.textContent = fs42Error(err);
        });
    }

    function exportChannelPack(page) {
        var status = page.querySelector('#channelPackStatus');
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/ChannelPack/Export')).then(function (pack) {
            loading.hide();
            var json = JSON.stringify(pack, null, 2);
            var blob = new Blob([json], { type: 'application/json' });
            var url = URL.createObjectURL(blob);
            var a = document.createElement('a');
            a.href = url;
            a.download = 'wbrb-channel-pack.json';
            document.body.appendChild(a);
            a.click();
            document.body.removeChild(a);
            URL.revokeObjectURL(url);
            status.textContent = 'Exported ' + ((pack.channels || []).length) + ' channel(s) and ' + ((pack.holidayPresets || []).length) + ' holiday preset(s) (no secrets included).';
        }).catch(function () {
            loading.hide();
            status.textContent = 'Could not export Channel Pack.';
        });
    }

    function importChannelPack(page, dryRun) {
        var status = page.querySelector('#channelPackStatus');
        var raw = (page.querySelector('#txtChannelPackImportJson').value || '').trim();
        var mode = page.querySelector('#selChannelPackMode').value || 'merge';
        if (!raw) {
            status.textContent = 'Paste a Channel Pack JSON document first.';
            return;
        }
        if (!dryRun && window.confirm && !window.confirm('Apply this Channel Pack import (' + mode + ' mode)?')) return;
        loading.show();
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/ChannelPack/Import'),
            data: JSON.stringify({ Mode: mode, DryRun: dryRun, PackJson: raw }),
            contentType: 'application/json',
            dataType: 'json'
        }).then(function (resp) {
            loading.hide();
            if (!resp.success) {
                status.textContent = 'Import failed: ' + (resp.error || 'invalid channel pack.');
                return;
            }
            var warns = resp.warnings || [];
            var prefix = dryRun ? 'Preview (dry run, ' + resp.mode + '): ' : 'Imported (' + resp.mode + '): ';
            status.textContent = prefix + (resp.added || 0) + ' added, ' + (resp.updated || 0) + ' updated, ' + (resp.skipped || 0) + ' skipped (total ' + (resp.channelsTotal || 0) + ' channels, ' + (resp.holidaysTotal || 0) + ' holidays)' + (warns.length ? '. Warnings: ' + warns.join(' | ') : '.');
            if (!dryRun) {
                ApiClient.getPluginConfiguration(pluginId).then(function (cfg) {
                    page.rightBackConfig = cfg;
                    load(page, cfg);
                });
            }
        }).catch(function () {
            loading.hide();
            status.textContent = 'Channel Pack import failed (admin login required and valid schemaVersion 1 JSON).';
        });
    }

    function diagnosticsDisabledMessage() {
        return 'Turn on Enable debug diagnostics and crash reports, then Save, before previewing or downloading.';
    }

    function previewDiagnostics(page) {
        var status = page.querySelector('#diagnosticsStatus');
        var box = page.querySelector('#txtDiagnosticsPreview');
        if (!ApiClient.getJSON || !ApiClient.getUrl) {
            status.textContent = 'Emby API client is not available.';
            return;
        }
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/Diagnostics/Preview')).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            page.rightBackDiagnosticsIssueUrl = (resp && (resp.githubIssueUrl || resp.GithubIssueUrl)) || '';
            status.textContent = 'Preview ready. Review the redacted JSON before downloading or opening a GitHub issue. Nothing was sent.';
        }).catch(function () {
            loading.hide();
            status.textContent = diagnosticsDisabledMessage();
        });
    }

    function downloadDiagnostics(page) {
        var status = page.querySelector('#diagnosticsStatus');
        if (!ApiClient.getUrl) {
            status.textContent = 'Emby API client is not available.';
            return;
        }
        var url = ApiClient.getUrl('RightBack/Diagnostics/Download');
        var link = document.createElement('a');
        link.href = url;
        link.download = 'wbrb-diagnostics.json';
        document.body.appendChild(link);
        link.click();
        document.body.removeChild(link);
        status.textContent = 'Download started. The file is the same redacted JSON as Preview. Nothing was sent to GitHub.';
    }

    function openDiagnosticsGitHub(page) {
        var status = page.querySelector('#diagnosticsStatus');
        var box = page.querySelector('#txtDiagnosticsPreview');
        function openUrl(url) {
            if (!url) {
                status.textContent = 'Preview the redacted report first, then open the GitHub bug report.';
                return;
            }
            window.open(url, '_blank', 'noopener');
            status.textContent = 'Opened a pre-filled GitHub issue. Attach the downloaded JSON bundle. Nothing was submitted automatically.';
        }
        if (page.rightBackDiagnosticsIssueUrl) {
            openUrl(page.rightBackDiagnosticsIssueUrl);
            return;
        }
        if (!ApiClient.getJSON || !ApiClient.getUrl) {
            status.textContent = 'Emby API client is not available.';
            return;
        }
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/Diagnostics/Preview')).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            page.rightBackDiagnosticsIssueUrl = (resp && (resp.githubIssueUrl || resp.GithubIssueUrl)) || '';
            openUrl(page.rightBackDiagnosticsIssueUrl);
        }).catch(function () {
            loading.hide();
            status.textContent = diagnosticsDisabledMessage();
        });
    }

    function clearDiagnostics(page) {
        var status = page.querySelector('#diagnosticsStatus');
        if (!ApiClient.ajax || !ApiClient.getUrl) {
            status.textContent = 'Emby API client is not available.';
            return;
        }
        loading.show();
        ApiClient.ajax({
            type: 'POST',
            url: ApiClient.getUrl('RightBack/Diagnostics/Clear')
        }).then(function () {
            loading.hide();
            page.querySelector('#txtDiagnosticsPreview').value = '';
            page.rightBackDiagnosticsIssueUrl = '';
            status.textContent = 'Captured crashes cleared.';
        }).catch(function () {
            loading.hide();
            status.textContent = diagnosticsDisabledMessage();
        });
    }

    function runBreakAudit(page) {
        var status = page.querySelector('#breakAuditStatus');
        var box = page.querySelector('#txtBreakAuditResult');
        loading.show();
        ApiClient.getJSON(ApiClient.getUrl('RightBack/Diagnostics/BreakAudit')).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            status.textContent = 'Audited ' + (resp.channelsAudited || 0) + ' channel(s): ' + (resp.healthyChannels || 0) + ' healthy, ' + (resp.channelsWithWarnings || 0) + ' with warnings (' + (resp.totalFindings || 0) + ' finding(s)).';
        }).catch(function () {
            loading.hide();
            status.textContent = 'Could not run break-pacing audit (admin login required).';
        });
    }

    function previewFs42(page) {
        var status = page.querySelector('#fs42Status');
        var box = page.querySelector('#txtFs42Preview');
        loading.show();
        saveForFs42(page).then(function () {
            return ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/FieldStation42/Export'));
        }).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            var stations = resp.stations || [];
            var warns = resp.warnings || [];
            status.textContent = 'Preview ready: ' + stations.length + ' station file(s)' + (warns.length ? ', ' + warns.length + ' note(s): ' + warns.join(' | ') : '') + '. Nothing was written. Copy a station\u2019s "config" into confs/<fileName>, or use the download link below.';
            var link = page.querySelector('#lnkFs42Download');
            if (link) link.textContent = ApiClient.getUrl('RightBack/LiveTv/FieldStation42/Export', { File: stations.length ? stations[0].fileName : 'channel.json' }).replace(/[?&]api_key=[^&]*/, '');
        }).catch(function (err) {
            loading.hide();
            status.textContent = fs42Error(err);
        });
    }

    function syncFs42(page, dryRun) {
        var status = page.querySelector('#fs42Status');
        var box = page.querySelector('#txtFs42Preview');
        if (!dryRun && window.confirm && !window.confirm('Write the station config files into the FieldStation42 confs folder? Files that WBRB did not make are skipped.')) return;
        loading.show();
        saveForFs42(page).then(function () {
            return ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/LiveTv/FieldStation42/Sync'),
                data: JSON.stringify({ DryRun: dryRun }),
                contentType: 'application/json',
                dataType: 'json'
            });
        }).then(function (resp) {
            loading.hide();
            box.value = JSON.stringify(resp, null, 2);
            var errs = resp.Errors || resp.errors || [];
            var written = resp.Written !== undefined ? resp.Written : resp.written;
            status.textContent = errs.length ? ('Sync stopped: ' + errs.join(' | ')) : (dryRun ? 'Dry run only: nothing was written. The list shows what would be created or updated.' : ('Done. ' + written + ' file(s) written.'));
        }).catch(function (err) {
            loading.hide();
            status.textContent = fs42Error(err);
        });
    }

    function load(page, config) {
        page.rightBackMigrationNotes = config.LetteredChannelNumberMigrationNotes || '';
        var eraStatus = page.querySelector('#eraChannelStatus');
        if (eraStatus && page.rightBackMigrationNotes) {
            eraStatus.textContent = page.rightBackMigrationNotes;
        }
        page.querySelector('#txtFs42ConfDirectory').value = config.Fs42ConfDirectory || '';
        page.querySelector('#txtFs42ContentRoot').value = config.Fs42ContentRoot || 'content';
        page.querySelector('#txtFs42CommercialDir').value = config.Fs42CommercialDir || 'commercials';
        page.querySelector('#txtFs42BumpDir').value = config.Fs42BumpDir || 'bumps';
        page.querySelector('#txtFs42SignOffVideo').value = config.Fs42SignOffVideo || '';
        page.querySelector('#txtFs42OffAirVideo').value = config.Fs42OffAirVideo || '';
        page.querySelector('#selFs42ScheduleIncrement').value = String(config.Fs42ScheduleIncrement === 60 ? 60 : 30);
        page.querySelector('#txtFs42ApiBaseUrl').value = config.Fs42ApiBaseUrl || '';
        page.querySelector('#txtFs42ApiKey').value = config.Fs42ApiKey || '';
        page.querySelector('#chkDryRunPreviewOnly').checked = !!config.DryRunPreviewOnly;
        page.querySelector('#chkEnableDebugEndpoints').checked = !!config.EnableDebugEndpoints;
        page.querySelector('#chkEnableDiagnosticsReporting').checked = !!config.EnableDiagnosticsReporting;
        page.querySelector('#chkDiagnosticsIncludeZipRegion').checked = !!config.DiagnosticsIncludeZipRegion;
        page.querySelector('#txtDiagnosticsMaxCrashEntries').value = config.DiagnosticsMaxCrashEntries !== undefined ? config.DiagnosticsMaxCrashEntries : 25;
        page.querySelector('#txtFillerLibraryName').value = config.FillerLibraryName || '';
        page.querySelector('#txtMaxClipSeconds').value = config.MaxClipSeconds !== undefined ? config.MaxClipSeconds : 120;
        page.querySelector('#chkEnableFillerStagingScan').checked = !!config.EnableFillerStagingScan;
        page.querySelector('#chkFillerStagingDryRun').checked = config.FillerStagingDryRun !== false;
        page.querySelector('#txtFillerStagingInboxPath').value = config.FillerStagingInboxPath || '';
        page.querySelector('#txtFillerStagingSettleSeconds').value = config.FillerStagingSettleSeconds !== undefined ? config.FillerStagingSettleSeconds : 15;
        page.querySelector('#chkFillerStagingAllowCopyFromReadOnly').checked = !!config.FillerStagingAllowCopyFromReadOnly;
        page.querySelector('#txtFillerStagingReadOnlyRoots').value = config.FillerStagingReadOnlyRoots !== undefined ? config.FillerStagingReadOnlyRoots : '/fieldstation42';
        page.querySelector('#txtSnapshotDirectory').value = config.SnapshotDirectory || '';
        page.querySelector('#chkEnableBreakMarkSharing').checked = !!config.EnableBreakMarkSharing;
        page.querySelector('#txtBreakMarkShareDirectory').value = config.BreakMarkShareDirectory || '';
        page.querySelector('#txtBreakMarkLibraryRoot').value = config.BreakMarkLibraryRoot || '';
        page.querySelector('#txtCommercialCooldownMinutes').value = config.CommercialCooldownMinutes;
        page.querySelector('#txtDefaultBreakSeconds').value = config.DefaultBreakSeconds;
        page.querySelector('#txtMovieFirstActSeconds').value = config.MovieFirstActSeconds;
        page.querySelector('#txtMovieBreakIntervalSeconds').value = config.MovieBreakIntervalSeconds;
        page.querySelector('#txtMovieLateActIntervalSeconds').value = config.MovieLateActIntervalSeconds;
        page.querySelector('#txtMovieLateActWindowSeconds').value = config.MovieLateActWindowSeconds;
        page.querySelector('#txtBlackMinDurationSeconds').value = config.BlackMinDurationSeconds;
        page.querySelector('#txtSilenceNoiseDb').value = config.SilenceNoiseDb;
        page.querySelector('#txtMinSpacingSeconds').value = config.MinSpacingSeconds;
        page.querySelector('#txtDefaultZipCode').value = config.DefaultZipCode || '';
        page.querySelector('#txtDefaultDmaOverride').value = config.DefaultDmaOverride || '';
        page.querySelector('#txtZipDmaTablePath').value = config.ZipDmaTablePath || '';
        page.querySelector('#chkEnableOvernightFillerConvert').checked = !!config.EnableOvernightFillerConvert;
        page.querySelector('#chkFillerConvertDryRun').checked = config.FillerConvertDryRun !== false;
        page.querySelector('#chkEnableLibraryOptimizerTask').checked = !!config.EnableLibraryOptimizerTask;
        page.querySelector('#txtLibraryOptimizerLibraries').value = Array.isArray(config.LibraryOptimizerLibraries) ? config.LibraryOptimizerLibraries.join(', ') : '';
        page.querySelector('#chkLibraryOptimizerEnableConvert').checked = !!config.LibraryOptimizerEnableConvert;
        page.querySelector('#chkLibraryOptimizerDryRun').checked = config.LibraryOptimizerDryRun !== false;
        page.querySelector('#txtLibraryOptimizerMaxItemsPerNight').value = config.LibraryOptimizerMaxItemsPerNight !== undefined ? config.LibraryOptimizerMaxItemsPerNight : 5;
        page.querySelector('#selLibraryOptimizerVideoCodec').value = config.LibraryOptimizerVideoCodec || 'hevc';
        page.querySelector('#selLibraryOptimizerAudioCodec').value = config.LibraryOptimizerAudioCodec || 'aac';
        page.querySelector('#txtLibraryOptimizerBackupRetentionDays').value = config.LibraryOptimizerBackupRetentionDays !== undefined ? config.LibraryOptimizerBackupRetentionDays : 7;
        page.querySelector('#txtLibraryOptimizerHour').value = config.LibraryOptimizerHour !== undefined ? config.LibraryOptimizerHour : 3;
        page.querySelector('#chkEnableBakedBarsTask').checked = !!config.EnableBakedBarsTask;
        page.querySelector('#chkBakedBarsEnableCrop').checked = !!config.BakedBarsEnableCrop;
        page.querySelector('#chkBakedBarsOnlyVisible').checked = !!config.BakedBarsOnlyVisible;
        page.querySelector('#chkBakedBarsDryRun').checked = config.BakedBarsDryRun !== false;
        page.querySelector('#txtBakedBarsLibraries').value = Array.isArray(config.BakedBarsLibraries) ? config.BakedBarsLibraries.join(', ') : '';
        page.querySelector('#selBakedBarsVideoCodec').value = config.BakedBarsVideoCodec || 'auto';
        page.querySelector('#txtBakedBarsMaxScansPerNight').value = config.BakedBarsMaxScansPerNight !== undefined ? config.BakedBarsMaxScansPerNight : 200;
        page.querySelector('#txtBakedBarsMaxCropsPerNight').value = config.BakedBarsMaxCropsPerNight !== undefined ? config.BakedBarsMaxCropsPerNight : 3;
        page.querySelector('#txtBakedBarsMinBarPercent').value = config.BakedBarsMinBarPercent !== undefined ? config.BakedBarsMinBarPercent : 2.5;
        page.querySelector('#txtBakedBarsCrf').value = config.BakedBarsCrf !== undefined ? config.BakedBarsCrf : 18;
        page.querySelector('#txtBakedBarsHour').value = config.BakedBarsHour !== undefined ? config.BakedBarsHour : 2;
        page.querySelector('#txtBakedBarsStopHour').value = config.BakedBarsStopHour !== undefined ? config.BakedBarsStopHour : 7;
        page.querySelector('#chkFillerQuarantineCorruptFiles').checked = !!config.FillerQuarantineCorruptFiles;
        page.querySelector('#txtFillerConvertMaxItemsPerRun').value = config.FillerConvertMaxItemsPerRun;
        page.querySelector('#chkFillerConvertUseHardwareAccel').checked = config.FillerConvertUseHardwareAccel !== false;
        page.querySelector('#chkEnableFillerLoudnessNormalization').checked = config.EnableFillerLoudnessNormalization !== false;
        page.querySelector('#selFillerLevelingMode').value = config.FillerLevelingMode || 'cap';
        page.querySelector('#txtFillerMaxJumpDb').value = config.FillerMaxJumpDb !== undefined ? config.FillerMaxJumpDb : 6;
        page.querySelector('#txtFillerTargetLufs').value = config.FillerTargetLufs !== undefined ? config.FillerTargetLufs : -16;
        page.querySelector('#txtFillerVolumeDb').value = config.FillerVolumeDb !== undefined ? config.FillerVolumeDb : -2;
        page.querySelector('#chkFillerConvertNormalizeAudio').checked = config.FillerConvertNormalizeAudio !== false;
        page.querySelector('#chkLiveTvEnableHardwareDecode').checked = config.LiveTvEnableHardwareDecode !== false;
        page.querySelector('#chkEnableLiveTvBroadcastOverlays').checked = !!config.EnableLiveTvBroadcastOverlays;
        page.querySelector('#chkEnableNowNextLowerThird').checked = !!config.EnableNowNextLowerThird;
        page.querySelector('#txtNowNextOverlaySeconds').value = config.NowNextOverlaySeconds !== undefined ? config.NowNextOverlaySeconds : 8;
        page.querySelector('#chkEnableWeatherTickerOverlay').checked = !!config.EnableWeatherTickerOverlay;
        page.querySelector('#txtWeatherTickerOverlaySeconds').value = config.WeatherTickerOverlaySeconds !== undefined ? config.WeatherTickerOverlaySeconds : 12;
        page.querySelector('#chkEnableGpuOverlayCompositing').checked = !!config.EnableGpuOverlayCompositing;
        page.querySelector('#selLiveTvOverlayGpuBackend').value = config.LiveTvOverlayGpuBackend || 'Auto';
        page.querySelector('#selHdCrtResolutionMode').value = config.HdCrtResolutionMode || '1080i';
        page.querySelector('#chkEnableLocalWeather').checked = !!config.EnableLocalWeather;
        page.querySelector('#txtWeatherRefreshMinutes').value = config.WeatherRefreshMinutes !== undefined ? config.WeatherRefreshMinutes : 30;
        page.querySelector('#chkEnableWeatherChannel').checked = !!config.EnableWeatherChannel;
        page.querySelector('#txtWeatherChannelNumber').value = config.WeatherChannelNumber || '36';
        page.querySelector('#chkEnableWeatherBumpers').checked = !!config.EnableWeatherBumpers;
                page.querySelector('#selOsdTheme').value = config.OsdTheme || '90s-cable';
                page.querySelector('#selWeatherThemeMode').value = config.WeatherThemeMode || 'auto';
        page.querySelector('#chkEnableTvGuideChannel').checked = !!config.EnableTvGuideChannel;
        page.querySelector('#txtTvGuideChannelNumber').value = config.TvGuideChannelNumber || '99';
        page.querySelector('#txtTvGuideChannelName').value = config.TvGuideChannelName || 'TV Guide';
        page.querySelector('#chkEnableClosedCaptions608').checked = !!config.EnableClosedCaptions608;
        page.querySelector('#wizZipCode').value = config.DefaultZipCode || '';
        page.querySelector('#wizFillerLibraryName').value = config.FillerLibraryName || 'Filler';
        page.querySelector('#wizOvernightScanHour').value = config.OvernightScanHour !== undefined ? config.OvernightScanHour : 3;
        page.querySelector('#wizDisplayProfile').value = config.SetupWizardDisplayProfile || 'modern-hd';
        page.querySelector('#wizEnableTvGuide').checked = config.EnableTvGuideChannel !== false;
        page.querySelector('#wizEnableLocalWeather').checked = !!config.EnableLocalWeather;
        if (page.querySelector('#wizEnglishOnly')) page.querySelector('#wizEnglishOnly').checked = !!config.ProxyLanguageEnglishOnly;
        if (page.querySelector('#wizAllowedLanguages')) page.querySelector('#wizAllowedLanguages').value = config.ProxyLanguageAllowedLanguages || '';
        if (page.querySelector('#wizIncludeUnknown')) page.querySelector('#wizIncludeUnknown').checked = config.ProxyLanguageIncludeUnknown !== false;
        if (page.querySelector('#wizAutoTagLanguages')) page.querySelector('#wizAutoTagLanguages').checked = config.ProxyLanguageAutoTagUntagged !== false;
        if (config.HasCompletedSetupWizard) {
            page.querySelector('#setupWizardBannerText').textContent = 'Setup wizard completed. You can re-run it anytime to update your lineup or display profile.';
            page.querySelector('#btnOpenSetupWizard span').textContent = 'Re-run Setup Wizard';
        }
        page.querySelector('#chkHdCrtAvoidUpscalingSd').checked = config.HdCrtAvoidUpscalingSd === true;
        page.querySelector('#selFillerConvertProfile').value = config.FillerConvertProfile || 'UniversalMp4';
        page.querySelector('#txtFillerConvertHour').value = config.FillerConvertHour;
        page.querySelector('#txtFillerQuarantineFolder').value = config.FillerQuarantineFolder || '';
        page.querySelector('#chkEnableFillerCardCheck').checked = !!config.EnableFillerCardCheck;
        page.querySelector('#chkEnableFillerPromoTagging').checked = !!config.EnableFillerPromoTagging;
        page.querySelector('#chkEnableFillerLoudnessScan').checked = !!config.EnableFillerLoudnessScan;
        page.querySelector('#txtFillerJobsMaxClipsPerNight').value = config.FillerJobsMaxClipsPerNight !== undefined ? config.FillerJobsMaxClipsPerNight : 300;
        page.querySelector('#txtFillerJobsPauseSeconds').value = config.FillerJobsPauseSeconds !== undefined ? config.FillerJobsPauseSeconds : 2;
        page.querySelector('#txtFillerJobsHour').value = config.FillerJobsHour !== undefined ? config.FillerJobsHour : 1;
        page.querySelector('#txtFillerJobsStopHour').value = config.FillerJobsStopHour !== undefined ? config.FillerJobsStopHour : 7;
        page.querySelector('#txtFfprobePath').value = config.FfprobePath || '';
        page.querySelector('#chkEnableLiveTvChannels').checked = config.EnableLiveTvChannels !== false;
        page.querySelector('#chkHideEmptyChannels').checked = config.HideEmptyChannels === true;
        var offAirStyle = (config.OffAirScreenStyle || 'automatic').toLowerCase();
        var offAirSelect = page.querySelector('#selOffAirScreenStyle');
        offAirSelect.value = offAirSelect.querySelector('option[value="' + offAirStyle + '"]') ? offAirStyle : 'automatic';
        page.querySelector('#chkEnableHdHomeRunEmulation').checked = config.EnableHdHomeRunEmulation === true;
        page.querySelector('#selLiveTvM3uStreamFormat').value = (config.LiveTvM3uStreamFormat || 'ts').toLowerCase() === 'hls' ? 'hls' : 'ts';
        page.querySelector('#chkLiveTvGuideAutoRefresh').checked = config.LiveTvGuideAutoRefresh !== false;
        page.querySelector('#txtLiveTvMaxConcurrentStreams').value = config.LiveTvMaxConcurrentStreams;
        page.querySelector('#chkEnableLiveTvTimeshift').checked = !!config.EnableLiveTvTimeshift;
        page.querySelector('#txtLiveTvTimeshiftWindowMinutes').value = config.LiveTvTimeshiftWindowMinutes !== undefined ? config.LiveTvTimeshiftWindowMinutes : 30;
        page.querySelector('#txtLiveTvTimeshiftMaxDiskMb').value = config.LiveTvTimeshiftMaxDiskMb !== undefined ? config.LiveTvTimeshiftMaxDiskMb : 512;
        page.querySelector('#txtLiveTvDefaultBreakSeconds').value = config.LiveTvDefaultBreakSeconds;
        page.querySelector('#chkEnableOnDemandBroadcast').checked = config.EnableOnDemandBroadcast === true;
        page.querySelector('#chkEnableOnDemandClosingBumper').checked = config.EnableOnDemandClosingBumper === true;
        savedChannelsJson = config.LiveTvChannelsJson || '';
        page.querySelector('#txtLiveTvChannelsJson').value = savedChannelsJson;
        page.querySelector('#txtCustomLogoDirectory').value = config.CustomLogoDirectory || '';
        page.querySelector('#txtLiveTvTimeZoneId').value = config.LiveTvTimeZoneId || '';
        page.querySelector('#selLiveTvHardwareAccelMode').value = config.LiveTvHardwareAccelMode || 'Auto';
        page.querySelector('#txtLiveTvVaapiDevicePath').value = config.LiveTvVaapiDevicePath || '/dev/dri/renderD128';
        page.querySelector('#txtM3uProxySourcesJson').value = config.M3uProxySourcesJson || '';
        renderDaypartEditor(page);
        page.querySelector('#chkKeepMultiPartEpisodesTogether').checked = config.KeepMultiPartEpisodesTogether !== false;
        page.querySelector('#txtMarathonBlockSize').value = config.MarathonBlockSize || 1;
        page.querySelector('#selClockAlignMinutes').value = String(config.ClockAlignMinutes || 0);
        page.querySelector('#txtClockAlignMaxPadMinutes').value = config.ClockAlignMaxPadMinutes || 15;
        page.querySelector('#txtFillerCooldownCount').value = (typeof config.FillerCooldownCount === 'number') ? config.FillerCooldownCount : 5;
        page.querySelector('#txtFillerCooldownMinutes').value = config.FillerCooldownMinutes || 0;
        page.querySelector('#txtFillerEraWeight').value = config.FillerEraWeight || 2;
        page.querySelector('#txtUnscannedFallbackBreakIntervalMinutes').value = config.UnscannedFallbackBreakIntervalMinutes || 0;
        page.querySelector('#txtUnscannedFallbackMinDurationMinutes').value = config.UnscannedFallbackMinDurationMinutes || 12;
        page.querySelector('#chkEnableHolidayOverrides').checked = config.EnableHolidayOverrides !== false;
        savedHolidayJson = config.HolidayOverridesJson || '';
        page.querySelector('#txtHolidayOverridesJson').value = savedHolidayJson;
        loadHolidayStatus(page);

        page.querySelector('#chkEnablePeriodicStreamHealthCheck').checked = config.EnablePeriodicStreamHealthCheck !== false;
        page.querySelector('#chkAutoHideOfflineStreams').checked = !!config.AutoHideOfflineStreams;
        page.querySelector('#txtStreamHealthCheckIntervalHours').value = config.StreamHealthCheckIntervalHours || 6;
        page.querySelector('#txtStreamHealthFailureThreshold').value = config.StreamHealthFailureThreshold || 2;
        page.querySelector('#txtStreamHealthMaxConcurrency').value = config.StreamHealthMaxConcurrency || 4;
        page.querySelector('#chkEnableCombinedChannelDeduplication').checked = !!config.EnableCombinedChannelDeduplication;
        page.querySelector('#chkEnableCombinedSourceMerge').checked = !!config.EnableCombinedSourceMerge;
        page.querySelector('#txtCombinedSourcePreferenceOrder').value = config.CombinedSourcePreferenceOrder || '';
        page.querySelector('#chkEnableMpegTsHlsRemux').checked = !!config.EnableMpegTsHlsRemux;
        page.querySelector('#chkAdvertiseRemuxDirectHls').checked = config.AdvertiseRemuxDirectHls !== false;
        page.querySelector('#chkProxyLanguageEnglishOnly').checked = !!config.ProxyLanguageEnglishOnly;
        page.querySelector('#txtProxyLanguageAllowedLanguages').value = config.ProxyLanguageAllowedLanguages || '';
        page.querySelector('#chkProxyLanguageIncludeUnknown').checked = config.ProxyLanguageIncludeUnknown !== false;
        page.querySelector('#txtProxyChannelOverridesJson').value = config.ProxyChannelOverridesJson || '';

        var base = embyBaseUrl();
        page.querySelector('#lblLiveTvM3u').textContent = base + '/RightBack/LiveTv/channels.m3u';
        page.querySelector('#lblLiveTvGuide').textContent = base + '/RightBack/LiveTv/guide.xmltv';
        var tunerHost = window.location.host;
        var tunerOrigin = window.location.protocol + '//' + tunerHost;
        page.querySelector('#lblHdHomeRunHost').textContent = tunerHost;
        page.querySelector('#lblHdHomeRunUrl').textContent = tunerOrigin;
        page.querySelector('#lblHdHomeRunPath').textContent = tunerOrigin + '/RightBack/hdhr';
        page.querySelector('#lblHdHomeRunGuide').textContent = tunerOrigin + '/RightBack/LiveTv/guide.xmltv?api_key=YOUR_KEY';
        page.querySelector('#lblHdHomeRunHttps').hidden = window.location.protocol !== 'https:';
        page.querySelector('#lblCombinedM3u').textContent = base + '/RightBack/LiveTv/Combined/channels.m3u';
        page.querySelector('#lblCombinedGuide').textContent = base + '/RightBack/LiveTv/Combined/guide.xmltv';
        page.querySelector('#lblClientLineup').textContent = base + '/RightBack/Client/Lineup';
        page.querySelector('#lblClientTopShelf').textContent = base + '/RightBack/Client/TopShelf';
        page.querySelector('#lblFs42Export').textContent = base + '/RightBack/LiveTv/FieldStation42/Export';
        page.querySelector('#lblClientHealth').textContent = base + '/RightBack/Client/Health';

        showXtream(page, config);
        renderCatalog(page, fallbackCatalog, config.EnabledCatalogSourceIds || '');
        loadCablePresets(page);
        loadHardwareAccelStatus(page);
        if (ApiClient.getJSON && ApiClient.getUrl) {
            ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/Proxy/Catalog')).then(function (resp) {
                var list = (resp && (resp.Catalog || resp.catalog)) || null;
                if (Array.isArray(list) && list.length > 0) {
                    renderCatalog(page, list, config.EnabledCatalogSourceIds || '');
                }
            }).catch(function () { /* fallback list already rendered */ });
        }
    }

    var xtreamPasswordSaved = false;
    var xtreamSavedUsername = '';

    /** The connection details show what is saved, not what is being typed, so what is copied works. */
    function showXtream(page, config) {
        xtreamPasswordSaved = !!config.XtreamPasswordHash;
        xtreamSavedUsername = config.XtreamUsername || '';
        page.querySelector('#chkEnableXtreamApi').checked = config.EnableXtreamApi === true;
        page.querySelector('#txtXtreamUsername').value = xtreamSavedUsername;
        var password = page.querySelector('#txtXtreamPassword');
        password.value = '';
        password.type = 'password';
        page.querySelector('#lblXtreamPasswordState').textContent = xtreamPasswordSaved ? 'A password is set. Leave blank to keep it.' : 'No password is set.';
        var server = embyBaseUrl().replace(/\/+$/, '').replace(/\/emby$/i, '');
        page.querySelector('#lblXtreamServerUrl').textContent = server;
        page.querySelector('#lblXtreamServerUrlAlt').textContent = server + '/RightBack/xtream';
        page.querySelector('#lblXtreamUsername').textContent = xtreamSavedUsername;
        page.querySelector('#xtreamConnection').style.display = config.EnableXtreamApi === true && config.EnableLiveTvChannels !== false && xtreamPasswordSaved && xtreamSavedUsername ? '' : 'none';
    }

    /** What is wrong with the Xtream fields, or null. The same rules as XtreamCredentials on the server. */
    function xtreamProblem(page) {
        var username = page.querySelector('#txtXtreamUsername').value.trim();
        var password = page.querySelector('#txtXtreamPassword').value;
        var allowed = /^[A-Za-z0-9][A-Za-z0-9._~-]*$/;
        var enabled = page.querySelector('#chkEnableXtreamApi').checked;
        if ((enabled || username) && (username.length < 3 || username.length > 64 || !allowed.test(username))) {
            return 'The Xtream username must be 3 to 64 characters: letters, digits and . _ ~ - only, starting with a letter or digit.';
        }
        if (password && (password.length < 8 || password.length > 64 || !allowed.test(password))) {
            return 'The Xtream password must be 8 to 64 characters: letters, digits and . _ ~ - only, starting with a letter or digit.';
        }
        if (enabled && !password && !xtreamPasswordSaved) {
            return 'Set an Xtream password before you turn on the Xtream Codes API.';
        }
        return null;
    }

    function generateXtreamPassword(page) {
        // No 0/O or 1/l/I: this is typed with a TV remote. 32 letters, so each random byte maps evenly.
        var letters = 'abcdefghijkmnpqrstuvwxyz23456789';
        var password = Array.prototype.map.call(window.crypto.getRandomValues(new Uint8Array(16)), function (b) { return letters.charAt(b % letters.length); }).join('');
        var input = page.querySelector('#txtXtreamPassword');
        input.type = 'text';
        input.value = password;
        page.querySelector('#lblXtreamPasswordState').textContent = 'Copy this password now, then save the settings. It is not shown again.';
    }

    /** Emby's getUrl throws when the name is empty, so the server address is taken from a real route. */
    function embyBaseUrl() {
        if (!ApiClient.getUrl) return '';
        var url = ApiClient.getUrl('RightBack');
        // Any real plugin route works here (for example RightBack/Capabilities); only an empty name throws.
        var at = url.toLowerCase().lastIndexOf('/rightback');
        return at >= 0 ? url.substring(0, at) : url;
    }

    function loadHardwareAccelStatus(page) {
        var el = page.querySelector('#lblLiveTvHardwareAccelStatus');
        if (!el || !ApiClient.getJSON || !ApiClient.getUrl) return;
        ApiClient.getJSON(ApiClient.getUrl('RightBack/LiveTv/HardwareAccel')).then(function (resp) {
            if (!resp) return;
            var effective = resp.EffectiveMode || resp.effectiveMode || 'Software';
            var configured = resp.ConfiguredMode || resp.configuredMode || 'Auto';
            var reason = resp.Reason || resp.reason || '';
            var encs = resp.DetectedEncoders || resp.detectedEncoders || [];
            var encText = encs.length ? (' | ffmpeg HW encoders: ' + encs.join(', ')) : ' | ffmpeg HW encoders: none';
            el.textContent = 'Active: ' + effective + ' (configured: ' + configured + ') — ' + reason + encText;
        }).catch(function () {
            el.textContent = 'Hardware acceleration status unavailable (will auto-detect on stream start and fall back to Software if needed).';
        });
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
        view.querySelector('#btnPreviewEraChannels').addEventListener('click', function () {
            previewEraChannels(view, true);
        });
        view.querySelector('#btnApplyEraChannels').addEventListener('click', function () {
            previewEraChannels(view, false);
        });
        view.querySelector('#btnLoadChannelMatches').addEventListener('click', function () {
            loadChannelMatches(view);
        });
        var hiddenButton = view.querySelector('#btnLoadHiddenChannels');
        if (hiddenButton) {
            hiddenButton.addEventListener('click', function () {
                loadHiddenChannels(view);
            });
        }

        view.querySelector('#btnHolidayPresets').addEventListener('click', function () {
            applyHolidayPresets(view);
        });

        view.querySelector('#btnFs42Preview').addEventListener('click', function () {
            previewFs42(view);
        });
        view.querySelector('#btnFs42DryRun').addEventListener('click', function () {
            syncFs42(view, true);
        });
        view.querySelector('#btnFs42Write').addEventListener('click', function () {
            syncFs42(view, false);
        });
        view.querySelector('#btnFs42StreamingPreview').addEventListener('click', function () {
            previewFs42Streaming(view);
        });
        view.querySelector('#btnFs42PushDryRun').addEventListener('click', function () {
            pushFs42Api(view, true);
        });
        view.querySelector('#btnFs42PushLive').addEventListener('click', function () {
            pushFs42Api(view, false);
        });
        view.querySelector('#btnChannelPackExport').addEventListener('click', function () {
            exportChannelPack(view);
        });
        view.querySelector('#btnChannelPackPreview').addEventListener('click', function () {
            importChannelPack(view, true);
        });
        view.querySelector('#btnChannelPackApply').addEventListener('click', function () {
            importChannelPack(view, false);
        });
        view.querySelector('#btnProxyLanguageLoadChannels').addEventListener('click', function () {
            loadProxyLanguageChannels(view);
        });
        view.querySelector('#btnProxyLanguageDetectTag').addEventListener('click', function () {
            detectAndTagProxyLanguages(view);
        });
        view.querySelector('#btnBreakAuditRun').addEventListener('click', function () {
            runBreakAudit(view);
        });
        view.querySelector('#btnDiagnosticsPreview').addEventListener('click', function () {
            previewDiagnostics(view);
        });
        view.querySelector('#btnDiagnosticsDownload').addEventListener('click', function () {
            downloadDiagnostics(view);
        });
        view.querySelector('#btnDiagnosticsGitHub').addEventListener('click', function () {
            openDiagnosticsGitHub(view);
        });
        view.querySelector('#btnDiagnosticsClear').addEventListener('click', function () {
            clearDiagnostics(view);
        });

        view.querySelector('#btnDaypartApply').addEventListener('click', function () {
            syncDaypartEditor(view, false);
            renderDaypartEditor(view);
        });
        view.querySelector('#btnDaypartDefaults').addEventListener('click', function () {
            addDefaultDayparts(view, false);
        });
        view.querySelector('#btnDaypartReset').addEventListener('click', function () {
            if (window.confirm && !window.confirm('Replace the dayparts of every local and cable channel with the classic defaults? Custom channels are not touched.')) return;
            addDefaultDayparts(view, true);
        });

        view.querySelector('.rightBackConfigForm').addEventListener('submit', function (e) {
            e.preventDefault();
            var page = view;
            if (!syncDaypartEditor(page, true)) {
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert('Fix the daypart JSON first (see the message under the daypart editor).');
                }
                return false;
            }
            if (!holidayJsonValid(page.querySelector('#txtHolidayOverridesJson').value)) {
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert('The holiday overrides JSON is not a valid list. Fix it first (see the Holiday Schedules section).');
                }
                return false;
            }
            var xtreamError = xtreamProblem(page);
            if (xtreamError) {
                if (window.Dashboard && Dashboard.alert) {
                    Dashboard.alert(xtreamError);
                }
                return false;
            }
            var channelsJsonToSave = '';
            var holidayJsonToSave = '';
            loading.show();
            ApiClient.getPluginConfiguration(pluginId).then(function (config) {
                config.DryRunPreviewOnly = page.querySelector('#chkDryRunPreviewOnly').checked;
                config.EnableDebugEndpoints = page.querySelector('#chkEnableDebugEndpoints').checked;
                config.EnableDiagnosticsReporting = page.querySelector('#chkEnableDiagnosticsReporting').checked;
                config.DiagnosticsIncludeZipRegion = page.querySelector('#chkDiagnosticsIncludeZipRegion').checked;
                config.DiagnosticsMaxCrashEntries = Math.max(5, Math.min(100, Math.round(num(page, '#txtDiagnosticsMaxCrashEntries', 25))));
                config.FillerLibraryName = page.querySelector('#txtFillerLibraryName').value;
                config.MaxClipSeconds = Math.max(1, Math.min(3600, Math.round(num(page, '#txtMaxClipSeconds', 120))));
                config.EnableFillerStagingScan = page.querySelector('#chkEnableFillerStagingScan').checked;
                config.FillerStagingDryRun = page.querySelector('#chkFillerStagingDryRun').checked;
                config.FillerStagingInboxPath = page.querySelector('#txtFillerStagingInboxPath').value;
                config.FillerStagingSettleSeconds = Math.max(0, Math.min(3600, Math.round(num(page, '#txtFillerStagingSettleSeconds', 15))));
                config.FillerStagingAllowCopyFromReadOnly = page.querySelector('#chkFillerStagingAllowCopyFromReadOnly').checked;
                config.FillerStagingReadOnlyRoots = page.querySelector('#txtFillerStagingReadOnlyRoots').value;
                config.SnapshotDirectory = page.querySelector('#txtSnapshotDirectory').value;
                config.EnableBreakMarkSharing = page.querySelector('#chkEnableBreakMarkSharing').checked;
                config.BreakMarkShareDirectory = page.querySelector('#txtBreakMarkShareDirectory').value;
                config.BreakMarkLibraryRoot = page.querySelector('#txtBreakMarkLibraryRoot').value;
                config.CommercialCooldownMinutes = Math.round(num(page, '#txtCommercialCooldownMinutes', config.CommercialCooldownMinutes));
                config.DefaultBreakSeconds = Math.round(num(page, '#txtDefaultBreakSeconds', config.DefaultBreakSeconds));
                config.MovieFirstActSeconds = Math.round(num(page, '#txtMovieFirstActSeconds', config.MovieFirstActSeconds));
                config.MovieBreakIntervalSeconds = Math.round(num(page, '#txtMovieBreakIntervalSeconds', config.MovieBreakIntervalSeconds));
                config.MovieLateActIntervalSeconds = Math.round(num(page, '#txtMovieLateActIntervalSeconds', config.MovieLateActIntervalSeconds));
                config.MovieLateActWindowSeconds = Math.round(num(page, '#txtMovieLateActWindowSeconds', config.MovieLateActWindowSeconds));
                config.BlackMinDurationSeconds = num(page, '#txtBlackMinDurationSeconds', config.BlackMinDurationSeconds);
                config.SilenceNoiseDb = num(page, '#txtSilenceNoiseDb', config.SilenceNoiseDb);
                config.MinSpacingSeconds = num(page, '#txtMinSpacingSeconds', config.MinSpacingSeconds);
                config.DefaultZipCode = page.querySelector('#txtDefaultZipCode').value;
                config.DefaultDmaOverride = page.querySelector('#txtDefaultDmaOverride').value;
                config.ZipDmaTablePath = page.querySelector('#txtZipDmaTablePath').value;
                config.EnableOvernightFillerConvert = page.querySelector('#chkEnableOvernightFillerConvert').checked;
                config.FillerConvertDryRun = page.querySelector('#chkFillerConvertDryRun').checked;
                config.EnableLibraryOptimizerTask = page.querySelector('#chkEnableLibraryOptimizerTask').checked;
                config.LibraryOptimizerLibraries = (page.querySelector('#txtLibraryOptimizerLibraries').value || '')
                    .split(',')
                    .map(function (s) { return s.trim(); })
                    .filter(function (s) { return s.length > 0; });
                config.LibraryOptimizerEnableConvert = page.querySelector('#chkLibraryOptimizerEnableConvert').checked;
                config.LibraryOptimizerDryRun = page.querySelector('#chkLibraryOptimizerDryRun').checked;
                config.LibraryOptimizerMaxItemsPerNight = Math.max(1, Math.min(100, Math.round(num(page, '#txtLibraryOptimizerMaxItemsPerNight', 5))));
                config.LibraryOptimizerVideoCodec = page.querySelector('#selLibraryOptimizerVideoCodec').value || 'hevc';
                config.LibraryOptimizerAudioCodec = page.querySelector('#selLibraryOptimizerAudioCodec').value || 'aac';
                config.LibraryOptimizerBackupRetentionDays = Math.max(0, Math.min(365, Math.round(num(page, '#txtLibraryOptimizerBackupRetentionDays', 7))));
                config.LibraryOptimizerHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtLibraryOptimizerHour', 3))));
                config.EnableBakedBarsTask = page.querySelector('#chkEnableBakedBarsTask').checked;
                config.BakedBarsEnableCrop = page.querySelector('#chkBakedBarsEnableCrop').checked;
                config.BakedBarsOnlyVisible = page.querySelector('#chkBakedBarsOnlyVisible').checked;
                config.BakedBarsDryRun = page.querySelector('#chkBakedBarsDryRun').checked;
                config.BakedBarsLibraries = (page.querySelector('#txtBakedBarsLibraries').value || '')
                    .split(',')
                    .map(function (s) { return s.trim(); })
                    .filter(function (s) { return s.length > 0; });
                config.BakedBarsVideoCodec = page.querySelector('#selBakedBarsVideoCodec').value || 'auto';
                config.BakedBarsMaxScansPerNight = Math.max(1, Math.min(5000, Math.round(num(page, '#txtBakedBarsMaxScansPerNight', 200))));
                config.BakedBarsMaxCropsPerNight = Math.max(1, Math.min(100, Math.round(num(page, '#txtBakedBarsMaxCropsPerNight', 3))));
                config.BakedBarsMinBarPercent = Math.max(2.5, Math.min(20, num(page, '#txtBakedBarsMinBarPercent', 2.5)));
                config.BakedBarsCrf = Math.max(12, Math.min(28, Math.round(num(page, '#txtBakedBarsCrf', 18))));
                config.BakedBarsHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtBakedBarsHour', 2))));
                config.BakedBarsStopHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtBakedBarsStopHour', 7))));
                config.FillerQuarantineCorruptFiles = page.querySelector('#chkFillerQuarantineCorruptFiles').checked;
                config.FillerConvertUseHardwareAccel = page.querySelector('#chkFillerConvertUseHardwareAccel').checked;
                config.EnableFillerLoudnessNormalization = page.querySelector('#chkEnableFillerLoudnessNormalization').checked;
                config.FillerLevelingMode = page.querySelector('#selFillerLevelingMode').value || 'cap';
                config.FillerMaxJumpDb = Math.max(0, Math.min(20, num(page, '#txtFillerMaxJumpDb', 6)));
                config.FillerTargetLufs = Math.max(-30, Math.min(-10, num(page, '#txtFillerTargetLufs', -16)));
                config.FillerVolumeDb = Math.max(-12, Math.min(6, num(page, '#txtFillerVolumeDb', -2)));
                config.FillerConvertNormalizeAudio = page.querySelector('#chkFillerConvertNormalizeAudio').checked;
                config.LiveTvEnableHardwareDecode = page.querySelector('#chkLiveTvEnableHardwareDecode').checked;
                config.EnableLiveTvBroadcastOverlays = page.querySelector('#chkEnableLiveTvBroadcastOverlays').checked;
                config.EnableNowNextLowerThird = page.querySelector('#chkEnableNowNextLowerThird').checked;
                config.NowNextOverlaySeconds = Math.max(3, Math.min(20, Math.round(num(page, '#txtNowNextOverlaySeconds', 8))));
                config.EnableWeatherTickerOverlay = page.querySelector('#chkEnableWeatherTickerOverlay').checked;
                config.WeatherTickerOverlaySeconds = Math.max(4, Math.min(30, Math.round(num(page, '#txtWeatherTickerOverlaySeconds', 12))));
                config.EnableGpuOverlayCompositing = page.querySelector('#chkEnableGpuOverlayCompositing').checked;
                config.LiveTvOverlayGpuBackend = page.querySelector('#selLiveTvOverlayGpuBackend').value || 'Auto';
                config.HdCrtResolutionMode = page.querySelector('#selHdCrtResolutionMode').value || '1080i';
                config.EnableLocalWeather = page.querySelector('#chkEnableLocalWeather').checked;
                config.WeatherRefreshMinutes = Math.max(5, Math.min(240, Math.round(num(page, '#txtWeatherRefreshMinutes', 30))));
                config.EnableWeatherChannel = page.querySelector('#chkEnableWeatherChannel').checked;
                config.WeatherChannelNumber = (page.querySelector('#txtWeatherChannelNumber').value || '36').trim();
                config.EnableWeatherBumpers = page.querySelector('#chkEnableWeatherBumpers').checked;
                    config.OsdTheme = page.querySelector('#selOsdTheme').value || '90s-cable';
                    config.WeatherThemeMode = page.querySelector('#selWeatherThemeMode').value || 'auto';
                config.EnableTvGuideChannel = page.querySelector('#chkEnableTvGuideChannel').checked;
                config.TvGuideChannelNumber = (page.querySelector('#txtTvGuideChannelNumber').value || '99').trim();
                config.TvGuideChannelName = (page.querySelector('#txtTvGuideChannelName').value || 'TV Guide').trim();
                config.EnableClosedCaptions608 = page.querySelector('#chkEnableClosedCaptions608').checked;
                config.HdCrtAvoidUpscalingSd = page.querySelector('#chkHdCrtAvoidUpscalingSd').checked;
                config.FillerConvertMaxItemsPerRun = Math.max(0, Math.min(500, Math.round(num(page, '#txtFillerConvertMaxItemsPerRun', config.FillerConvertMaxItemsPerRun))));
                config.FillerConvertProfile = page.querySelector('#selFillerConvertProfile').value || 'UniversalMp4';
                config.FillerConvertHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtFillerConvertHour', config.FillerConvertHour))));
                config.FillerQuarantineFolder = page.querySelector('#txtFillerQuarantineFolder').value;
                config.EnableFillerCardCheck = page.querySelector('#chkEnableFillerCardCheck').checked;
                config.EnableFillerPromoTagging = page.querySelector('#chkEnableFillerPromoTagging').checked;
                config.EnableFillerLoudnessScan = page.querySelector('#chkEnableFillerLoudnessScan').checked;
                config.FillerJobsMaxClipsPerNight = Math.max(1, Math.min(5000, Math.round(num(page, '#txtFillerJobsMaxClipsPerNight', 300))));
                config.FillerJobsPauseSeconds = Math.max(0, Math.min(60, Math.round(num(page, '#txtFillerJobsPauseSeconds', 2))));
                config.FillerJobsHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtFillerJobsHour', 1))));
                config.FillerJobsStopHour = Math.max(0, Math.min(23, Math.round(num(page, '#txtFillerJobsStopHour', 7))));
                config.FfprobePath = page.querySelector('#txtFfprobePath').value;
                config.EnableLiveTvChannels = page.querySelector('#chkEnableLiveTvChannels').checked;
                config.HideEmptyChannels = page.querySelector('#chkHideEmptyChannels').checked;
                config.OffAirScreenStyle = page.querySelector('#selOffAirScreenStyle').value || 'automatic';
                config.EnableXtreamApi = page.querySelector('#chkEnableXtreamApi').checked;
                config.XtreamUsername = page.querySelector('#txtXtreamUsername').value.trim();
                config.XtreamNewPassword = page.querySelector('#txtXtreamPassword').value || null;
                config.EnableHdHomeRunEmulation = page.querySelector('#chkEnableHdHomeRunEmulation').checked;
                config.LiveTvM3uStreamFormat = page.querySelector('#selLiveTvM3uStreamFormat').value === 'hls' ? 'hls' : 'ts';
                config.LiveTvGuideAutoRefresh = page.querySelector('#chkLiveTvGuideAutoRefresh').checked;
                config.LiveTvMaxConcurrentStreams = Math.max(1, Math.min(16, Math.round(num(page, '#txtLiveTvMaxConcurrentStreams', config.LiveTvMaxConcurrentStreams))));
                config.EnableLiveTvTimeshift = page.querySelector('#chkEnableLiveTvTimeshift').checked;
                config.LiveTvTimeshiftWindowMinutes = Math.max(5, Math.min(120, Math.round(num(page, '#txtLiveTvTimeshiftWindowMinutes', config.LiveTvTimeshiftWindowMinutes || 30))));
                config.LiveTvTimeshiftMaxDiskMb = Math.max(32, Math.min(4096, Math.round(num(page, '#txtLiveTvTimeshiftMaxDiskMb', config.LiveTvTimeshiftMaxDiskMb || 512))));
                config.LiveTvDefaultBreakSeconds = Math.max(15, Math.min(300, Math.round(num(page, '#txtLiveTvDefaultBreakSeconds', config.LiveTvDefaultBreakSeconds))));
                config.EnableOnDemandBroadcast = page.querySelector('#chkEnableOnDemandBroadcast').checked;
                config.EnableOnDemandClosingBumper = page.querySelector('#chkEnableOnDemandClosingBumper').checked;
                config.LiveTvChannelsJson = page.querySelector('#txtLiveTvChannelsJson').value;
                channelsJsonToSave = config.LiveTvChannelsJson;
                config.CustomLogoDirectory = (page.querySelector('#txtCustomLogoDirectory').value || '').trim();
                config.LiveTvTimeZoneId = (page.querySelector('#txtLiveTvTimeZoneId').value || '').trim();
                config.LiveTvHardwareAccelMode = page.querySelector('#selLiveTvHardwareAccelMode').value || 'Auto';
                config.LiveTvVaapiDevicePath = (page.querySelector('#txtLiveTvVaapiDevicePath').value || '').trim() || '/dev/dri/renderD128';
                config.M3uProxySourcesJson = page.querySelector('#txtM3uProxySourcesJson').value;
                config.KeepMultiPartEpisodesTogether = page.querySelector('#chkKeepMultiPartEpisodesTogether').checked;
                config.MarathonBlockSize = Math.max(1, Math.min(6, Math.round(num(page, '#txtMarathonBlockSize', config.MarathonBlockSize || 1))));
                config.ClockAlignMinutes = parseInt(page.querySelector('#selClockAlignMinutes').value || '0', 10) || 0;
                config.ClockAlignMaxPadMinutes = Math.max(1, Math.min(60, Math.round(num(page, '#txtClockAlignMaxPadMinutes', config.ClockAlignMaxPadMinutes || 15))));
                config.FillerCooldownCount = Math.max(0, Math.min(50, Math.round(num(page, '#txtFillerCooldownCount', 5))));
                config.FillerCooldownMinutes = Math.max(0, Math.min(720, Math.round(num(page, '#txtFillerCooldownMinutes', 0))));
                config.FillerEraWeight = Math.max(1, Math.min(10, num(page, '#txtFillerEraWeight', 2)));
                config.UnscannedFallbackBreakIntervalMinutes = Math.max(0, Math.min(30, Math.round(num(page, '#txtUnscannedFallbackBreakIntervalMinutes', 0))));
                config.UnscannedFallbackMinDurationMinutes = Math.max(5, Math.min(120, Math.round(num(page, '#txtUnscannedFallbackMinDurationMinutes', 12))));
                config.EnableHolidayOverrides = page.querySelector('#chkEnableHolidayOverrides').checked;
                config.HolidayOverridesJson = page.querySelector('#txtHolidayOverridesJson').value;
                holidayJsonToSave = config.HolidayOverridesJson;

                readFs42Fields(page, config);
                config.EnabledCatalogSourceIds = collectCatalogIds(page);
                config.EnablePeriodicStreamHealthCheck = page.querySelector('#chkEnablePeriodicStreamHealthCheck').checked;
                config.AutoHideOfflineStreams = page.querySelector('#chkAutoHideOfflineStreams').checked;
                config.StreamHealthCheckIntervalHours = Math.max(1, Math.min(168, Math.round(num(page, '#txtStreamHealthCheckIntervalHours', config.StreamHealthCheckIntervalHours || 6))));
                config.StreamHealthFailureThreshold = Math.max(1, Math.min(10, Math.round(num(page, '#txtStreamHealthFailureThreshold', config.StreamHealthFailureThreshold || 2))));
                config.StreamHealthMaxConcurrency = Math.max(1, Math.min(16, Math.round(num(page, '#txtStreamHealthMaxConcurrency', config.StreamHealthMaxConcurrency || 4))));
                config.EnableCombinedChannelDeduplication = page.querySelector('#chkEnableCombinedChannelDeduplication').checked;
                config.EnableCombinedSourceMerge = page.querySelector('#chkEnableCombinedSourceMerge').checked;
                config.CombinedSourcePreferenceOrder = (page.querySelector('#txtCombinedSourcePreferenceOrder').value || '').trim();
                config.EnableMpegTsHlsRemux = page.querySelector('#chkEnableMpegTsHlsRemux').checked;
                config.AdvertiseRemuxDirectHls = page.querySelector('#chkAdvertiseRemuxDirectHls').checked;
                config.ProxyLanguageEnglishOnly = page.querySelector('#chkProxyLanguageEnglishOnly').checked;
                config.ProxyLanguageAllowedLanguages = (page.querySelector('#txtProxyLanguageAllowedLanguages').value || '').trim();
                config.ProxyLanguageIncludeUnknown = page.querySelector('#chkProxyLanguageIncludeUnknown').checked;
                config.ProxyChannelOverridesJson = page.querySelector('#txtProxyChannelOverridesJson').value || '';

                return ApiClient.updatePluginConfiguration(pluginId, config);
            }).then(function () {
                return ApiClient.getPluginConfiguration(pluginId);
            }).then(function (saved) {
                showXtream(page, saved);
                savedChannelsJson = channelsJsonToSave;
                savedHolidayJson = holidayJsonToSave;
                loadHardwareAccelStatus(page);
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

        function holidayField(item, camel, pascal) {
            if (!item) return undefined;
            if (item[camel] !== undefined) return item[camel];
            return item[pascal];
        }

        function renderHolidayChannels(pageEl, holidays) {
            var host = pageEl.querySelector('#wizHolidayList');
            if (!host) return;
            host.innerHTML = '';
            var list = holidays || [];
            if (!list.length) {
                host.textContent = 'No holiday channels are available.';
                return;
            }
            var groups = [];
            var byGroup = {};
            list.forEach(function (h) {
                var g = holidayField(h, 'groupLabel', 'GroupLabel') || holidayField(h, 'group', 'Group') || 'Other';
                if (!byGroup[g]) {
                    byGroup[g] = [];
                    groups.push(g);
                }
                byGroup[g].push(h);
            });
            groups.forEach(function (g) {
                var title = document.createElement('div');
                title.style.margin = '8px 0 4px 0';
                title.innerHTML = '<strong></strong>';
                title.querySelector('strong').textContent = g;
                host.appendChild(title);
                byGroup[g].forEach(function (h) {
                    var id = holidayField(h, 'id', 'Id') || '';
                    var name = holidayField(h, 'name', 'Name') || id;
                    var selected = !!holidayField(h, 'defaultSelected', 'DefaultSelected');
                    var meets = holidayField(h, 'meetsMediaThreshold', 'MeetsMediaThreshold') !== false;
                    var labelText = holidayField(h, 'statusLabel', 'StatusLabel') || '';
                    var note = holidayField(h, 'note', 'Note');
                    var count = holidayField(h, 'matchingItemCount', 'MatchingItemCount') || 0;
                    var runtime = Math.floor(holidayField(h, 'matchingRuntimeMinutes', 'MatchingRuntimeMinutes') || 0);
                    var minItems = holidayField(h, 'minimumItemCount', 'MinimumItemCount') || 8;
                    var minMins = holidayField(h, 'minimumRuntimeMinutes', 'MinimumRuntimeMinutes') || 240;
                    var row = document.createElement('label');
                    row.style.display = 'block';
                    row.style.margin = '2px 0';
                    if (!meets) row.style.opacity = '0.55';
                    var cb = document.createElement('input');
                    cb.type = 'checkbox';
                    cb.className = 'wizHolidayCheck';
                    cb.setAttribute('data-holiday-id', id);
                    cb.checked = selected && meets;
                    cb.disabled = !meets;
                    row.appendChild(cb);
                    var span = document.createElement('span');
                    var extra = meets
                        ? (' — ' + count + '/' + minItems + ' items, ' + runtime + '/' + minMins + ' min')
                        : (' — ' + (labelText || ('Needs more media (' + count + '/' + minItems + ' items, ' + runtime + '/' + minMins + ' min)')));
                    span.textContent = ' ' + name + extra + (note ? ' (' + note + ')' : '');
                    row.appendChild(span);
                    host.appendChild(row);
                });
            });
        }

        function collectSelectedHolidayIds(pageEl) {
            var ids = [];
            var boxes = pageEl.querySelectorAll('.wizHolidayCheck');
            for (var i = 0; i < boxes.length; i++) {
                if (boxes[i].checked && !boxes[i].disabled) ids.push(boxes[i].getAttribute('data-holiday-id'));
            }
            return ids;
        }

        function renderHolidayPresets(pageEl, presets) {
            var host = pageEl.querySelector('#wizHolidayPresetList');
            if (!host) return;
            var previouslyChecked = collectSelectedHolidayPresetIds(pageEl);
            host.innerHTML = '';
            var list = presets || [];
            if (!list.length) {
                host.textContent = 'No themed holiday presets are available.';
                return;
            }
            list.forEach(function (h) {
                var id = holidayField(h, 'id', 'Id') || '';
                var name = holidayField(h, 'name', 'Name') || id;
                var staged = !!holidayField(h, 'staged', 'Staged');
                var meets = holidayField(h, 'meetsMediaThreshold', 'MeetsMediaThreshold') === true && !staged;
                var selectable = holidayField(h, 'selectable', 'Selectable') === true;
                var labelText = holidayField(h, 'statusLabel', 'StatusLabel') || '';
                var note = holidayField(h, 'note', 'Note');
                var count = holidayField(h, 'matchingItemCount', 'MatchingItemCount') || 0;
                var runtime = Math.floor(holidayField(h, 'matchingRuntimeMinutes', 'MatchingRuntimeMinutes') || 0);
                var minItems = holidayField(h, 'minimumItemCount', 'MinimumItemCount') || 8;
                var minMins = holidayField(h, 'minimumRuntimeMinutes', 'MinimumRuntimeMinutes') || 240;
                var contentType = holidayField(h, 'contentType', 'ContentType') || 'Mixed';
                var titleKeywords = holidayField(h, 'titleKeywords', 'TitleKeywords') || [];
                var keywords = holidayField(h, 'keywords', 'Keywords') || [];
                var row = document.createElement('label');
                row.style.display = 'block';
                row.style.margin = '2px 0';
                if (!selectable) row.style.opacity = '0.55';
                var cb = document.createElement('input');
                cb.type = 'checkbox';
                cb.className = 'wizHolidayPresetCheck';
                cb.setAttribute('data-holiday-preset-id', id);
                cb.checked = selectable && previouslyChecked.indexOf(id) >= 0;
                cb.disabled = !selectable;
                row.appendChild(cb);
                var span = document.createElement('span');
                var extra = staged
                    ? ' — Staged (disabled)'
                    : (meets
                        ? (' — ' + contentType + ', ' + count + '/' + minItems + ' items, ' + runtime + '/' + minMins + ' min')
                        : (' — ' + (labelText || ('Needs more media (' + count + '/' + minItems + ' items, ' + runtime + '/' + minMins + ' min)')) + ', auto-hidden'));
                var keywordBits = [];
                if (keywords && keywords.length) keywordBits.push(keywords.join(', '));
                if (titleKeywords && titleKeywords.length) keywordBits.push('titles: ' + titleKeywords.join(', '));
                span.textContent = ' ' + name + extra + (note ? ' (' + note + ')' : '') + (keywordBits.length ? ' [' + keywordBits.join('; ') + ']' : '');
                row.appendChild(span);
                host.appendChild(row);
            });
        }

        function collectSelectedHolidayPresetIds(pageEl) {
            var ids = [];
            var boxes = pageEl.querySelectorAll('.wizHolidayPresetCheck');
            for (var i = 0; i < boxes.length; i++) {
                if (boxes[i].checked && !boxes[i].disabled) ids.push(boxes[i].getAttribute('data-holiday-preset-id'));
            }
            return ids;
        }

        function holidayPresetQuery(pageEl) {
            var policyEl = pageEl.querySelector('#wizDuplicateCutPolicy');
            var poolEl = pageEl.querySelector('#wizSeasonalAdPool');
            var q = '';
            if (policyEl && policyEl.value) q += '&DuplicateCutPolicy=' + encodeURIComponent(policyEl.value);
            if (poolEl && poolEl.value) q += '&SeasonalAdPool=' + encodeURIComponent(poolEl.value);
            var startEl = pageEl.querySelector('#wizStartingChannelNumber');
            var startNum = startEl && startEl.value ? parseInt(startEl.value, 10) : 401;
            if (!startNum || startNum < 1 || startNum > 9999) startNum = 401;
            q += '&StartingChannelNumber=' + encodeURIComponent(String(startNum));
            var ids = collectSelectedHolidayPresetIds(pageEl);
            if (ids.length) q += '&SelectedPresetIds=' + encodeURIComponent(ids.join(','));
            return q;
        }

        function renderHolidayPresetPreview(pageEl, preview) {
            var el = pageEl.querySelector('#wizHolidayPresetPreview');
            if (!el) return;
            if (!preview) {
                el.textContent = '';
                return;
            }
            if (preview.error || preview.Error) {
                el.textContent = preview.error || preview.Error;
                return;
            }
            var lines = [];
            var assignments = preview.assignments || preview.Assignments || [];
            assignments.forEach(function (a) {
                var skipped = a.skippedCuts || a.SkippedCuts || [];
                lines.push((a.number || a.Number) + '  ' + (a.name || a.Name) + '  ' + (a.matchingItemCount || a.MatchingItemCount || 0) + ' items, ' + Math.floor(a.matchingRuntimeMinutes || a.MatchingRuntimeMinutes || 0) + ' min' + (skipped.length ? (', skipped cuts: ' + skipped.join('; ')) : ''));
            });
            var notes = preview.notes || preview.Notes || [];
            if (notes.length) lines.push(notes.join(' '));
            el.textContent = lines.join('\n') || 'No themed channels selected.';
        }

        function previewHolidayPresets(pageEl) {
            var q = holidayPresetQuery(pageEl);
            ApiClient.getJSON(ApiClient.getUrl('RightBack/HolidayPresets/Preview?' + q.replace(/^&/, ''))).then(function (preview) {
                renderHolidayPresetPreview(pageEl, preview);
                if (preview && (preview.presets || preview.Presets)) {
                    renderHolidayPresets(pageEl, preview.presets || preview.Presets);
                }
            }).catch(function () {
                var el = pageEl.querySelector('#wizHolidayPresetPreview');
                if (el) el.textContent = 'Could not preview themed holiday channels.';
            });
        }

        function loadSetupWizardPreview(pageEl) {
            var zip = (pageEl.querySelector('#wizZipCode').value || '').trim();
            var prof = pageEl.querySelector('#wizDisplayProfile').value || 'modern-hd';
            var incW = pageEl.querySelector('#wizEnableLocalWeather').checked;
            var incG = pageEl.querySelector('#wizEnableTvGuide').checked;
            var q = 'DisplayProfile=' + encodeURIComponent(prof) + '&IncludeLocalWeather=' + (incW ? 'true' : 'false') + '&IncludeTvGuideChannel=' + (incG ? 'true' : 'false');
            if (zip) q += '&ZipCode=' + encodeURIComponent(zip);
            q += holidayPresetQuery(pageEl);
            var wizEn = pageEl.querySelector('#wizEnglishOnly');
            var wizLang = pageEl.querySelector('#wizAllowedLanguages');
            var wizUnk = pageEl.querySelector('#wizIncludeUnknown');
            if (wizEn) q += '&EnglishOnly=' + (wizEn.checked ? 'true' : 'false');
            if (wizLang) q += '&AllowedLanguages=' + encodeURIComponent((wizLang.value || '').trim());
            if (wizUnk) q += '&IncludeUnknown=' + (wizUnk.checked ? 'true' : 'false');
            var wizAuto = pageEl.querySelector('#wizAutoTagLanguages');
            if (wizAuto) q += '&AutoTagLanguages=' + (wizAuto.checked ? 'true' : 'false');
            ApiClient.getJSON(ApiClient.getUrl('RightBack/SetupWizard/Status?' + q)).then(function (data) {
                if (!data) return;
                pageEl.querySelector('#wizHealthBadge').textContent = 'Detected libraries: ' + (data.VideoLibraryCount || 0) + ' · Filler clips: ' + (data.FillerClipCount || 0) + ' · Existing channels: ' + (data.ExistingChannelCount || 0);
                var rec = data.Recommendation || {};
                renderHolidayChannels(pageEl, data.HolidayChannels || data.holidayChannels || rec.holidayChannels || rec.HolidayChannels || []);
                renderHolidayPresets(pageEl, data.HolidayPresets || data.holidayPresets || rec.holidayPresets || rec.HolidayPresets || []);
                renderHolidayPresetPreview(pageEl, data.HolidayPresetPreview || data.holidayPresetPreview || rec.holidayPresetPreview || rec.HolidayPresetPreview);
                var langSummary = pageEl.querySelector('#wizLanguageSummary');
                if (langSummary) langSummary.textContent = rec.languageFilterSummary || rec.LanguageFilterSummary || '';
                var lines = (rec.summarySteps || rec.SummarySteps || []).slice();
                var warns = rec.warnings || rec.Warnings || [];
                if (warns.length) {
                    lines.push('Notes: ' + warns.join(' | '));
                }
                pageEl.querySelector('#wizPreviewText').textContent = lines.join('\n');
            }).catch(function () {
                pageEl.querySelector('#wizPreviewText').textContent = 'Could not load Setup Wizard preview.';
            });
        }

        view.querySelector('#btnXtreamGeneratePassword').addEventListener('click', function () {
            generateXtreamPassword(view);
        });

        view.querySelector('#btnOpenSetupWizard').addEventListener('click', function () {
            var panel = view.querySelector('#setupWizardPanel');
            panel.style.display = panel.style.display === 'none' ? 'block' : 'none';
            if (panel.style.display === 'block') {
                loadSetupWizardPreview(view);
            }
        });

        view.querySelector('#btnCloseSetupWizard').addEventListener('click', function () {
            view.querySelector('#setupWizardPanel').style.display = 'none';
        });

        view.querySelector('#btnDismissSetupWizard').addEventListener('click', function () {
            view.querySelector('#setupWizardPanel').style.display = 'none';
            ApiClient.getPluginConfiguration(pluginId).then(function (cfg) {
                cfg.HasCompletedSetupWizard = true;
                return ApiClient.updatePluginConfiguration(pluginId, cfg);
            }).then(function () {
                view.querySelector('#setupWizardBannerText').textContent = 'Setup wizard dismissed. You can re-run it anytime.';
            });
        });

        view.querySelector('#btnPreviewSetupWizard').addEventListener('click', function () {
            loadSetupWizardPreview(view);
        });

        var previewHolidayBtn = view.querySelector('#btnPreviewHolidayPresets');
        if (previewHolidayBtn) {
            previewHolidayBtn.addEventListener('click', function () {
                previewHolidayPresets(view);
            });
        }

        view.querySelector('#btnApplySetupWizard').addEventListener('click', function () {
            var statusEl = view.querySelector('#wizApplyStatus');
            statusEl.textContent = 'Applying setup wizard settings...';
            var payload = {
                ZipCode: (view.querySelector('#wizZipCode').value || '').trim(),
                DisplayProfile: view.querySelector('#wizDisplayProfile').value || 'modern-hd',
                FillerLibraryName: (view.querySelector('#wizFillerLibraryName').value || 'Filler').trim(),
                OvernightScanHour: Math.max(0, Math.min(23, Math.round(num(view, '#wizOvernightScanHour', 3)))),
                IncludeLocalStations: view.querySelector('#wizIncludeLocalStations').checked,
                IncludeClassicCablePresets: view.querySelector('#wizIncludeCablePresets').checked,
                EnableTvGuideChannel: view.querySelector('#wizEnableTvGuide').checked,
                EnableLocalWeather: view.querySelector('#wizEnableLocalWeather').checked,
                EnableWeatherChannel: view.querySelector('#wizEnableLocalWeather').checked,
                SelectedHolidayIds: collectSelectedHolidayIds(view),
                SelectedHolidayPresetIds: collectSelectedHolidayPresetIds(view),
                DuplicateCutPolicy: (view.querySelector('#wizDuplicateCutPolicy') && view.querySelector('#wizDuplicateCutPolicy').value) || '',
                SeasonalAdPool: (view.querySelector('#wizSeasonalAdPool') && view.querySelector('#wizSeasonalAdPool').value) || '',
                StartingChannelNumber: (function () {
                    var el = view.querySelector('#wizStartingChannelNumber');
                    var n = el && el.value ? parseInt(el.value, 10) : 401;
                    return (!n || n < 1 || n > 9999) ? 401 : n;
                })(),
                EnglishOnly: !!(view.querySelector('#wizEnglishOnly') && view.querySelector('#wizEnglishOnly').checked),
                AllowedLanguages: (view.querySelector('#wizAllowedLanguages') && view.querySelector('#wizAllowedLanguages').value || '').trim(),
                IncludeUnknown: !(view.querySelector('#wizIncludeUnknown')) || view.querySelector('#wizIncludeUnknown').checked,
                AutoTagLanguages: !(view.querySelector('#wizAutoTagLanguages')) || view.querySelector('#wizAutoTagLanguages').checked,
                MarkCompleted: true
            };
            ApiClient.ajax({
                type: 'POST',
                url: ApiClient.getUrl('RightBack/SetupWizard/Apply'),
                data: JSON.stringify(payload),
                contentType: 'application/json',
                dataType: 'json'
            }).then(function (res) {
                statusEl.textContent = 'Applied! Added ' + (res.ChannelsAdded || 0) + ' channels (total ' + (res.TotalChannels || 0) + '). Reloading settings...';
                return ApiClient.getPluginConfiguration(pluginId);
            }).then(function (cfg) {
                if (cfg) {
                    view.querySelector('#txtDefaultZipCode').value = cfg.DefaultZipCode || '';
                    view.querySelector('#txtLiveTvChannelsJson').value = cfg.LiveTvChannelsJson || '';
                    savedChannelsJson = cfg.LiveTvChannelsJson || '';
                    view.querySelector('#chkEnableTvGuideChannel').checked = !!cfg.EnableTvGuideChannel;
                    view.querySelector('#chkEnableLocalWeather').checked = !!cfg.EnableLocalWeather;
                    view.querySelector('#chkEnableWeatherChannel').checked = !!cfg.EnableWeatherChannel;
                    view.querySelector('#chkEnableClosedCaptions608').checked = !!cfg.EnableClosedCaptions608;
                    if (view.querySelector('#chkProxyLanguageEnglishOnly')) view.querySelector('#chkProxyLanguageEnglishOnly').checked = !!cfg.ProxyLanguageEnglishOnly;
                    if (view.querySelector('#txtProxyLanguageAllowedLanguages')) view.querySelector('#txtProxyLanguageAllowedLanguages').value = cfg.ProxyLanguageAllowedLanguages || '';
                    if (view.querySelector('#chkProxyLanguageIncludeUnknown')) view.querySelector('#chkProxyLanguageIncludeUnknown').checked = cfg.ProxyLanguageIncludeUnknown !== false;
                }
            }).catch(function () {
                statusEl.textContent = 'Could not apply setup wizard settings.';
            });
        });

        view.querySelector('#btnPreviewWeather').addEventListener('click', function () {
            var statusEl = view.querySelector('#weatherPreviewStatus');
            statusEl.textContent = 'Fetching NOAA/NWS local forecast...';
            var zip = (view.querySelector('#txtDefaultZipCode').value || '').trim();
            var osd = view.querySelector('#selOsdTheme').value || '90s-cable';
                    var wTheme = view.querySelector('#selWeatherThemeMode').value || 'auto';
                    var qParts = [];
                    if (zip) qParts.push('Zip=' + encodeURIComponent(zip));
                    qParts.push('OsdTheme=' + encodeURIComponent(osd));
                    qParts.push('Theme=' + encodeURIComponent(wTheme));
                    var url = ApiClient.getUrl('RightBack/Weather/Current?' + qParts.join('&'));
            ApiClient.getJSON(url).then(function (snap) {
                if (!snap) {
                    statusEl.textContent = 'No weather data returned.';
                    return;
                }
                var label = snap.locationLabel || snap.LocationLabel || zip || 'Local Area';
                var temp = snap.currentTemperature !== undefined ? snap.currentTemperature : snap.CurrentTemperature;
                var unit = snap.temperatureUnit || snap.TemperatureUnit || 'F';
                var cond = snap.shortConditions || snap.ShortConditions || '';
                var msg = snap.statusMessage || snap.StatusMessage || '';
                var themeObj = snap.weatherTheme || snap.WeatherTheme;
                var themeLabel = themeObj ? (' [' + (themeObj.displayName || themeObj.DisplayName || themeObj.id || themeObj.Id) + ']') : '';
                statusEl.textContent = (temp !== null && temp !== undefined)
                    ? (label + ': ' + temp + '°' + unit + ' · ' + cond + themeLabel + ' (' + msg + ')')
                    : (label + themeLabel + ': ' + msg);
            }).catch(function () {
                statusEl.textContent = 'Could not reach /RightBack/Weather/Current.';
            });
        });
    };
});
