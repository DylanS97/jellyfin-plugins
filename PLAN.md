# Smart Libraries plugin — implementation plan

**Status (2026-10-10):** phases 0–4 implemented; phase 1 spike passed. Awaiting
full testing of v1.0.0.4 on the 12.1 server (1.0.0.1–1.0.0.3 were test installs).

Records the design agreed during collaborative planning (2026-10-10). Nothing here
is new architecture; if implementation exposes an unresolved decision, stop and
raise it rather than deciding in code.

## Requirements

- Admin defines named smart libraries (e.g. "Halloween", "Christmas"), each with:
  - enabled flag
  - one or more tags — an item matches if it has **any** of them
  - optional **yearly recurring** visibility window (month/day → month/day,
    may wrap the year end, e.g. Dec 15 – Jan 6)
  - optional list of users — empty means all users
- Content: **Movies and Series only**, matched at **series level** (tagged
  episodes are out of scope for v1).
- Must appear as a top-level library on **all clients**: web, official
  Android/iOS apps, Android TV / Fire TV, Swiftfin.
- Home-screen "Latest in <library>" row shows recently added matching items.
- Each library has a **cover image** (the tile in My Media / Android TV / Swiftfin).
  An admin can upload one; otherwise it defaults to artwork from one of the
  library's matching items, rotated daily. (The small glyph in the web side menu /
  app bar is chosen by the client from the library type and can't be customised.)
- Renaming a smart library renames its placeholder library.
- While a smart library is visible to a user, its matching items are **left out of
  the other libraries' "Latest in <library>" rows** (e.g. a new Halloween movie shows
  under Latest in Halloween, not also under Latest in Movies). Added 2026-10-24.

## Approach

A **placeholder library + API filters** design:

1. For each smart library the plugin creates a real, **empty** Jellyfin library
   (`mixed` type) whose only path is an empty folder under the plugin's data
   directory. Because it is a real library it appears in `/UserViews`, which every
   client uses to build its library menu.
2. Server-side MVC action filters (same technique Jellyfin Enhanced uses):
   - **`/UserViews`** — remove the placeholder from the response when the smart
     library is disabled, outside its window, or not assigned to the requesting user.
   - **`/Items` with `ParentId` = placeholder** — rewrite into a recursive
     `Movie,Series` query on the smart library's tags, executed as the requesting
     user (so library access and parental controls still apply). Client sort,
     paging and other filters are kept. If the library is not currently visible,
     return an empty result.
   - **`/Items/Latest` with `ParentId` = placeholder** — return recently added
     matching items.
   - **`/Items/Latest` with any other `ParentId`** — when the user can currently see
     one or more smart libraries, build the row via `IUserViewManager.GetLatestItems`
     (as the server does) and drop entries whose movie/series has one of those
     libraries' tags, fetching more entries as needed to keep the row full. A smart
     library the user has hidden from home ("Latest" excludes) or My Media doesn't
     count, so its items stay in their own library's row. Requests with no
     `ParentId` are untouched (no duplicates there).
3. Items stay the real library items, so watched/resume state is shared and
   nothing is duplicated.

## Decisions added after the spike (2026-10-10)

- **Spike gate passed** on web, Android TV and Swiftfin. No extra `parentId`
  endpoints are rewritten — only `/Items` and `/Items/Latest`. The spike's logging
  filter is removed.
- **Cover image:** upload in the plugin config page (stored in the plugin data
  folder, applied as the placeholder's Primary image). With no upload, a scheduled
  task picks a random matching item **daily** and copies its **Thumb** (fallback
  **Backdrop**) image. Frequency is changeable via Jellyfin's Scheduled Tasks.
- **Rename allowed.** Jellyfin renames a library by moving its folder, which gives
  it a new item id, so per-user library ordering / "hide from home" settings for it
  reset (same as a native rename). The plugin re-applies the cover image after a rename.


- Placeholder library is named after the smart library; renaming the smart library
  renames the placeholder.
- Schedules use **server local time**, both start and end dates inclusive. No schedule
  ⇒ always visible while enabled. A Feb 29 boundary is treated as Feb 28 in non-leap years.
- Admins follow the same visibility rules; preview happens in the config page.
- Tag matching follows Jellyfin's native behaviour (expected case-insensitive; the
  spike confirms this).
- Smart library definitions live in the plugin's XML configuration (same pattern
  as email-prompt-plugin).
- The plugin only ever creates or removes libraries whose path is under its own
  data folder. It never touches other libraries.
- Build against **Jellyfin.Controller / Jellyfin.Model 12.1.0** (matches the
  running server; 12.2.0 exists but could reference APIs absent from 12.1),
  `net10.0`, `targetAbi 12.0.0.0`.
- The default cover image only picks items that **every user the library is
  assigned to** can see (all users if the list is empty), so restricted users don't
  get artwork from content their parental controls hide.
- Upgrading from the spike build removes the spike's "Halloween" placeholder;
  smart libraries are then created in the new config page.
- Release manifest URL assumes the GitHub repo will be `DylanS97/smart-library-plugin`.
- No unit-test project: email-prompt-plugin has none. Verification is manual
  against the 12.1 server (see checklists). Adding one is a separate decision.

## Out of scope

- Episode-level tag matching / "only Halloween episodes when opened from Halloween".
- Making email-prompt-plugin officially 12.x-compatible (Jellyfin states 10.11
  builds don't load on 12; it likely works only because it avoids changed APIs —
  test separately).
- Creating the GitHub remote (done by you when ready).

---

## Phase 0 — Scaffold

Mirror email-prompt-plugin conventions, updated for 12.x.

- `git init`, `.gitignore` (copy from email-prompt-plugin).
- `Jellyfin.Plugin.SmartLibraries.csproj`: `net10.0`, nullable, docs,
  TreatWarningsAsErrors, same `NoWarn`, StyleCop + SerilogAnalyzer, Jellyfin
  packages 12.1.0 with `ExcludeAssets=runtime`, embedded `Configuration/configPage.html`.
- `Directory.Build.props`, `stylecop.json`, `LICENSE` (GPLv3, as in the sibling plugin).
- `Plugin.cs` (`BasePlugin<PluginConfiguration>`, `IHasWebPages`, new GUID),
  `PluginServiceRegistrator.cs`, `Configuration/PluginConfiguration.cs`.
- Confirm `dotnet build` passes with .NET 10 SDK.

## Phase 1 — Spike (gate)

Hardcoded single smart library (name "Halloween", tag `halloween`, visible to all,
no schedule) to prove the mechanism before building anything else.

- `Services/PlaceholderLibraryService` — on startup, ensure the placeholder
  library exists (`ILibraryManager.AddVirtualFolder`, `CollectionTypeOptions.mixed`,
  empty folder `<DataPath>/smart-libraries/<smartLibraryId>`); resolve its item id.
- `Filters/UserViewsFilter` (`IAsyncActionFilter`, matched on controller/action) —
  post-execution, drop the placeholder from the `QueryResult<BaseItemDto>`
  (toggle via a hardcoded flag to prove hiding works).
- `Filters/ItemsFilter` — pre-execution on `GetItems` (`GET /Items`) and the legacy
  `GetItemsByUserIdLegacy` (`/Users/{userId}/Items` — still in 12.1 but hidden from the
  published API docs; same for `/Users/{userId}/Views` and `/Users/{userId}/Items/Latest`),
  when `parentId` is the placeholder:
  clear `parentId`, set `recursive=true`, `includeItemTypes` = `[Movie, Series]`
  intersected with any types the client sent, `tags=[…]`, and
  `collapseBoxSetItems=false` (so tagged movies aren't folded into their BoxSet).
- `Filters/LatestItemsFilter` — when `/Items/Latest` targets the placeholder,
  short-circuit with a tag query sorted by `DateCreated` desc, honouring `limit`,
  converted via `IDtoService` for the requesting user.
- Register filters via `serviceCollection.Configure<MvcOptions>(o => o.Filters.AddService<T>())`.
- Filters resolve the user from the authenticated request, not the `userId`
  query parameter — it is optional on `/UserViews`, `/Items` and `/Items/Latest` in 12.x.
- Temporary logging filter: log every request whose `parentId` is the placeholder,
  so we see which of the other `parentId` endpoints each client actually calls
  (`/Items/Filters`, `/Items/Filters2`, `/Genres`, `/Studios`, `/Persons`, `/Years`,
  `/UserItems/Resume`, `/Shows/NextUp`, `/Shows/Upcoming`,
  `/Movies/Recommendations`, `/Search/Hints`).

**Spike checklist** — run on the 12.1 server in **web**, **Android TV / Fire TV**
and **Swiftfin** (official mobile apps follow web):

- [ ] "Halloween" appears in the library menu / My Media
- [ ] Opening it lists exactly the tagged movies and series (mixed together)
- [ ] Sorting, paging/scrolling work
- [ ] Opening a series shows its normal seasons/episodes
- [ ] Playing an item updates watched/resume state on the original item
- [ ] "Latest in Halloween" home row shows tagged items
- [ ] Hiding flag removes it from the menu on all three clients
- [ ] Tag match is case-insensitive
- [ ] Tagged movies that belong to a collection still show individually
- [ ] Note how each client renders a `mixed` library. Its view DTO has no
      `CollectionType`: `mixed` exists only in `CollectionTypeOptions`, not `CollectionType`
- [ ] Record which other `parentId` endpoints each client hits (logging filter)

**Gate:** review results together. If any client can't be made to work, return
to discovery before Phase 2. At the gate, also decide which of the logged
`parentId` endpoints to rewrite (only ones a client actually calls); those rewrites
join Phase 2. Unrewritten endpoints return empty results for the placeholder.

## Phase 2 — Configuration, visibility, library sync

- `Models/SmartLibraryDefinition`: `Id`, `Name`, `Enabled`, `Tags[]`,
  `ScheduleEnabled`, `StartMonth/StartDay`, `EndMonth/EndDay`, `UserIds[]`.
- `PluginConfiguration.SmartLibraries` list replaces the spike's hardcoded values.
- `Services/VisibilityService.IsVisible(definition, userId, now)` — enabled,
  user list (empty = all), yearly window with year-end wrap.
- `Services/PlaceholderLibraryService` extended to **reconcile** on startup and on
  plugin `ConfigurationChanged`: create missing placeholders, rename changed ones,
  remove placeholders whose smart library was deleted (only paths under the
  plugin's data folder).
- Filters look up the smart library by placeholder id (cached map, rebuilt on reconcile).
- Validate names on save: trimmed (library names can't have leading or trailing
  whitespace) and unique against existing libraries. A rename to an existing
  name fails with 409.

- `Services/LibraryImageService`: apply uploaded image, or pick a random eligible
  matching item's Thumb/Backdrop; applied on create/rename and by
  `Tasks/RotateLibraryImagesTask` (daily trigger).
- `Api/SmartLibrariesController` (admin only): status (placeholder id, visible
  now, custom image yes/no), upload/delete custom image.

## Phase 3 — Config page

`Configuration/configPage.html` (same style as email-prompt-plugin):

- List of smart libraries with enabled toggle, add / edit / delete.
- Edit form: name; tag multi-select populated from existing tags on movies and
  series (`/Items/Filters` scoped to `Movie,Series`); optional schedule
  (month/day start and end); user multi-select (`/Users`, empty = all).
- Shows whether each library is currently visible (uses the same rules).
- Cover image: preview, upload, remove (revert to rotating default).

**Checklist:** create Halloween + Christmas; edit tags; rename; delete
(placeholder removed); schedule inside/outside today's date; wrap-around window;
user restriction (visible to one user only); disable toggle.

## Phase 4 — Release pipeline

- `build.yaml` (`targetAbi: "12.0.0.0"`, `framework: "net10.0"`, category, changelog),
  `manifest.json`.
- `.github/workflows/release.yaml` mirroring email-prompt-plugin: .NET 10 SDK,
  build with version from `build.yaml`, zip + md5, update `manifest.json` with
  `targetAbi 12.0.0.0`, create GitHub release.
