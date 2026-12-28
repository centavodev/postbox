using Postbox;

namespace Postbox.Web.Services;

/// <summary>
/// Thread-safe facade over the shared JSON <see cref="Store"/>.
/// Every operation reloads from disk first, so edits made with the CLI
/// (or another browser tab) show up here, and vice versa.
/// </summary>
public sealed class PostboxService
{
    private readonly object _gate = new();
    private readonly Store _store = new();

    public string StorePath => _store.FilePath;

    private T WithStore<T>(Func<Store, T> action)
    {
        lock (_gate)
        {
            _store.Load();
            return action(_store);
        }
    }

    private void WithStore(Action<Store> action) =>
        WithStore<object?>(store => { action(store); return null; });

    public List<Post> AllPosts() => WithStore(s =>
        s.Posts.Select(p => p.Clone()).ToList());

    public List<Post> Upcoming() => Planning.UpcomingSorted(AllPosts());

    public Post? Find(string id) => WithStore(s =>
        s.Posts.FirstOrDefault(p => p.Id == id)?.Clone());

    public List<Template> Templates() => WithStore(s =>
        s.Templates.Select(t => new Template
        {
            Name = t.Name, Text = t.Text,
            Tags = new List<string>(t.Tags), Platforms = new List<string>(t.Platforms),
        }).ToList());

    public bool CanUndo => WithStore(s => s.Data.LastAction is not null);
    public bool IsEmpty => WithStore(s => s.Posts.Count == 0);

    public Post Add(Post post) => WithStore(s =>
    {
        post.Id = s.NewId();
        post.CreatedAt = DateTime.Now;
        s.Posts.Add(post.Clone());
        s.RecordUndo("add", post);
        s.Save();
        return post.Clone();
    });

    public void Update(Post edited) => WithStore(s =>
    {
        var post = s.Posts.FirstOrDefault(p => p.Id == edited.Id);
        if (post is null) return;
        post.Text = edited.Text;
        post.Platforms = new List<string>(edited.Platforms);
        post.ScheduledAt = edited.ScheduledAt;
        post.Tags = new List<string>(edited.Tags);
        post.Media = new List<string>(edited.Media);
        s.Save();
    });

    public void MarkDone(string id) => WithStore(s =>
    {
        var post = s.Posts.FirstOrDefault(p => p.Id == id);
        if (post is null || post.IsPosted) return;
        s.RecordUndo("done", post);
        post.PostedAt = DateTime.Now;
        s.Save();
    });

    public void Remove(string id) => WithStore(s =>
    {
        var post = s.Posts.FirstOrDefault(p => p.Id == id);
        if (post is null) return;
        s.RecordUndo("remove", post);
        s.Posts.Remove(post);
        s.Save();
    });

    /// <returns>Plain-English description of what was undone, or the error.</returns>
    public string Undo() => WithStore(s =>
    {
        var result = s.Undo(out var error);
        if (result is not null) s.Save();
        return result ?? error ?? "Nothing to undo.";
    });

    public int Seed() => WithStore(s =>
    {
        if (s.Posts.Count > 0) return 0;
        var count = PostText.SeedSamples(s);
        s.Save();
        return count;
    });

    public void SaveTemplate(Template template) => WithStore(s =>
    {
        var existing = s.FindTemplate(template.Name);
        if (existing is not null) s.Templates.Remove(existing);
        s.Templates.Add(new Template
        {
            Name = template.Name, Text = template.Text,
            Tags = new List<string>(template.Tags), Platforms = new List<string>(template.Platforms),
        });
        s.Save();
    });

    public void RemoveTemplate(string name) => WithStore(s =>
    {
        var template = s.FindTemplate(name);
        if (template is null) return;
        s.Templates.Remove(template);
        s.Save();
    });

    public DateTime NextFreeSlot() => Planning.NextFreeSlot(AllPosts(), DateTime.Now);

    public string ExportMarkdown() => PostText.ExportMarkdown(Upcoming());
    public string ExportCsv() => PostText.ExportCsv(Upcoming());
}
