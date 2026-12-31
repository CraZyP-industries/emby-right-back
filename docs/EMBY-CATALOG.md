# Emby Plugin Catalog and self-hosted installs

Back to the [documentation hub](README.md).

This guide covers how to get **We'll Be Right Back** into the Emby Plugin Catalog, and how to share it yourself in the meantime.

- Plugin name: We'll Be Right Back
- Plugin id (GUID): `b7d484d4-4e2a-45b2-af81-be8376a07cee` (never changes, so upgrades stay seamless)
- File: `RightBack.Emby.dll` (one self-contained DLL; `RightBack.Core` is built in)
- Author: CraZyP Productions, MIT license
- Data sheet for the forms below: [`meta/emby-catalog-entry.json`](../meta/emby-catalog-entry.json)

## Important: Emby has no self-hosted repository format

Emby's catalog is run by the Emby team at <https://plugins.emby.tv>. Unlike Jellyfin, Emby does **not** read a `manifest.json` from a repository URL you host yourself. So there are two honest ways to ship the plugin today:

1. **Self-hosted (works now):** attach `RightBack.Emby.dll` to a GitHub Release and tell users to copy it into Emby's `plugins/` folder (see the README install steps). Updates are manual.
2. **Emby catalog (needs Emby's OK):** follow the steps below. Users then install and update from Dashboard > Plugins > Catalog.

The Jellyfin host ships its own repository manifest at [`meta/jellyfin-manifest.json`](../meta/jellyfin-manifest.json). That file is for Jellyfin. It is not needed for Emby.

## Submitting to the Emby catalog

Based on Emby's developer guide (<https://dev.emby.media/doc/plugins/dev/Getting-your-plug-in-in-the-catalog.html>):

1. **Introduce the plugin** in the Emby Plugins forum with the DLL attached. Say what it does, and ask for testers.
2. **Build some community interest.** The Emby team wants a plugin that people already use and that is stable.
3. **Ask for a developer id** (send a private message to the Emby team, or post in the developer forum).
4. **Create the package** at <https://plugins.emby.tv/admin/packages.html> with the values from `meta/emby-catalog-entry.json`:
   - Name, GUID, short description and overview (HTML)
   - Website and source links
   - A 16:9 thumbnail and one or more preview images (ready in `meta/assets/`)
   - Target System: `Server`. Package Type: `Userinstalled`. Category: `Live TV`
   - Target File Name: `RightBack.Emby.dll`
5. **Add a version.** Use the exact assembly version (`1.15.10.0`), the release class (Dev, Beta or Release), the changelog text, the required server version (`4.8.0.0`) and upload the DLL.

### Before you submit

- **Development policy.** Emby's policy forbids scraping sites that have not agreed to it and breaking a data source's terms (<https://dev.emby.media/doc/plugins/dev/Development-Policy.html>). We'll Be Right Back does not scrape. Review the optional FAST / IPTV source list and any logos you bundle against the policy first.
- **Optional FAST / IPTV catalog.** The 12 built-in FAST/IPTV catalog entries are optional and off by default (`EnabledCatalogSourceIds` is empty). They point to third-party community playlists. You can ignore them, or supply your own URLs with `M3uProxySourcesJson`.
- **Safe defaults.** `DryRunPreviewOnly` is on by default, so a fresh install never writes chapter marks until the user turns it off. Consider turning `EnableDebugEndpoints` off by default for the public build.
- **Keep the id.** Never change the plugin GUID or the `RightBack.Emby.dll` file name.

## Keeping the metadata in sync

These must always agree (unit tests check them):

| Where | What |
| --- | --- |
| `src/RightBack.Emby/RightBack.Emby.csproj` and `src/RightBack.Core/RightBack.Core.csproj` | `Version` / `AssemblyVersion` / `FileVersion` |
| `src/RightBack.Emby/Plugin.cs` | `Name`, `Description`, `Id` |
| `meta/emby-catalog-entry.json` | `version`, `guid`, `name`, `targetFileName` |
| `CHANGELOG.md` | newest `## x.y.z` heading |

## Releasing a new version

1. Bump the version in both `.csproj` files and in `meta/emby-catalog-entry.json`.
2. Add the changelog entry.
3. `dotnet build src/RightBack.Emby/RightBack.Emby.csproj -c Release --no-incremental` and `dotnet test`.
4. Attach `RightBack.Emby.dll` (with its SHA256) to a GitHub Release.
5. If the plugin is in the catalog, add the new version there too.
