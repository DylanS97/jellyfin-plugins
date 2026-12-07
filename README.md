# Jellyfin plugins

Jellyfin plugins by DylanS97, published from one plugin repository.

## Install

In Jellyfin, go to **Dashboard → Plugins → Repositories**, add this repository URL, then install the
plugins from the catalog:

```
https://raw.githubusercontent.com/DylanS97/jellyfin-plugins/main/manifest.json
```

## Plugins

| Plugin | Folder | Jellyfin |
|---|---|---|
| JellySeerr Integration | [`plugins/jellyseerr-integration`](plugins/jellyseerr-integration) | 10.11 |
| User Themes | [`plugins/user-themes`](plugins/user-themes) | 12.0 |
| Smart Libraries | [`plugins/smart-libraries`](plugins/smart-libraries) | 12.0 |

## Releasing

Bump `version` in a plugin's `build.yaml` and push to `main`. The
[release workflow](.github/workflows/release.yaml) builds every plugin whose `build.yaml` version is not yet
listed in `manifest.json`, publishes a GitHub release tagged `<folder>-v<version>` with `<folder>_<version>.zip`,
and commits the new version to `manifest.json`. Pushes that don't bump a version release nothing.

Check what would be released with:

```
python3 .github/scripts/release.py --dry-run
```

## Adding a plugin

1. Create `plugins/<folder>/` with the plugin's `.csproj` and source. `Directory.Build.props` and
   `stylecop.json` at the repository root apply to every plugin; reference the stylecop file with
   `<AdditionalFiles Include="..\..\stylecop.json" />`. Add a `global.json` in the folder if the plugin needs a
   specific .NET SDK.
2. Add `plugins/<folder>/build.yaml` with `name`, `guid`, `version`, `targetAbi`, `framework`, `overview`,
   `description`, `category`, `owner` and `artifacts` (the DLLs to ship), as in the existing plugins.
3. Add an entry to `manifest.json` with the same `guid`, `name`, `description`, `overview`, `owner` and
   `category`, and `"versions": []`. The first push then releases the plugin.
4. If the plugin needs a .NET SDK the workflow doesn't install yet, add it to `dotnet-version` in the workflow.
