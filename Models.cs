namespace Postbox;

/// <summary>One planned social-media post. No Console/UI dependencies — reusable from a future Blazor UI.</summary>
public sealed class Post
{
    public string Id { get; set; } = "";
    public string Text { get; set; } = "";

    /// <summary>Platform keys this post targets, e.g. ["x", "threads"].</summary>
    public List<string> Platforms { get; set; } = new();

    /// <summary>When the post is planned to go out (local time), or null for a draft.</summary>
    public DateTime? ScheduledAt { get; set; }

    public List<string> Tags { get; set; } = new();

    /// <summary>Local media file paths attached to the post (stored, not uploaded).</summary>
    public List<string> Media { get; set; } = new();

    public DateTime CreatedAt { get; set; }
    public DateTime? PostedAt { get; set; }

    public bool IsPosted => PostedAt.HasValue;

    /// <summary>Deep copy, used for the one-level undo snapshot.</summary>
    public Post Clone() => new()
    {
        Id = Id,
        Text = Text,
        Platforms = new List<string>(Platforms),
        ScheduledAt = ScheduledAt,
        Tags = new List<string>(Tags),
        Media = new List<string>(Media),
        CreatedAt = CreatedAt,
        PostedAt = PostedAt,
    };
}

/// <summary>Snapshot of the last add/remove/done, so `undo` can reverse it.</summary>
public sealed class LastAction
{
    /// <summary>"add", "remove", or "done".</summary>
    public string Kind { get; set; } = "";

    /// <summary>The post as it was before the action (for add: the post that was added).</summary>
    public Post Post { get; set; } = new();
}

/// <summary>Reusable post text + hashtag set.</summary>
public sealed class Template
{
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public List<string> Tags { get; set; } = new();
    public List<string> Platforms { get; set; } = new();
}

/// <summary>Root object persisted to postbox.json.</summary>
public sealed class StoreData
{
    public List<Post> Posts { get; set; } = new();
    public List<Template> Templates { get; set; } = new();
    public LastAction? LastAction { get; set; }
}
