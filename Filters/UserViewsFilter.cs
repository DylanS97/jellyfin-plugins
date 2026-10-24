using System;
using System.Linq;
using System.Threading.Tasks;
using Jellyfin.Plugin.SmartLibraries.Services;
using MediaBrowser.Model.Dto;
using MediaBrowser.Model.Querying;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.SmartLibraries.Filters;

/// <summary>
/// Removes placeholder libraries from <c>/UserViews</c> when they should not be shown to the user.
/// </summary>
public class UserViewsFilter : IAsyncActionFilter
{
    private readonly PlaceholderLibraryService _placeholderLibraryService;

    /// <summary>
    /// Initializes a new instance of the <see cref="UserViewsFilter"/> class.
    /// </summary>
    /// <param name="placeholderLibraryService">Instance of the <see cref="PlaceholderLibraryService"/> class.</param>
    public UserViewsFilter(PlaceholderLibraryService placeholderLibraryService)
    {
        _placeholderLibraryService = placeholderLibraryService;
    }

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!FilterHelpers.IsAction(context, "UserViews", "GetUserViews", "GetUserViewsLegacy"))
        {
            await next().ConfigureAwait(false);
            return;
        }

        var userId = FilterHelpers.GetUserId(context);
        var executed = await next().ConfigureAwait(false);

        if (userId.HasValue && executed.Result is ObjectResult { Value: QueryResult<BaseItemDto> result } objectResult)
        {
            var now = DateTime.Now;
            var views = result.Items
                .Where(i => _placeholderLibraryService.GetByPlaceholderId(i.Id) is not { } definition
                    || SmartLibraryVisibility.IsVisibleTo(definition, userId.Value, now))
                .ToList();

            if (views.Count != result.Items.Count)
            {
                objectResult.Value = new QueryResult<BaseItemDto>(views);
            }
        }
    }
}
