namespace Postbox;

/// <summary>
/// Dependency-free checks (`postbox selftest`) — no xUnit/NuGet restore needed.
/// Exit code 0 when everything passes, 1 otherwise.
/// </summary>
public static class SelfTest
{
    public static int Run()
    {
        var failures = 0;
        void Check(string name, bool condition)
        {
            Console.WriteLine($"{(condition ? "PASS" : "FAIL")}  {name}");
            if (!condition) failures++;
        }

        // Platform limits
        Check("X limit is 280", Platforms.Find("x")?.CharLimit == 280);
        Check("Threads limit is 500", Platforms.Find("threads")?.CharLimit == 500);
        Check("Instagram limit is 2200", Platforms.Find("instagram")?.CharLimit == 2200);
        Check("LinkedIn limit is 3000", Platforms.Find("linkedin")?.CharLimit == 3000);
        Check("'all' expands to every platform",
            Platforms.Parse("all", out _)?.Count == Platforms.All.Count);
        Check("comma list parses and dedupes",
            Platforms.Parse("x,threads,x", out _) is ["x", "threads"]);
        Check("unknown platform is rejected",
            Platforms.Parse("myspace", out var parseError) is null && parseError is not null);
        Check("280 chars fits X, 281 does not",
            new string('a', 280).Length <= Platforms.Find("x")!.CharLimit &&
            new string('a', 281).Length > Platforms.Find("x")!.CharLimit);

        // JSON store round-trip (temp file, cleaned up after)
        var path = Path.Combine(Path.GetTempPath(), $"postbox-selftest-{Guid.NewGuid():N}.json");
        try
        {
            var store = new Store(path);
            store.Load();
            var post = new Post
            {
                Id = store.NewId(),
                Text = "Round-trip, with \"quotes\" and a comma",
                Platforms = new List<string> { "x", "threads" },
                ScheduledAt = new DateTime(2026, 12, 29, 18, 0, 0),
                Tags = new List<string> { "buildinpublic" },
                Media = new List<string> { "photo.jpg" },
                CreatedAt = new DateTime(2026, 12, 28, 12, 0, 0),
            };
            store.Posts.Add(post);
            store.Templates.Add(new Template
            {
                Name = "launch",
                Text = "It's live!",
                Tags = new List<string> { "launch" },
                Platforms = new List<string> { "x" },
            });
            store.Save();

            var reloaded = new Store(path);
            reloaded.Load();
            var back = reloaded.Posts.SingleOrDefault();
            Check("store round-trip keeps the post", back is not null);
            Check("round-trip preserves text/platforms/tags/media",
                back is not null &&
                back.Text == post.Text &&
                back.Platforms.SequenceEqual(post.Platforms) &&
                back.Tags.SequenceEqual(post.Tags) &&
                back.Media.SequenceEqual(post.Media) &&
                back.ScheduledAt == post.ScheduledAt);
            Check("round-trip preserves templates",
                reloaded.FindTemplate("LAUNCH")?.Text == "It's live!");
            Check("id prefix lookup works",
                reloaded.Find(post.Id[..3], out _)?.Id == post.Id);
            Check("unknown id errors cleanly",
                reloaded.Find("zzzz", out var findError) is null && findError is not null);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }

        // Natural dates (fixed "now": Monday 2026-12-28 10:00)
        var now = new DateTime(2026, 12, 28, 10, 0, 0);
        Check("natural date 'tomorrow 9am'",
            Planning.TryParseWhen("tomorrow 9am", now, out var d1) && d1 == new DateTime(2026, 12, 29, 9, 0, 0));
        Check("natural date 'tonight' defaults to 18:00",
            Planning.TryParseWhen("tonight", now, out var d2) && d2 == new DateTime(2026, 12, 28, 18, 0, 0));
        Check("natural date 'friday 18:30'",
            Planning.TryParseWhen("friday 18:30", now, out var d3) && d3 == new DateTime(2027, 1, 1, 18, 30, 0));
        Check("natural date 'monday 9am' rolls to next week when passed",
            Planning.TryParseWhen("monday 9am", now, out var d4) && d4 == new DateTime(2027, 1, 4, 9, 0, 0));
        Check("natural date 'in 2 hours'",
            Planning.TryParseWhen("in 2 hours", now, out var d5) && d5 == now.AddHours(2));
        Check("ISO date still parses",
            Planning.TryParseWhen("2026-12-29 18:00", now, out var d6) && d6 == new DateTime(2026, 12, 29, 18, 0, 0));
        Check("nonsense date is rejected",
            !Planning.TryParseWhen("next blursday", now, out _));

        // Defaults + next free slot
        Check("default platforms = all four",
            Planning.DefaultPlatforms().Count == Platforms.All.Count);
        var occupied = new List<Post>
        {
            new() { Id = "pa", ScheduledAt = new DateTime(2026, 12, 29, 9, 0, 0), CreatedAt = now },
            new() { Id = "pb", ScheduledAt = new DateTime(2026, 12, 29, 10, 30, 0), CreatedAt = now },
            new() { Id = "pc", ScheduledAt = new DateTime(2026, 12, 29, 11, 0, 0), CreatedAt = now, PostedAt = now },
        };
        Check("next free slot skips occupied hours, ignores posted",
            Planning.NextFreeSlot(occupied, now) == new DateTime(2026, 12, 29, 11, 0, 0));
        Check("next free slot is tomorrow 09:00 when empty",
            Planning.NextFreeSlot(new List<Post>(), now) == new DateTime(2026, 12, 29, 9, 0, 0));

        // Numbered resolution + undo round-trips
        var undoPath = Path.Combine(Path.GetTempPath(), $"postbox-selftest-undo-{Guid.NewGuid():N}.json");
        try
        {
            var store = new Store(undoPath);
            store.Load();
            var first = new Post { Id = "pfirst", Text = "one", ScheduledAt = now.AddDays(1), CreatedAt = now };
            var second = new Post { Id = "psecond", Text = "two", ScheduledAt = now.AddDays(2), CreatedAt = now };
            store.Posts.Add(first);
            store.Posts.Add(second);
            Check("numbered pick resolves by list order",
                Planning.Resolve(store.Posts, "2", out _)?.Id == "psecond");
            Check("out-of-range number errors cleanly",
                Planning.Resolve(store.Posts, "9", out var numError) is null && numError is not null);
            Check("id prefix still resolves",
                Planning.Resolve(store.Posts, "psec", out _)?.Id == "psecond");

            store.RecordUndo("add", second);
            store.Save();
            var reloaded = new Store(undoPath);
            reloaded.Load();
            Check("undo add removes the post (after reload)",
                reloaded.Undo(out _) is not null && reloaded.Posts.All(p => p.Id != "psecond"));

            reloaded.RecordUndo("remove", second);
            reloaded.Undo(out _);
            Check("undo remove brings the post back",
                reloaded.Posts.Any(p => p.Id == "psecond"));

            var target = reloaded.Posts.First(p => p.Id == "pfirst");
            reloaded.RecordUndo("done", target);
            target.PostedAt = now;
            reloaded.Undo(out _);
            Check("undo done makes the post upcoming again", target.PostedAt is null);
            Check("undo with nothing recorded errors cleanly",
                reloaded.Undo(out var undoError) is null && undoError is not null);
        }
        finally
        {
            if (File.Exists(undoPath)) File.Delete(undoPath);
        }

        Console.WriteLine(failures == 0 ? "\nAll checks passed." : $"\n{failures} check(s) failed.");
        return failures == 0 ? 0 : 1;
    }
}
