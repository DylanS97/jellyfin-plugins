using System;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Data.Enums;
using Jellyfin.Database.Implementations.Enums;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.SmartLibraries.Filters;

/// <summary>
/// Rewrites <c>/Items</c> requests for a placeholder library into a tag query over the user's movies and series.
/// </summary>
public class ItemsFilter : IAsyncActionFilter
{
    private readonly PlaceholderLibraryService _placeholderLibraryService;

    /// <summary>
    /// Initializes a new instance of the <see cref="ItemsFilter"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    public ItemsFilter(PlaceholderLibraryService placeholderLibraryService)
    {
        _placeholderLibraryService = placeholderLibraryService;
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!FilterHelpers.IsAction(context, "Items", "GetItems", "GetItemsByUserIdLegacy")
            || _placeholderLibraryService.GetByPlaceholderId(FilterHelpers.GetGuidArgument(context, "parentId")) is not { } definition)
        {
            await next().ConfigureAwait(false);
            return;
        }

        var userId = FilterHelpers.GetUserId(context);
        var tags = SmartLibraryVisibility.GetTags(definition);
        var itemTypes = FilterHelpers.GetSmartLibraryItemTypes(context);

        if (!userId.HasValue
            || !SmartLibraryVisibility.IsVisibleTo(definition, userId.Value, DateTime.Now)
            || tags.Length == 0
            || itemTypes.Length == 0)
        {
            context.Result = new OkObjectResult(new QueryResult<BaseItemDto>());
            return;
        }

        context.ActionArguments["parentId"] = null;
        context.ActionArguments["recursive"] = true;
        context.ActionArguments["includeItemTypes"] = itemTypes;
        context.ActionArguments["tags"] = tags;
        context.ActionArguments["collapseBoxSetItems"] = false;
        GroupMoviesBeforeSeries(context);

        await next().ConfigureAwait(false);
    }

    /// <summary>
    /// Prepends an IsFolder sort so movies (not folders) come before series (folders), keeping the client's
    /// own sort within each group. Sort orders are made explicit because the server pairs sortBy and
    /// sortOrder by position, filling any missing orders with the first one.
    /// </summary>
    private static void GroupMoviesBeforeSeries(ActionExecutingContext context)
    {
        var sortBy = context.ActionArguments.TryGetValue("sortBy", out var sortByValue) && sortByValue is ItemSortBy[] s ? s : [];
        var sortOrder = context.ActionArguments.TryGetValue("sortOrder", out var sortOrderValue) && sortOrderValue is SortOrder[] o ? o : [];

        if (sortBy.Length == 0)
        {
            sortBy = [ItemSortBy.SortName];
        }

        var defaultOrder = sortOrder.Length > 0 ? sortOrder[0] : SortOrder.Ascending;
        var orders = sortBy.Select((_, i) => i < sortOrder.Length ? sortOrder[i] : defaultOrder);

        context.ActionArguments["sortBy"] = sortBy.Where(b => b != ItemSortBy.IsFolder).Prepend(ItemSortBy.IsFolder).ToArray();
        context.ActionArguments["sortOrder"] = sortBy
            .Zip(orders)
            .Where(pair => pair.First != ItemSortBy.IsFolder)
            .Select(pair => pair.Second)
            .Prepend(SortOrder.Ascending)
            .ToArray();
    }
}
