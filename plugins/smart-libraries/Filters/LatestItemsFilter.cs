using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Entities;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLibraries.Models;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Controller.Dto;
using MediaBrowser.Controller.Entities;
using MediaBrowser.Controller.Entities.Audio;
using MediaBrowser.Controller.Entities.Movies;
using MediaBrowser.Controller.Entities.TV;
using MediaBrowser.Controller.Library;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Entities;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.SmartLibraries.Filters;

/// <summary>
/// Answers <c>/Items/Latest</c> for a placeholder library with the most recently added matching movies and series,
/// and keeps those items out of the other libraries' Latest rows while the smart library is shown.
/// </summary>
public class LatestItemsFilter : IAsyncActionFilter
{
    private const int DefaultLimit = 20;

    // Upper bound on how many latest entries are fetched to fill a row after smart library items are removed.
    private const int MaxFetchLimit = 1000;

    private readonly PlaceholderLibraryService _placeholderLibraryService;
    private readonly ILibraryManager _libraryManager;
    private readonly IUserManager _userManager;
    private readonly IUserViewManager _userViewManager;
    private readonly IDtoService _dtoService;

    /// <summary>
    /// Initializes a new instance of the <see cref="LatestItemsFilter"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    /// <param name="libraryManager">Instance of the <see cref="ILibraryManager"/> interface.</param>
    /// <param name="userManager">Instance of the <see cref="IUserManager"/> interface.</param>
    /// <param name="userViewManager">Instance of the <see cref="IUserViewManager"/> interface.</param>
    /// <param name="dtoService">Instance of the <see cref="IDtoService"/> interface.</param>
    public LatestItemsFilter(
        PlaceholderLibraryService placeholderLibraryService,
        ILibraryManager libraryManager,
        IUserManager userManager,
        IUserViewManager userViewManager,
        IDtoService dtoService)
    {
        _placeholderLibraryService = placeholderLibraryService;
        _libraryManager = libraryManager;
        _userManager = userManager;
        _userViewManager = userViewManager;
        _dtoService = dtoService;
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!FilterHelpers.IsAction(context, "UserLibrary", "GetLatestMedia", "GetLatestMediaLegacy"))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var parentId = FilterHelpers.GetGuidArgument(context, "parentId");
        var userId = FilterHelpers.GetUserId(context);
        var user = userId.HasValue ? _userManager.GetUserById(userId.Value) : null;

        if (_placeholderLibraryService.GetByPlaceholderId(parentId) is { } definition)
        {
            context.Result = new OkObjectResult(GetSmartLibraryLatest(context, definition, user));
            return;
        }

        // Only per-library rows are filtered; a Latest request without a parent spans every library and has no duplicates.
        var excludedTags = user is not null && parentId.HasValue && !parentId.Value.Equals(Guid.Empty)
            ? GetTagsShownInSmartLibraryRows(user)
            : [];

        if (excludedTags.Count == 0)
        {
            await next().ConfigureAwait(false);
            return;
        }

        context.Result = new OkObjectResult(GetLatestExcludingTags(context, parentId!.Value, user!, excludedTags));
    }

    private static int GetLimit(ActionExecutingContext context)
        => context.ActionArguments.TryGetValue("limit", out var limitValue) && limitValue is int l ? l : DefaultLimit;

    private static bool? GetIsPlayed(ActionExecutingContext context, User user)
    {
        var isPlayed = context.ActionArguments.TryGetValue("isPlayed", out var isPlayedValue) ? isPlayedValue as bool? : null;
        return !isPlayed.HasValue && user.HidePlayedInLatest ? false : isPlayed;
    }

    /// <summary>
    /// Returns whether a latest entry is a movie or series (or an episode of one) with one of the given tags.
    /// </summary>
    private static bool HasAnyTag(Tuple<BaseItem, List<BaseItem>> entry, HashSet<string> tags)
    {
        var item = entry.Item1 ?? entry.Item2[0];
        BaseItem? libraryItem = item switch
        {
            Episode episode => episode.Series,
            Season season => season.Series,
            _ => item,
        };

        return libraryItem is Movie or Series && libraryItem.Tags.Any(tags.Contains);
    }

    private static DtoOptions GetDtoOptions(ActionExecutingContext context)
    {
        var args = context.ActionArguments;
        var dtoOptions = new DtoOptions
        {
            Fields = args.TryGetValue("fields", out var fields) && fields is ItemFields[] f ? f : [],
            EnableImages = !args.TryGetValue("enableImages", out var enableImages) || enableImages as bool? != false,
        };

        if (args.TryGetValue("imageTypeLimit", out var imageTypeLimit) && imageTypeLimit is int limit)
        {
            dtoOptions.ImageTypeLimit = limit;
        }

        if (args.TryGetValue("enableUserData", out var enableUserData) && enableUserData is bool userData)
        {
            dtoOptions.EnableUserData = userData;
        }

        if (args.TryGetValue("enableImageTypes", out var imageTypes) && imageTypes is ImageType[] { Length: > 0 } types)
        {
            dtoOptions.ImageTypes = types;
        }

        return dtoOptions;
    }

    private IReadOnlyList<BaseItemDto> GetSmartLibraryLatest(ActionExecutingContext context, SmartLibraryDefinition definition, User? user)
    {
        var tags = SmartLibraryVisibility.GetTags(definition);
        var itemTypes = FilterHelpers.GetSmartLibraryItemTypes(context);

        if (user is null
            || !SmartLibraryVisibility.IsVisibleTo(definition, user.Id, DateTime.Now)
            || tags.Length == 0
            || itemTypes.Length == 0)
        {
            return [];
        }

        var dtoOptions = GetDtoOptions(context);
        var items = _libraryManager.GetItemList(new InternalItemsQuery(user)
        {
            IncludeItemTypes = itemTypes,
            Tags = tags,
            Recursive = true,
            IsPlayed = GetIsPlayed(context, user),
            Limit = GetLimit(context),
            OrderBy = [(ItemSortBy.DateCreated, SortOrder.Descending)],
            DtoOptions = dtoOptions,
        });

        return _dtoService.GetBaseItemDtos(items, dtoOptions, user);
    }

    /// <summary>
    /// Gets the tags of the smart libraries whose own Latest row the user can currently see. Items with these tags
    /// are left out of other libraries' rows; a smart library the user has hidden from the home screen or from
    /// My Media is not counted, so its items still appear in their own library's row.
    /// </summary>
    private HashSet<string> GetTagsShownInSmartLibraryRows(User user)
    {
        var hiddenLibraryIds = user.GetPreferenceValues<Guid>(PreferenceKind.LatestItemExcludes)
            .Concat(user.GetPreferenceValues<Guid>(PreferenceKind.MyMediaExcludes))
            .ToHashSet();
        var now = DateTime.Now;

        return PlaceholderLibraryService.Definitions
            .Where(d => SmartLibraryVisibility.IsVisibleTo(d, user.Id, now)
                && _placeholderLibraryService.GetPlaceholderId(d.Id) is { } placeholderId
                && !hiddenLibraryIds.Contains(placeholderId))
            .SelectMany(SmartLibraryVisibility.GetTags)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Builds a library's Latest row the same way the server does, minus entries with any of the given tags.
    /// More entries are fetched as needed so the row is still filled up to the requested limit.
    /// </summary>
    private IReadOnlyList<BaseItemDto> GetLatestExcludingTags(ActionExecutingContext context, Guid parentId, User user, HashSet<string> excludedTags)
    {
        var limit = GetLimit(context);
        var dtoOptions = GetDtoOptions(context);
        var query = new LatestItemsQuery
        {
            GroupItems = !context.ActionArguments.TryGetValue("groupItems", out var groupItems) || groupItems as bool? != false,
            IncludeItemTypes = context.ActionArguments.TryGetValue("includeItemTypes", out var types) && types is BaseItemKind[] t ? t : [],
            IsPlayed = GetIsPlayed(context, user),
            ParentId = parentId,
            User = user,
        };

        List<Tuple<BaseItem, List<BaseItem>>> entries;
        var fetchLimit = limit;
        while (true)
        {
            query.Limit = fetchLimit;
            var latest = _userViewManager.GetLatestItems(query, dtoOptions);
            entries = latest.Where(e => !HasAnyTag(e, excludedTags)).Take(limit).ToList();

            if (entries.Count >= limit || latest.Count < fetchLimit || fetchLimit >= MaxFetchLimit)
            {
                break;
            }

            fetchLimit = Math.Min(fetchLimit * 2, MaxFetchLimit);
        }

        // Same as UserLibraryController.GetLatestMedia: a group of several items is shown as its container.
        var items = new BaseItem[entries.Count];
        var childCounts = new int[entries.Count];
        for (var i = 0; i < entries.Count; i++)
        {
            var (container, children) = entries[i];
            items[i] = children[0];

            if (container is not null && (children.Count > 1 || container is MusicAlbum))
            {
                items[i] = container;
                childCounts[i] = children.Count;
            }
        }

        // GetLatestItems already applied the user's access rules.
        var dtos = _dtoService.GetBaseItemDtos(items, dtoOptions, user, skipVisibilityCheck: true);
        for (var i = 0; i < dtos.Count; i++)
        {
            if (childCounts[i] > 0)
            {
                dtos[i].ChildCount = childCounts[i];
            }
        }

        return dtos;
    }
}
