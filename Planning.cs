using System.Globalization;

namespace Postbox;

/// <summary>
/// Pure planning helpers: natural dates, next free slot, defaults, and
/// numbered/id lookup. No Console dependencies — reusable from a future UI.
/// </summary>
public static class Planning
{
    /// <summary>Default platform set when the user doesn't pick: everywhere.</summary>
    public static List<string> DefaultPlatforms() => Platforms.All.Select(p => p.Key).ToList();

    /// <summary>Upcoming (unposted) posts in the one deterministic order used for numbering.</summary>
    public static List<Post> UpcomingSorted(IEnumerable<Post> posts) =>
        posts.Where(p => !p.IsPosted)
             .OrderBy(p => p.ScheduledAt ?? DateTime.MaxValue)
             .ThenBy(p => p.CreatedAt)
             .ToList();

    /// <summary>
    /// Resolves a user token to a post: a 1-based number from the upcoming
    /// listing, an exact id, or a unique id prefix.
    /// </summary>
    public static Post? Resolve(IEnumerable<Post> posts, string token, out string? error)
    {
        error = null;
        var all = posts.ToList();
        if (int.TryParse(token, out var number) && number > 0)
        {
            var upcoming = UpcomingSorted(all);
            if (number <= upcoming.Count)
                return upcoming[number - 1];
            error = $"There's no post #{number} — only {upcoming.Count} upcoming. Run `postbox list` to see the numbers.";
            return null;
        }

        var matches = all.Where(p => p.Id.StartsWith(token, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => Fail($"No post matches '{token}'. Run `postbox list` and use its number (like 2) or id.", out error),
            _ => Fail($"'{token}' matches {matches.Count} posts. Use the list number or more id characters.", out error),
        };

        static Post? Fail(string message, out string? err)
        {
            err = message;
            return null;
        }
    }

    /// <summary>
    /// Next free posting slot: tomorrow 09:00 local, stepping forward an hour
    /// at a time past hours already occupied by scheduled unposted posts.
    /// </summary>
    public static DateTime NextFreeSlot(IEnumerable<Post> posts, DateTime now)
    {
        var occupied = posts
            .Where(p => !p.IsPosted && p.ScheduledAt.HasValue)
            .Select(p => TruncateToHour(p.ScheduledAt!.Value))
            .ToHashSet();
        var slot = now.Date.AddDays(1).AddHours(9);
        while (occupied.Contains(slot))
            slot = slot.AddHours(1);
        return slot;
    }

    private static DateTime TruncateToHour(DateTime value) =>
        new(value.Year, value.Month, value.Day, value.Hour, 0, 0);

    /// <summary>
    /// Parses ISO ("2026-12-29 18:00", "2026-12-29") and natural dates:
    /// "today", "tomorrow", "tonight", weekday names ("friday", "fri 18:30"),
    /// each with an optional time ("9am", "9:30am", "18:30", "at 6pm"),
    /// plus "in 2 hours" / "in 3 days". Defaults: 09:00, tonight 18:00.
    /// </summary>
    public static bool TryParseWhen(string value, DateTime now, out DateTime result)
    {
        result = default;
        var text = value.Trim().ToLowerInvariant();
        if (text.Length == 0) return false;

        if (DateTime.TryParseExact(text,
                new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "yyyy-MM-dd" },
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out result))
            return true;

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();

        // "in 2 hours" / "in 3 days" / "in 30 minutes"
        if (parts.Count == 3 && parts[0] == "in" && int.TryParse(parts[1], out var amount))
        {
            result = parts[2] switch
            {
                "minute" or "minutes" or "min" => now.AddMinutes(amount),
                "hour" or "hours" => now.AddHours(amount),
                "day" or "days" => now.AddDays(amount),
                _ => default,
            };
            return result != default;
        }

        // Optional trailing time: "9am", "9:30pm", "18:30", optionally after "at".
        var time = (Hour: 9, Minute: 0);
        var hasTime = false;
        if (parts.Count >= 2 && parts[^2] == "at" && TryParseTime(parts[^1], out time))
        {
            hasTime = true;
            parts.RemoveRange(parts.Count - 2, 2);
        }
        else if (parts.Count >= 2 && TryParseTime(parts[^1], out time))
        {
            hasTime = true;
            parts.RemoveAt(parts.Count - 1);
        }

        if (parts.Count != 1) return false;
        var day = parts[0];

        DateTime date;
        switch (day)
        {
            case "today":
                date = now.Date;
                break;
            case "tomorrow":
                date = now.Date.AddDays(1);
                break;
            case "tonight":
                date = now.Date;
                if (!hasTime) time = (18, 0);
                break;
            default:
                if (!TryParseWeekday(day, out var weekday)) return false;
                var daysAhead = ((int)weekday - (int)now.DayOfWeek + 7) % 7;
                date = now.Date.AddDays(daysAhead);
                // Same weekday but the time already passed -> next week.
                if (daysAhead == 0 && date.AddHours(time.Hour).AddMinutes(time.Minute) <= now)
                    date = date.AddDays(7);
                break;
        }

        result = date.AddHours(time.Hour).AddMinutes(time.Minute);
        return true;
    }

    private static bool TryParseWeekday(string value, out DayOfWeek weekday)
    {
        weekday = default;
        foreach (var day in Enum.GetValues<DayOfWeek>())
        {
            var name = day.ToString().ToLowerInvariant();
            if (value == name || value == name[..3])
            {
                weekday = day;
                return true;
            }
        }
        return false;
    }

    private static bool TryParseTime(string value, out (int Hour, int Minute) time)
    {
        time = default;
        var text = value.Trim();
        var pm = text.EndsWith("pm", StringComparison.Ordinal);
        var am = text.EndsWith("am", StringComparison.Ordinal);
        if (pm || am) text = text[..^2];

        var bits = text.Split(':');
        if (bits.Length is < 1 or > 2) return false;
        if (!int.TryParse(bits[0], out var hour)) return false;
        var minute = 0;
        if (bits.Length == 2 && !int.TryParse(bits[1], out minute)) return false;
        if (minute is < 0 or > 59) return false;

        if (am || pm)
        {
            if (hour is < 1 or > 12) return false;
            if (pm && hour != 12) hour += 12;
            if (am && hour == 12) hour = 0;
        }
        else if (hour is < 0 or > 23)
        {
            return false;
        }

        time = (hour, minute);
        return true;
    }
}
