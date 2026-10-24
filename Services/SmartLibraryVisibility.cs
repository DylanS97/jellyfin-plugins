using System;
using System.Linq;
using Jellyfin.Plugin.SmartLibraries.Models;

namespace Jellyfin.Plugin.SmartLibraries.Services;

/// <summary>
/// Decides whether a smart library is shown.
/// </summary>
public static class SmartLibraryVisibility
{
    /// <summary>
    /// Returns whether the library is shown to the given user at the given (server local) time.
    /// </summary>
    /// <param name="definition">The smart library.</param>
    /// <param name="userId">The user id.</param>
    /// <param name="now">The current server local time.</param>
    /// <returns>True if the library is shown.</returns>
    public static bool IsVisibleTo(SmartLibraryDefinition definition, Guid userId, DateTime now)
        => IsActive(definition, now)
            && (definition.UserIds.Length == 0 || definition.UserIds.Contains(userId));

    /// <summary>
    /// Returns whether the library is enabled and inside its visibility window, ignoring the user list.
    /// </summary>
    /// <param name="definition">The smart library.</param>
    /// <param name="now">The current server local time.</param>
    /// <returns>True if the library is active.</returns>
    public static bool IsActive(SmartLibraryDefinition definition, DateTime now)
        => definition.Enabled && IsInWindow(definition, now);

    /// <summary>
    /// Gets the library's tags, trimmed and without blanks.
    /// </summary>
    /// <param name="definition">The smart library.</param>
    /// <returns>The tags.</returns>
    public static string[] GetTags(SmartLibraryDefinition definition)
        => definition.Tags
            .Select(t => t.Trim())
            .Where(t => t.Length > 0)
            .ToArray();

    private static bool IsInWindow(SmartLibraryDefinition definition, DateTime now)
    {
        if (!definition.ScheduleEnabled)
        {
            return true;
        }

        var today = (now.Month * 100) + now.Day;
        var start = ToOrdinal(definition.StartMonth, definition.StartDay, now.Year);
        var end = ToOrdinal(definition.EndMonth, definition.EndDay, now.Year);

        // A window such as Dec 15 - Jan 6 wraps the year end.
        return start <= end
            ? today >= start && today <= end
            : today >= start || today <= end;
    }

    private static int ToOrdinal(int month, int day, int year)
    {
        // Feb 29 is treated as Feb 28 in non-leap years.
        if (month == 2 && day == 29 && !DateTime.IsLeapYear(year))
        {
            day = 28;
        }

        return (month * 100) + day;
    }
}
