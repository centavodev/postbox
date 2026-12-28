using System.Text.Json;

namespace Postbox;

/// <summary>
/// JSON file store. Location: $POSTBOX_HOME/postbox.json when POSTBOX_HOME is
/// set, otherwise ./postbox.json in the working directory.
/// No Console dependencies — reusable from a future Blazor UI.
/// </summary>
public sealed class Store
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public string FilePath { get; }
    public StoreData Data { get; private set; } = new();
    public List<Post> Posts => Data.Posts;
    public List<Template> Templates => Data.Templates;

    public Store(string? filePath = null)
    {
        if (filePath is not null)
        {
            FilePath = filePath;
            return;
        }
        var home = Environment.GetEnvironmentVariable("POSTBOX_HOME");
        FilePath = string.IsNullOrWhiteSpace(home)
            ? Path.Combine(Directory.GetCurrentDirectory(), "postbox.json")
            : Path.Combine(home, "postbox.json");
    }

    public void Load()
    {
        if (!File.Exists(FilePath))
        {
            Data = new StoreData();
            return;
        }

        var json = File.ReadAllText(FilePath);
        if (string.IsNullOrWhiteSpace(json))
        {
            Data = new StoreData();
            return;
        }

        // Current format is an object; tolerate the early array-of-posts format.
        if (json.TrimStart().StartsWith('['))
        {
            Data = new StoreData
            {
                Posts = JsonSerializer.Deserialize<List<Post>>(json, JsonOptions) ?? new List<Post>(),
            };
            return;
        }

        Data = JsonSerializer.Deserialize<StoreData>(json, JsonOptions)
               ?? throw new InvalidDataException($"{FilePath} does not contain a postbox store.");
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        // Write to a temp file first so a crash mid-write can't corrupt the store.
        var tmp = FilePath + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(Data, JsonOptions));
        File.Move(tmp, FilePath, overwrite: true);
    }

    /// <summary>Short, collision-free id like "p3f9a".</summary>
    public string NewId()
    {
        const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
        while (true)
        {
            var id = "p" + string.Concat(Enumerable.Range(0, 4)
                .Select(_ => alphabet[Random.Shared.Next(alphabet.Length)]));
            if (Posts.All(p => p.Id != id))
                return id;
        }
    }

    /// <summary>Finds a post by exact id or unique id prefix.</summary>
    public Post? Find(string id, out string? error)
    {
        error = null;
        var matches = Posts
            .Where(p => p.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => Fail($"No post with id '{id}'. Run `postbox list --all` to see ids.", out error),
            _ => Fail($"Id '{id}' is ambiguous ({matches.Count} matches). Use more characters.", out error),
        };

        static Post? Fail(string message, out string? err)
        {
            err = message;
            return null;
        }
    }

    /// <summary>Records the action about to happen so `undo` can reverse it (one level).</summary>
    public void RecordUndo(string kind, Post post) =>
        Data.LastAction = new LastAction { Kind = kind, Post = post.Clone() };

    /// <summary>
    /// Reverses the last recorded add/remove/done. Returns a plain-English
    /// description of what was undone, or null (with error) if there's nothing.
    /// Caller saves.
    /// </summary>
    public string? Undo(out string? error)
    {
        error = null;
        var last = Data.LastAction;
        if (last is null)
        {
            error = "Nothing to undo yet. Undo reverses your last add, remove, or done.";
            return null;
        }
        Data.LastAction = null;

        switch (last.Kind)
        {
            case "add":
                Posts.RemoveAll(p => p.Id == last.Post.Id);
                return $"Undid add — removed {last.Post.Id}.";
            case "remove":
                if (Posts.All(p => p.Id != last.Post.Id))
                    Posts.Add(last.Post.Clone());
                return $"Undid remove — {last.Post.Id} is back.";
            case "done":
                var post = Posts.FirstOrDefault(p => p.Id == last.Post.Id);
                if (post is not null) post.PostedAt = last.Post.PostedAt;
                return $"Undid done — {last.Post.Id} is upcoming again.";
            default:
                error = $"Don't know how to undo '{last.Kind}'.";
                return null;
        }
    }

    public Template? FindTemplate(string name) =>
        Templates.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
}
