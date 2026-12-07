using System;
using System.Linq;
using Jellyfin.Data.Enums;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Jellyfin.Plugin.SmartLibraries.Filters;

/// <summary>
/// Shared helpers for the API filters.
/// </summary>
internal static class FilterHelpers
{
    private const string UserIdClaimType = "Jellyfin-UserId";
    private const string AdministratorRole = "Administrator";

    /// <summary>
    /// Returns whether the executing action is one of the given controller actions.
    /// </summary>
    /// <param name="context">The filter context.</param>
    /// <param name="controller">The controller name, without the Controller suffix.</param>
    /// <param name="actions">The action method names.</param>
    /// <returns>True if the action matches.</returns>
    public static bool IsAction(FilterContext context, string controller, params string[] actions)
        => context.ActionDescriptor is ControllerActionDescriptor descriptor
            && string.Equals(descriptor.ControllerName, controller, StringComparison.Ordinal)
            && actions.Contains(descriptor.ActionName, StringComparer.Ordinal);

    /// <summary>
    /// Gets the user the request is for, applying the same rule as the server: a userId argument is only
    /// honoured when it is the authenticated user or the caller is an administrator.
    /// </summary>
    /// <param name="context">The filter context.</param>
    /// <returns>The user id, or null if there is none (e.g. API key requests) or the caller may not act as that user.</returns>
    public static Guid? GetUserId(ActionExecutingContext context)
    {
        var claim = context.HttpContext.User.Claims
            .FirstOrDefault(c => c.Type.Equals(UserIdClaimType, StringComparison.OrdinalIgnoreCase))?.Value;
        Guid? authenticatedUserId = Guid.TryParse(claim, out var claimUserId) && !claimUserId.Equals(Guid.Empty) ? claimUserId : null;

        if (context.ActionArguments.TryGetValue("userId", out var value) && value is Guid userId && !userId.Equals(Guid.Empty))
        {
            if (userId.Equals(authenticatedUserId) || context.HttpContext.User.IsInRole(AdministratorRole))
            {
                return userId;
            }

            return null;
        }

        return authenticatedUserId;
    }

    /// <summary>
    /// Gets a Guid action argument.
    /// </summary>
    /// <param name="context">The filter context.</param>
    /// <param name="name">The argument name.</param>
    /// <returns>The value, or null if absent.</returns>
    public static Guid? GetGuidArgument(ActionExecutingContext context, string name)
        => context.ActionArguments.TryGetValue(name, out var value) && value is Guid guid ? guid : null;

    /// <summary>
    /// Gets the item types to query for a smart library: movies and series, narrowed to whatever types the client asked for.
    /// </summary>
    /// <param name="context">The filter context.</param>
    /// <returns>The item types; empty if the client asked only for types a smart library never contains.</returns>
    public static BaseItemKind[] GetSmartLibraryItemTypes(ActionExecutingContext context)
    {
        BaseItemKind[] smartLibraryTypes = [BaseItemKind.Movie, BaseItemKind.Series];
        if (context.ActionArguments.TryGetValue("includeItemTypes", out var value) && value is BaseItemKind[] { Length: > 0 } requested)
        {
            return smartLibraryTypes.Intersect(requested).ToArray();
        }

        return smartLibraryTypes;
    }
}
