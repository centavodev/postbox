using System.Diagnostics;
using System.Globalization;
using System.Text;
using Postbox;

return App.Run(args);

internal static class App
{
    public static int Run(string[] args)
    {
        var store = new Store();
        var firstRun = !File.Exists(store.FilePath);

        if (args.Length == 0 || args[0] is "help" or "--help" or "-h")
        {
            if (firstRun && !Console.IsInputRedirected)
                Console.WriteLine("Welcome to Postbox! No plan yet — try `postbox add` for a guided first post, or `postbox seed` for examples.\n");
            PrintHelp();
            return args.Length == 0 ? 1 : 0;
        }

        try
        {
            store.Load();
        }
        catch (Exception ex)
        {
            return Error($"Could not read {store.FilePath}: {ex.Message} Fix the file, or move it aside and start fresh.");
        }

        var command = args[0].ToLowerInvariant();
        var rest = args.Skip(1).ToArray();

        // First-run welcome for human-facing commands only; due/export/selftest stay clean.
        if (firstRun && !Console.IsInputRedirected && command is "list" or "today" or "week")
        {
            var choice = FirstRunWelcome(store);
            if (choice is not null) return choice.Value;
        }

        try
        {
            return command switch
            {
                "add" => Add(store, rest),
                "list" => List(store, rest),
                "today" => Today(store),
                "next" => Next(store),
                "show" => Show(store, rest),
                "edit" => Edit(store, rest),
                "done" => Done(store, rest),
                "remove" or "rm" => Remove(store, rest),
                "undo" => Undo(store),
                "copy" => Copy(store, rest),
                "preview" => Preview(store, rest),
                "week" => Week(store),
                "due" => Due(store),
                "template" => TemplateCommand(store, rest),
                "selftest" => SelfTest.Run(),
                "export" => Export(store, rest),
                "seed" => Seed(store),
                var cmd => Error($"Unknown command '{cmd}'. Run `postbox help` to see what's available."),
            };
        }
        catch (Exception ex)
        {
            return Error(ex.Message);
        }
    }

    /// <summary>Returns an exit code if the welcome handled everything, null to continue with the command.</summary>
    private static int? FirstRunWelcome(Store store)
    {
        Console.WriteLine("Welcome to Postbox — your social-post planner. Nothing here yet.");
        Console.WriteLine("  1  Add sample posts to look around");
        Console.WriteLine("  2  Add my first post (guided)");
        Console.WriteLine("  3  Just show me the empty plan");
        Console.Write("Pick 1, 2 or 3 [3]: ");
        var pick = Console.ReadLine()?.Trim();
        switch (pick)
        {
            case "1":
                Seed(store);
                return null; // then run the original command on the seeded plan
            case "2":
                return Add(store, Array.Empty<string>());
            default:
                return null;
        }
    }

    // ---------- commands ----------

    private static int Add(Store store, string[] args)
    {
        var (positional, options) = ParseArgs(args);

        Template? template = null;
        if (options.TryGetValue("template", out var templateName))
        {
            template = store.FindTemplate(templateName);
            if (template is null)
                return Error($"No template named '{templateName}'. Run `postbox template list` to see templates, or `postbox template add {templateName} \"text\"` to make one.");
        }

        // No text and no template: guided wizard (works with piped stdin too).
        if (positional.Count == 0 && template is null)
            return AddWizard(store, options);

        var platformValue = options.GetValueOrDefault("platform",
            template is { Platforms.Count: > 0 } ? string.Join(',', template.Platforms) : "all");
        var platforms = Platforms.Parse(platformValue, out var error);
        if (platforms is null) return Error(error!);

        DateTime? scheduledAt;
        if (options.TryGetValue("at", out var at))
        {
            if (string.Equals(at, "none", StringComparison.OrdinalIgnoreCase))
                scheduledAt = null;
            else if (Planning.TryParseWhen(at, DateTime.Now, out var parsed))
                scheduledAt = parsed;
            else
                return Error($"That date didn't parse: '{at}'. Try \"tomorrow 9am\", \"friday 18:30\", \"2026-12-29 18:00\", or --at none for a draft.");
        }
        else
        {
            // Sensible default: next free slot, so one sentence is a complete post.
            scheduledAt = Planning.NextFreeSlot(store.Posts, DateTime.Now);
        }

        var media = ParseMedia(options.GetValueOrDefault("media"), out error);
        if (media is null) return Error(error!);

        var tags = ParseTags(options.GetValueOrDefault("tags"));
        if (tags.Count == 0 && template is not null) tags = new List<string>(template.Tags);

        var post = new Post
        {
            Id = store.NewId(),
            Text = positional.Count > 0 ? string.Join(' ', positional) : template!.Text,
            Platforms = platforms,
            ScheduledAt = scheduledAt,
            Tags = tags,
            Media = media,
            CreatedAt = DateTime.Now,
        };
        store.Posts.Add(post);
        store.RecordUndo("add", post);
        store.Save();

        Console.WriteLine($"Added {post.Id} for {PlatformNames(post)}" +
                          (scheduledAt.HasValue ? $" at {FormatDateTime(scheduledAt.Value)}." : " (draft, unscheduled)."));
        WarnIfOverLimit(post);
        return 0;
    }

    private static int AddWizard(Store store, Dictionary<string, string> options)
    {
        Console.WriteLine("Let's add a post. Press Enter to accept a default; Ctrl+C to cancel.");

        Console.Write("What do you want to say? ");
        var text = Console.ReadLine()?.Trim();
        if (string.IsNullOrWhiteSpace(text))
            return Error("No text given, so nothing was added. Run `postbox add` again when you're ready.");

        List<string> platforms;
        if (options.TryGetValue("platform", out var platformValue))
        {
            var parsed = Platforms.Parse(platformValue, out var error);
            if (parsed is null) return Error(error!);
            platforms = parsed;
        }
        else
        {
            Console.WriteLine("Where should it go?");
            for (var i = 0; i < Platforms.All.Count; i++)
                Console.WriteLine($"  {i + 1}  {Platforms.All[i].Name}");
            Console.WriteLine($"  {Platforms.All.Count + 1}  All of them");
            Console.Write("Pick numbers separated by commas [all]: ");
            var pick = Console.ReadLine()?.Trim();
            platforms = ParsePlatformPick(pick);
        }

        DateTime? scheduledAt;
        if (options.TryGetValue("at", out var at))
        {
            if (string.Equals(at, "none", StringComparison.OrdinalIgnoreCase))
                scheduledAt = null;
            else if (Planning.TryParseWhen(at, DateTime.Now, out var parsed))
                scheduledAt = parsed;
            else
                return Error($"That date didn't parse: '{at}'. Try \"tomorrow 9am\" or \"2026-12-29 18:00\".");
        }
        else
        {
            var nextSlot = Planning.NextFreeSlot(store.Posts, DateTime.Now);
            Console.WriteLine("When?");
            Console.WriteLine($"  1  Next free slot ({FormatDateTime(nextSlot)})");
            Console.WriteLine("  2  Tonight 18:00");
            Console.WriteLine("  3  Tomorrow 09:00");
            Console.WriteLine("  4  Type a date (like \"friday 9am\")");
            Console.WriteLine("  5  Draft — decide later");
            Console.Write("Pick 1-5 [1]: ");
            var pick = Console.ReadLine()?.Trim();
            switch (pick)
            {
                case "" or "1" or null:
                    scheduledAt = nextSlot;
                    break;
                case "2":
                    scheduledAt = Planning.TryParseWhen("tonight", DateTime.Now, out var tonight) ? tonight : nextSlot;
                    break;
                case "3":
                    scheduledAt = Planning.TryParseWhen("tomorrow 9am", DateTime.Now, out var tomorrow) ? tomorrow : nextSlot;
                    break;
                case "5":
                    scheduledAt = null;
                    break;
                case "4":
                    Console.Write("Date: ");
                    var custom = Console.ReadLine()?.Trim() ?? "";
                    if (!Planning.TryParseWhen(custom, DateTime.Now, out var customParsed))
                        return Error($"That date didn't parse: '{custom}'. Nothing added — try `postbox add` again with \"tomorrow 9am\" style dates.");
                    scheduledAt = customParsed;
                    break;
                default:
                    return Error($"'{pick}' isn't 1-5, so nothing was added. Run `postbox add` to try again.");
            }
        }

        List<string> tags;
        if (options.TryGetValue("tags", out var tagsValue))
        {
            tags = ParseTags(tagsValue);
        }
        else
        {
            Console.Write("Hashtags, comma-separated (optional): ");
            tags = ParseTags(Console.ReadLine());
        }

        var media = ParseMedia(options.GetValueOrDefault("media"), out var mediaError);
        if (media is null) return Error(mediaError!);

        var post = new Post
        {
            Id = store.NewId(),
            Text = text,
            Platforms = platforms,
            ScheduledAt = scheduledAt,
            Tags = tags,
            Media = media,
            CreatedAt = DateTime.Now,
        };
        store.Posts.Add(post);
        store.RecordUndo("add", post);
        store.Save();

        Console.WriteLine($"Added {post.Id} for {PlatformNames(post)}" +
                          (scheduledAt.HasValue ? $" at {FormatDateTime(scheduledAt.Value)}." : " (draft, unscheduled)."));
        WarnIfOverLimit(post);
        return 0;
    }

    private static List<string> ParsePlatformPick(string? pick)
    {
        if (string.IsNullOrWhiteSpace(pick))
            return Planning.DefaultPlatforms();
        var keys = new List<string>();
        foreach (var part in pick.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (int.TryParse(part, out var n))
            {
                if (n == Platforms.All.Count + 1) return Planning.DefaultPlatforms();
                if (n >= 1 && n <= Platforms.All.Count && !keys.Contains(Platforms.All[n - 1].Key))
                    keys.Add(Platforms.All[n - 1].Key);
            }
            else if (Platforms.Find(part) is { } platform && !keys.Contains(platform.Key))
            {
                keys.Add(platform.Key);
            }
        }
        return keys.Count > 0 ? keys : Planning.DefaultPlatforms();
    }

    private static int List(Store store, string[] args)
    {
        var all = args.Contains("--all");
        var upcoming = Planning.UpcomingSorted(store.Posts);
        var numbers = NumberMap(upcoming);
        var posts = all
            ? store.Posts.OrderBy(p => p.ScheduledAt ?? DateTime.MaxValue).ThenBy(p => p.CreatedAt).ToList()
            : upcoming;

        if (posts.Count == 0)
        {
            Console.WriteLine(all ? "No posts yet. Try `postbox add` (guided) or `postbox seed` for examples."
                                  : "Nothing upcoming. `postbox add` adds one; `postbox list --all` shows everything.");
            return 0;
        }

        foreach (var post in posts)
            Console.WriteLine(FormatLine(post, numbers.GetValueOrDefault(post.Id)));
        return 0;
    }

    private static int Today(Store store)
    {
        var now = DateTime.Now;
        var upcoming = Planning.UpcomingSorted(store.Posts);
        var numbers = NumberMap(upcoming);
        var scheduled = upcoming.Where(p => p.ScheduledAt.HasValue).ToList();

        void Section(string title, List<Post> posts, string empty)
        {
            Console.WriteLine(title);
            if (posts.Count == 0) Console.WriteLine($"  {empty}");
            foreach (var post in posts)
                Console.WriteLine("  " + FormatLine(post, numbers.GetValueOrDefault(post.Id)));
        }

        Section("Due now", scheduled.Where(p => p.ScheduledAt!.Value <= now).ToList(), "Nothing due. ");
        Section("Later today", scheduled.Where(p => p.ScheduledAt!.Value > now && p.ScheduledAt.Value.Date == now.Date).ToList(), "Nothing else today.");
        Section("Tomorrow", scheduled.Where(p => p.ScheduledAt!.Value.Date == now.Date.AddDays(1)).ToList(), "Nothing tomorrow yet.");
        var drafts = upcoming.Count(p => !p.ScheduledAt.HasValue);
        if (drafts > 0)
            Console.WriteLine($"\nPlus {drafts} unscheduled draft(s) — `postbox list` shows them.");
        return 0;
    }

    private static int Next(Store store)
    {
        var upcoming = Planning.UpcomingSorted(store.Posts);
        var post = upcoming.FirstOrDefault(p => p.ScheduledAt.HasValue) ?? upcoming.FirstOrDefault();
        if (post is null)
        {
            Console.WriteLine("Nothing planned. `postbox add` adds your next post.");
            return 0;
        }

        var numbers = NumberMap(upcoming);
        Console.WriteLine($"Next up (#{numbers[post.Id]} {post.Id}, {PlatformNames(post)}" +
                          (post.ScheduledAt.HasValue ? $", {FormatDateTime(post.ScheduledAt.Value)}" : ", draft") + "):");
        Console.WriteLine();
        Console.WriteLine(FullText(post));
        foreach (var media in post.Media)
            Console.WriteLine($"[media: {media}{(File.Exists(media) ? "" : " — MISSING")}]");
        Console.WriteLine();
        Console.WriteLine($"Copy it with `postbox copy {numbers[post.Id]}`, then mark it posted with `postbox done {numbers[post.Id]}`.");
        return 0;
    }

    private static int Show(Store store, string[] args)
    {
        var post = FindArg(store, args, "show", out var error);
        if (post is null) return Error(error!);

        Console.WriteLine($"{post.Id}  {(post.IsPosted ? "[posted]" : post.ScheduledAt.HasValue ? "[scheduled]" : "[draft]")}");
        Console.WriteLine($"Platforms: {PlatformNames(post)}");
        Console.WriteLine($"Scheduled: {(post.ScheduledAt.HasValue ? FormatDateTime(post.ScheduledAt.Value) : "-")}");
        if (post.PostedAt.HasValue)
            Console.WriteLine($"Posted:    {FormatDateTime(post.PostedAt.Value)}");
        if (post.Tags.Count > 0)
            Console.WriteLine($"Tags:      {string.Join(", ", post.Tags)}");
        if (post.Media.Count > 0)
            Console.WriteLine($"Media:     {string.Join(", ", post.Media)}");
        Console.WriteLine($"Created:   {FormatDateTime(post.CreatedAt)}");
        Console.WriteLine();
        Console.WriteLine(post.Text);
        return 0;
    }

    private static int Edit(Store store, string[] args)
    {
        var (positional, options) = ParseArgs(args);
        if (positional.Count == 0)
            return Error("Usage: postbox edit <number-or-id> [--text \"...\"] [--platform x] [--at \"tomorrow 9am\"|none] [--tags a,b] [--media path|none]");

        var post = Planning.Resolve(store.Posts, positional[0], out var error);
        if (post is null) return Error(error!);

        if (options.TryGetValue("text", out var text)) post.Text = text;
        if (options.TryGetValue("platform", out var platform))
        {
            var platforms = Platforms.Parse(platform, out error);
            if (platforms is null) return Error(error!);
            post.Platforms = platforms;
        }
        if (options.TryGetValue("at", out var at))
        {
            if (string.Equals(at, "none", StringComparison.OrdinalIgnoreCase))
                post.ScheduledAt = null;
            else if (Planning.TryParseWhen(at, DateTime.Now, out var parsed))
                post.ScheduledAt = parsed;
            else
                return Error($"That date didn't parse: '{at}'. Try \"tomorrow 9am\", \"friday 18:30\", or --at none to unschedule.");
        }
        if (options.TryGetValue("tags", out var tags)) post.Tags = ParseTags(tags);
        if (options.TryGetValue("media", out var mediaValue))
        {
            var media = ParseMedia(mediaValue, out error);
            if (media is null) return Error(error!);
            post.Media = media;
        }

        store.Save();
        Console.WriteLine($"Updated {post.Id}.");
        WarnIfOverLimit(post);
        return 0;
    }

    private static int Done(Store store, string[] args)
    {
        var post = FindArg(store, args, "done", out var error);
        if (post is null) return Error(error!);
        if (post.IsPosted)
        {
            Console.WriteLine($"{post.Id} was already marked posted at {FormatDateTime(post.PostedAt!.Value)}.");
            return 0;
        }
        store.RecordUndo("done", post);
        post.PostedAt = DateTime.Now;
        store.Save();
        Console.WriteLine($"Marked {post.Id} as posted. Nice one. (`postbox undo` reverses this.)");
        return 0;
    }

    private static int Remove(Store store, string[] args)
    {
        var post = FindArg(store, args, "remove", out var error);
        if (post is null) return Error(error!);
        store.RecordUndo("remove", post);
        store.Posts.Remove(post);
        store.Save();
        Console.WriteLine($"Removed {post.Id}. (`postbox undo` brings it back.)");
        return 0;
    }

    private static int Undo(Store store)
    {
        var description = store.Undo(out var error);
        if (description is null) return Error(error!);
        store.Save();
        Console.WriteLine(description);
        return 0;
    }

    private static int Copy(Store store, string[] args)
    {
        var post = FindArg(store, args, "copy", out var error);
        if (post is null) return Error(error!);

        var text = FullText(post);
        if (TryCopyToClipboard(text))
        {
            Console.WriteLine($"Copied {post.Id} to the clipboard — paste it into {PlatformNames(post)}.");
        }
        else
        {
            Console.WriteLine("No clipboard tool found, so here's the text to copy by hand:");
            Console.WriteLine();
            Console.WriteLine(text);
        }
        foreach (var media in post.Media)
            Console.WriteLine($"[attach: {media}{(File.Exists(media) ? "" : " — MISSING")}]");
        return 0;
    }

    private static bool TryCopyToClipboard(string text)
    {
        (string Command, string[] Args)[] tools =
        {
            ("pbcopy", Array.Empty<string>()),
            ("wl-copy", Array.Empty<string>()),
            ("xclip", new[] { "-selection", "clipboard" }),
            ("xsel", new[] { "--clipboard", "--input" }),
            ("clip.exe", Array.Empty<string>()),
        };
        foreach (var (command, toolArgs) in tools)
        {
            var path = FindOnPath(command);
            if (path is null) continue;
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = path,
                    RedirectStandardInput = true,
                    UseShellExecute = false,
                });
                if (process is null) continue;
                process.StandardInput.Write(text);
                process.StandardInput.Close();
                if (process.WaitForExit(3000) && process.ExitCode == 0)
                    return true;
            }
            catch
            {
                // Try the next tool; caller falls back to printing.
            }
        }
        return false;
    }

    private static string? FindOnPath(string command)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(':'))
        {
            if (string.IsNullOrWhiteSpace(dir)) continue;
            var candidate = Path.Combine(dir, command);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>Post text with hashtags appended, ready to paste.</summary>
    private static string FullText(Post post) =>
        post.Tags.Count == 0
            ? post.Text
            : post.Text + "\n\n" + string.Join(' ', post.Tags.Select(t => "#" + t));

    private static int Preview(Store store, string[] args)
    {
        var post = FindArg(store, args, "preview", out var error);
        if (post is null) return Error(error!);

        Console.WriteLine(FullText(post));
        foreach (var media in post.Media)
            Console.WriteLine($"[media: {media}{(File.Exists(media) ? "" : " — MISSING")}]");
        Console.WriteLine();
        var over = false;
        foreach (var key in post.Platforms)
        {
            var platform = Platforms.Find(key)!;
            var count = FullText(post).Length;
            var status = count <= platform.CharLimit
                ? $"ok ({platform.CharLimit - count} left)"
                : $"OVER by {count - platform.CharLimit} — trim it, or `postbox edit {post.Id} --text \"...\"`";
            if (count > platform.CharLimit) over = true;
            Console.WriteLine($"  {platform.Name,-10} {count,5}/{platform.CharLimit,-5} {status}");
        }
        return over ? 2 : 0;
    }

    private static int Week(Store store)
    {
        var today = DateTime.Today;
        var upcoming = Planning.UpcomingSorted(store.Posts);
        var numbers = NumberMap(upcoming);
        var inWeek = upcoming
            .Where(p => p.ScheduledAt.HasValue
                        && p.ScheduledAt.Value.Date >= today
                        && p.ScheduledAt.Value.Date < today.AddDays(7))
            .ToList();

        for (var i = 0; i < 7; i++)
        {
            var day = today.AddDays(i);
            var label = i == 0 ? " (today)" : i == 1 ? " (tomorrow)" : "";
            Console.WriteLine($"{day:ddd yyyy-MM-dd}{label}");
            var dayPosts = inWeek.Where(p => p.ScheduledAt!.Value.Date == day).ToList();
            if (dayPosts.Count == 0)
                Console.WriteLine("  -");
            foreach (var post in dayPosts)
                Console.WriteLine($"  {numbers[post.Id],2}. {post.ScheduledAt:HH:mm}  {post.Id}  [{PlatformNames(post)}]  {Truncate(post.Text, 60)}");
        }

        var drafts = upcoming.Count(p => !p.ScheduledAt.HasValue);
        var overdue = upcoming.Count(p => p.ScheduledAt.HasValue && p.ScheduledAt.Value.Date < today);
        if (drafts > 0 || overdue > 0)
            Console.WriteLine($"\nPlus {drafts} unscheduled draft(s) and {overdue} overdue post(s). `postbox today` shows what's due.");
        return 0;
    }

    private static int Export(Store store, string[] args)
    {
        var (_, options) = ParseArgs(args);
        var format = options.GetValueOrDefault("format", "md").ToLowerInvariant();
        if (format is not ("md" or "csv"))
            return Error("--format must be md or csv. Example: postbox export --format md --out plan.md");

        var posts = Planning.UpcomingSorted(store.Posts);
        var content = format == "md" ? ExportMarkdown(posts) : ExportCsv(posts);

        if (options.TryGetValue("out", out var outPath))
        {
            File.WriteAllText(outPath, content);
            Console.WriteLine($"Exported {posts.Count} post(s) to {outPath}.");
        }
        else
        {
            Console.Write(content);
        }
        return 0;
    }

    private static int Seed(Store store)
    {
        if (store.Posts.Count > 0)
            return Error("Store already has posts; seed only runs on an empty store. `postbox list` shows what you have.");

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
                Tags = ParseTags(tags),
                CreatedAt = DateTime.Now,
            });
        }
        store.Save();
        Console.WriteLine($"Seeded {samples.Length} sample posts. Try `postbox today`.");
        return 0;
    }

    /// <summary>Posts due in the next 24h (incl. overdue), one plain line each for scripts/cron.</summary>
    private static int Due(Store store)
    {
        var cutoff = DateTime.Now.AddHours(24);
        foreach (var post in store.Posts
                     .Where(p => !p.IsPosted && p.ScheduledAt.HasValue && p.ScheduledAt.Value <= cutoff)
                     .OrderBy(p => p.ScheduledAt))
        {
            Console.WriteLine($"{post.ScheduledAt:yyyy-MM-ddTHH:mm} {string.Join(',', post.Platforms)} {post.Id} {post.Text.Replace('\n', ' ')}");
        }
        return 0;
    }

    private static int TemplateCommand(Store store, string[] args)
    {
        if (args.Length == 0 || args[0] == "list")
        {
            if (store.Templates.Count == 0)
            {
                Console.WriteLine("No templates yet. `postbox template add <name> \"text\" [--tags a,b] [--platform x]`");
                return 0;
            }
            foreach (var t in store.Templates.OrderBy(t => t.Name))
                Console.WriteLine($"{t.Name}  [{string.Join(", ", t.Platforms)}]  {Truncate(t.Text, 60)}" +
                                  (t.Tags.Count > 0 ? $"  #{string.Join(" #", t.Tags)}" : ""));
            return 0;
        }

        var (positional, options) = ParseArgs(args.Skip(1).ToArray());
        switch (args[0].ToLowerInvariant())
        {
            case "add":
            {
                if (positional.Count < 2)
                    return Error("Usage: postbox template add <name> \"text\" [--tags a,b] [--platform x,threads]");
                var platforms = Platforms.Parse(options.GetValueOrDefault("platform", "all"), out var error);
                if (platforms is null) return Error(error!);
                var existing = store.FindTemplate(positional[0]);
                if (existing is not null) store.Templates.Remove(existing);
                store.Templates.Add(new Template
                {
                    Name = positional[0],
                    Text = string.Join(' ', positional.Skip(1)),
                    Tags = ParseTags(options.GetValueOrDefault("tags")),
                    Platforms = platforms,
                });
                store.Save();
                Console.WriteLine($"{(existing is null ? "Added" : "Updated")} template '{positional[0]}'. Use it: postbox add --template {positional[0]}");
                return 0;
            }
            case "remove" or "rm":
            {
                if (positional.Count == 0) return Error("Usage: postbox template remove <name>");
                var template = store.FindTemplate(positional[0]);
                if (template is null) return Error($"No template named '{positional[0]}'. Run `postbox template list`.");
                store.Templates.Remove(template);
                store.Save();
                Console.WriteLine($"Removed template '{template.Name}'.");
                return 0;
            }
            default:
                return Error("Usage: postbox template list | add <name> \"text\" | remove <name>");
        }
    }

    // ---------- export formats ----------

    private static string ExportMarkdown(List<Post> posts)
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

    private static string ExportCsv(List<Post> posts)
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

    // ---------- helpers ----------

    /// <summary>1-based numbers over the upcoming listing, keyed by post id.</summary>
    private static Dictionary<string, int> NumberMap(List<Post> upcoming) =>
        upcoming.Select((post, i) => (post.Id, Number: i + 1))
                .ToDictionary(x => x.Id, x => x.Number);

    private static Post? FindArg(Store store, string[] args, string command, out string? error)
    {
        var (positional, _) = ParseArgs(args);
        if (positional.Count == 0)
        {
            error = $"Which post? Usage: postbox {command} <number-or-id> — run `postbox list` to see numbers.";
            return null;
        }
        return Planning.Resolve(store.Posts, positional[0], out error);
    }

    /// <summary>Splits args into positionals and --name value options.</summary>
    private static (List<string> Positional, Dictionary<string, string> Options) ParseArgs(string[] args)
    {
        var positional = new List<string>();
        var options = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length)
            {
                options[args[i][2..]] = args[++i];
            }
            else if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                options[args[i][2..]] = "true";
            }
            else
            {
                positional.Add(args[i]);
            }
        }
        return (positional, options);
    }

    /// <summary>Comma-separated media paths; each must exist. "none" clears.</summary>
    private static List<string>? ParseMedia(string? value, out string? error)
    {
        error = null;
        if (string.IsNullOrWhiteSpace(value) ||
            string.Equals(value.Trim(), "none", StringComparison.OrdinalIgnoreCase))
            return new List<string>();

        var paths = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var missing = paths.Where(p => !File.Exists(p)).ToList();
        if (missing.Count > 0)
        {
            error = $"Can't find media file(s): {string.Join(", ", missing)}. Check the path (relative to where you ran postbox), or drop --media.";
            return null;
        }
        return paths;
    }

    private static List<string> ParseTags(string? value) =>
        string.IsNullOrWhiteSpace(value)
            ? new List<string>()
            : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                   .Select(t => t.TrimStart('#').ToLowerInvariant())
                   .Distinct()
                   .ToList();

    private static string PlatformNames(Post post) =>
        string.Join(", ", post.Platforms.Select(k => Platforms.Find(k)?.Name ?? k));

    private static string FormatDateTime(DateTime value) =>
        value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static string FormatLine(Post post, int number = 0)
    {
        var when = post.IsPosted ? $"posted {post.PostedAt:MM-dd HH:mm}"
            : post.ScheduledAt.HasValue ? $"{post.ScheduledAt:yyyy-MM-dd HH:mm}"
            : "draft           ";
        var tags = post.Tags.Count > 0 ? $"  #{string.Join(" #", post.Tags)}" : "";
        var prefix = number > 0 ? $"{number,2}. " : "    ";
        return $"{prefix}{post.Id}  {when}  [{PlatformNames(post)}]  {Truncate(post.Text, 60)}{tags}";
    }

    private static string Truncate(string text, int max)
    {
        var oneLine = text.Replace('\n', ' ').Replace('\r', ' ');
        return oneLine.Length <= max ? oneLine : oneLine[..(max - 1)] + "…";
    }

    private static void WarnIfOverLimit(Post post)
    {
        foreach (var key in post.Platforms)
        {
            var platform = Platforms.Find(key)!;
            if (FullText(post).Length > platform.CharLimit)
                Console.WriteLine($"  Warning: {FullText(post).Length} chars (with hashtags) is over the {platform.Name} limit of {platform.CharLimit}.");
        }
    }

    private static int Error(string message)
    {
        Console.Error.WriteLine($"Error: {message}");
        return 1;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
            postbox — plan social-media posts from your terminal

            Easiest start:
              postbox add                   guided wizard (no flags to remember)
              postbox today                 what's due now, later today, tomorrow
              postbox next                  the single next post, ready to copy
              postbox copy 1                copy post #1 (text + hashtags) to clipboard
              postbox done 1                mark post #1 as posted
              postbox undo                  reverse your last add/remove/done

            All commands:
              postbox add "text" [--platform x,threads|all] [--at "tomorrow 9am"] [--tags a,b] [--media path] [--template name]
                                        defaults: all platforms, next free slot (tomorrow 09:00+)
                                        --at none makes a draft; dates like "friday 18:30" work
              postbox list [--all]          upcoming posts, numbered (numbers work everywhere ids do)
              postbox today                 due now / later today / tomorrow
              postbox next                  next post to release, full text
              postbox show <n|id>           full details for one post
              postbox edit <n|id> [--text "..."] [--platform x] [--at "..."|none] [--tags a,b]
              postbox preview <n|id>        character counts vs platform limits
              postbox copy <n|id>           copy text + hashtags to clipboard (prints if no clipboard)
              postbox week                  next 7 days at a glance
              postbox due                   due within 24h, plain lines for scripts/cron
              postbox template list|add <name> "text" [--tags a,b] [--platform x]|remove <name>
              postbox done <n|id>           mark as posted
              postbox remove <n|id>         delete a post
              postbox undo                  reverse last add/remove/done
              postbox export [--format md|csv] [--out file]
              postbox seed                  add sample posts (empty store only)
              postbox selftest              run built-in checks (no test framework needed)
              postbox help

            Platforms: x (280), threads (500), instagram (2200), linkedin (3000), all
            Data: ./postbox.json, or $POSTBOX_HOME/postbox.json when POSTBOX_HOME is set.
            """);
    }
}
