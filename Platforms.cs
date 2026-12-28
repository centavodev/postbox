namespace Postbox;

/// <summary>A social platform Postbox knows how to plan for.</summary>
public sealed record Platform(string Key, string Name, int CharLimit);

public static class Platforms
{
    public static readonly IReadOnlyList<Platform> All = new[]
    {
        new Platform("x", "X", 280),
        new Platform("threads", "Threads", 500),
        new Platform("instagram", "Instagram", 2200),
        new Platform("linkedin", "LinkedIn", 3000),
    };

    public static Platform? Find(string key) =>
        All.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Parses a --platform value: a single key, a comma-separated list, or "all".
    /// Returns null (and sets <paramref name="error"/>) for unknown keys.
    /// </summary>
    public static List<string>? Parse(string value, out string? error)
    {
        error = null;
        if (string.Equals(value.Trim(), "all", StringComparison.OrdinalIgnoreCase))
            return All.Select(p => p.Key).ToList();

        var keys = new List<string>();
        foreach (var part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var platform = Find(part);
            if (platform is null)
            {
                error = $"Unknown platform '{part}'. Valid: {string.Join(", ", All.Select(p => p.Key))}, all.";
                return null;
            }
            if (!keys.Contains(platform.Key))
                keys.Add(platform.Key);
        }

        if (keys.Count == 0)
        {
            error = "No platform given. Valid: " + string.Join(", ", All.Select(p => p.Key)) + ", all.";
            return null;
        }
        return keys;
    }
}
