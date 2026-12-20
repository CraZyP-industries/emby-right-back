define(['loading'], function (loading) {
    'use strict';

    var pluginId = 'b7d484d4-4e2a-45b2-af81-be8376a07cee';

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
