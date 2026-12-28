using System.Globalization;
using System.Text;

namespace Postbox;

/// <summary>
/// Shared text/export/seed helpers used by both the CLI and the Blazor GUI,
/// so the two front-ends can never drift apart. No Console/UI dependencies.
/// </summary>
public static class PostText
{
    /// <summary>Post text with hashtags appended, ready to paste.</summary>
    public static string FullText(Post post) =>
        post.Tags.Count == 0
            ? post.Text
            : post.Text + "\n\n" + string.Join(' ', post.Tags.Select(t => "#" + t));

    /// <summary>Full text for a not-yet-saved draft (live preview in the GUI).</summary>
    public static string FullText(string text, IEnumerable<string> tags)
    {
        var list = tags.ToList();
        return list.Count == 0
            ? text
            : text + "\n\n" + string.Join(' ', list.Select(t => "#" + t));
    }

    public static string PlatformNames(Post post) =>
        string.Join(", ", post.Platforms.Select(k => Platforms.Find(k)?.Name ?? k));

    public static string ExportMarkdown(List<Post> posts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Post plan");
        sb.AppendLine();
        foreach (var group in posts.GroupBy(p => p.ScheduledAt?.Date))
        {
            sb.AppendLine(group.Key.HasValue ? $"## {group.Key:ddd yyyy-MM-dd}" : "## Drafts (unscheduled)");
            sb.AppendLine();
            foreach (var post in group)
            {
                var when = post.ScheduledAt.HasValue ? $"{post.ScheduledAt:HH:mm} · " : "";
                var media = post.Media.Count > 0 ? $" (media: {string.Join(", ", post.Media)})" : "";
                sb.AppendLine($"- {when}**{PlatformNames(post)}** — {post.Text}{media}");
            }
            sb.AppendLine();
        }
        return sb.ToString();
    }

    public static string ExportCsv(List<Post> posts)
    {
        var sb = new StringBuilder();
        sb.AppendLine("id,scheduled_at,platforms,tags,media,text");
        foreach (var post in posts)
        {
            sb.AppendLine(string.Join(',',
                Csv(post.Id),
                Csv(post.ScheduledAt?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? ""),
                Csv(string.Join(';', post.Platforms)),
                Csv(string.Join(';', post.Tags)),
                Csv(string.Join(';', post.Media)),
                Csv(post.Text)));
        }
        return sb.ToString();

        static string Csv(string value) =>
            value.Contains(',') || value.Contains('"') || value.Contains('\n')
                ? "\"" + value.Replace("\"", "\"\"") + "\""
                : value;
    }

    /// <summary>Adds the sample posts to an empty store. Caller checks emptiness and saves.</summary>
    public static int SeedSamples(Store store)
    {
        var today = DateTime.Today;
        (string Text, string Platform, DateTime? At, string Tags)[] samples =
        {
            ("Shipping something small today. Details soon.", "x,threads", today.AddHours(18), "buildinpublic"),
            ("A quick look behind the scenes of this week's release — what changed, what broke, what we learned.", "linkedin", today.AddDays(1).AddHours(9), "release,behindthescenes"),
            ("Weekend project energy: one tiny tool, finished and posted, beats ten half-built ones.", "all", today.AddDays(2).AddHours(11), "weekend,shipping"),
            ("Draft idea: a thread on keeping side projects small enough to actually finish.", "threads", null, "idea"),
        };

        foreach (var (text, platform, at, tags) in samples)
        {
            store.Posts.Add(new Post
            {
                Id = store.NewId(),
                Text = text,
                Platforms = Platforms.Parse(platform, out _)!,
                ScheduledAt = at,
                Tags = tags.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                           .Select(t => t.TrimStart('#').ToLowerInvariant()).ToList(),
                CreatedAt = DateTime.Now,
            });
        }
        return samples.Length;
    }
}
