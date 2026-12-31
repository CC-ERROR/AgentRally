using AgentRally.Core;
using AgentRally.Markdown;
using Avalonia;
using Avalonia.Controls;
using Desktop;
using System.IO;

static class V086Checks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("v0.8.6 check failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    public static void RunPure(string home)
    {
        // 1. MarkdownCache
        var cache = new MarkdownCache(maxEntries: 3, maxEstimatedBytes: 4096);
        var d1 = cache.GetOrParse("# Hello", @"C:\projA");
        var d1Again = cache.GetOrParse("# Hello", @"C:\projA");
        Check(ReferenceEquals(d1, d1Again) && cache.Hits == 1 && cache.Misses == 1 && cache.Count == 1,
            "MarkdownCache hits on identical markdown and project root");
        var d1OtherRoot = cache.GetOrParse("# Hello", @"C:\projB");
        Check(!ReferenceEquals(d1, d1OtherRoot) && cache.Count == 2,
            "MarkdownCache isolates entries by project root");
        cache.GetOrParse("# Two", @"C:\projA");
        cache.GetOrParse("# Three", @"C:\projA");
        Check(cache.Count == 3, "MarkdownCache enforces maxEntries limit");
        var huge = new string('a', 3000);
        cache.GetOrParse(huge, @"C:\projA");
        Check(cache.Count == 3 && cache.EstimatedBytes <= cache.MaxEstimatedBytes,
            "MarkdownCache skips oversized document without evicting cache");
        cache.Clear();
        Check(cache.Count == 0 && cache.EstimatedBytes == 0, "MarkdownCache.Clear resets count and bytes");

        // 2. SQLite summary, pagination, search-hit & FindResumableSession
        var dir = Directory.CreateDirectory(Path.Combine(home, "v086-db")).FullName;
        var projectA = Directory.CreateDirectory(Path.Combine(home, "v086-projA")).FullName;
        var projectB = Directory.CreateDirectory(Path.Combine(home, "v086-projB")).FullName;
        var sessionA = Guid.NewGuid().ToString();
        var originA = Guid.NewGuid().ToString();
        var originB = Guid.NewGuid().ToString();

        using (var db = new History(dir))
        {
            long baseTs = 1_700_000_000_000;
            for (int i = 0; i < 45; i++)
            {
                long ts = baseTs + (i / 2) * 1000;
                string key = $"turn-{i:D3}";
                db.Save(new Turn(key, "codex", sessionA, projectA, ts,
                    $"Question {i}", $"Answer body {i}\n\n```cs\nvar x = {i};\n```", "已完成",
                    Model: "gpt-5", Source: "antigravity",
                    SourceSessionId: i == 0 ? originA : "", SourceSessionTitle: i == 0 ? "Long thread" : ""));
            }

            var summaries = db.ReadSessionSummaries();
            Check(summaries.Count == 1 && summaries[0].TurnCount == 45 && summaries[0].Latest.Answer == "" &&
                summaries[0].Latest.SourceSessionId == originA && !summaries[0].HasRunning,
                "ReadSessionSummaries omits answer bodies and preserves count and origin");

            var collected = new List<Turn>();
            long? cursorTs = null;
            string? cursorKey = null;
            int pages = 0;
            while (true)
            {
                var page = db.ReadSessionPage("codex", sessionA, "", pageSize: 10, cursorTs, cursorKey);
                pages++;
                Check(page.TotalCount == 45 && page.Turns.Count <= 10, "page size bounded to 10");
                collected.InsertRange(0, page.Turns);
                if (!page.HasMore) break;
                cursorTs = page.CursorStarted;
                cursorKey = page.CursorKey;
            }
            Check(pages == 5 && collected.Count == 45 && collected.Select(x => x.Key).Distinct().Count() == 45,
                "cursor pagination walks all 45 turns (with tied timestamps) without duplicates or gaps");

            var toDeep = db.ReadSessionToTurn("codex", sessionA, "", "turn-004", pageSize: 10);
            Check(toDeep.Turns.Any(x => x.Key == "turn-004") && toDeep.HasMore,
                "ReadSessionToTurn loads down to deep search hit while keeping older turns paginated");

            var matched = db.FindResumableSession("codex", projectA, write: false, source: "antigravity",
                sourceSessionId: originA, sandboxShell: false, fullAccess: false, _ => true);
            Check(matched == sessionA, "FindResumableSession matches same origin, target, folder and access");
            Check(db.FindResumableSession("codex", projectA, write: true, source: "antigravity",
                sourceSessionId: originA, sandboxShell: false, fullAccess: false, _ => true) == null,
                "FindResumableSession blocks permission escalation");
            Check(db.FindResumableSession("codex", projectB, write: false, source: "antigravity",
                sourceSessionId: originA, sandboxShell: false, fullAccess: false, _ => true) == null,
                "FindResumableSession blocks cross-directory resume");
            Check(db.FindResumableSession("codex", projectA, write: false, source: "antigravity",
                sourceSessionId: originB, sandboxShell: false, fullAccess: false, _ => true) == null,
                "FindResumableSession blocks cross-origin resume");

            var recent = db.ReadRecentSessions(limit: 5, source: "antigravity", sourceSessionId: originA, target: "codex", folder: projectA);
            Check(recent.Count == 1 && recent[0].SessionId == sessionA && recent[0].Turns == 45,
                "ReadRecentSessions returns matching resumable session metadata");
        }

        // 3. Concurrent multi-writer + delete consistency
        var concDir = Directory.CreateDirectory(Path.Combine(home, "v086-concurrent")).FullName;
        var deleteSession = Guid.NewGuid().ToString();
        var deleteTurn = new Turn("del-0", "codex", deleteSession, projectA, 1000, "to delete", "", "进行中");
        using (var initDb = new History(concDir)) initDb.Save(deleteTurn);

        var t1 = Task.Run(() =>
        {
            using var w1 = new History(concDir);
            for (int i = 0; i < 30; i++)
                w1.Save(new Turn($"w1-{i}", "codex", "s-w1", projectA, 2000 + i, $"q1-{i}", $"a1-{i}", "已完成"));
        });
        var t2 = Task.Run(() =>
        {
            using var w2 = new History(concDir);
            for (int i = 0; i < 30; i++)
                w2.Save(new Turn($"w2-{i}", "claude", "s-w2", projectA, 3000 + i, $"q2-{i}", $"a2-{i}", "已完成"));
        });
        var t3 = Task.Run(() =>
        {
            using var wd = new History(concDir);
            wd.DeleteSession(deleteTurn);
            bool resurrected = wd.Save(deleteTurn with { State = "已完成", Answer = "late" }, requireExisting: true);
            if (resurrected) throw new Exception("Deleted turn resurrected");
        });
        Task.WaitAll(t1, t2, t3);
        var afterConc = History.ReadExisting(concDir);
        Check(afterConc.Count == 60 && afterConc.All(x => x.Key != "del-0") &&
            afterConc.Select(x => x.Key).Distinct().Count() == 60,
            "concurrent writers and deletion preserve all turns without duplicates or resurrection");
    }

    public static void RunUi(string home, bool english)
    {
        AvaloniaHarness.EnsureInitialized();
        var originalHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        var originalLang = Environment.GetEnvironmentVariable("AGENT_RALLY_LANG");
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "v086-ui-" + (english ? "en" : "zh"))).FullName;
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", sandbox);
        Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", english ? "en" : "zh");

        try
        {
            var pref = new Preferences
            {
                SetupCompleted = true,
                SetupVersion = Preferences.CurrentSetupVersion,
                Theme = "dark",
                TextSize = 14,
                RefreshSeconds = 0
            };
            pref.Save();

            var folder = Directory.CreateDirectory(Path.Combine(sandbox, "Proj")).FullName;
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var longSession = Guid.NewGuid().ToString();
            var sFileEdit = Guid.NewGuid().ToString();
            var sWorkspace = Guid.NewGuid().ToString();
            var sSandbox = Guid.NewGuid().ToString();
            var sFull = Guid.NewGuid().ToString();

            using (var db = new History(sandbox))
            {
                for (int i = 1; i <= 15; i++)
                {
                    var uniqueToken = i == 2 ? "DEEP_NEEDLE_TOKEN_086" : $"body-{i}";
                    var answer = $"### Turn {i}\n\nParagraph {uniqueToken}\n\n```csharp\nConsole.WriteLine({i});\n```\n\n- item A\n- item B\n";
                    db.Save(new Turn($"long-{i:D2}", "codex", longSession, folder, now + i * 1000,
                        $"Ask {i}", answer, "已完成", Model: "model-1", Source: "antigravity"));
                }
                db.Save(new Turn("fe-1", "claude", sFileEdit, folder, now - 10000, "Edit file", "Done", "已完成", Write: true, Source: "codex"));
                db.Save(new Turn("ww-1", "codex", sWorkspace, folder, now - 20000, "Edit workspace", "Done", "已完成", Write: true, Source: "antigravity"));
                db.Save(new Turn("ss-1", "claude", sSandbox, folder, now - 30000, "Run sandbox", "Done", "已完成", Write: true, SandboxShell: true, Source: "codex"));
                db.Save(new Turn("fa-1", "codex", sFull, folder, now - 40000, "Full access", "Done", "已完成", Write: true, FullAccess: true, Source: "antigravity"));
            }

            var vm = new WorkspaceViewModel { Home = sandbox, PageSize = 6 };
            var win = new MainWindow(vm)
            {
                Width = 1040,
                Height = 680,
                CopyFeedbackDuration = TimeSpan.FromMilliseconds(50)
            };
            var copied = new List<string>();
            win.ClipboardWriter = s => { copied.Add(s); return true; };

            win.Show();
            try
            {
                AvaloniaHarness.Flush(win);
                var list = win.FindControl<ListBox>("Threads")!;
                var scroll = win.FindControl<ScrollViewer>("Scroll")!;
                var body = win.FindControl<StackPanel>("Body")!;
                var sub = win.FindControl<TextBlock>("Sub")!;

                // 1. Fixed page size
                Check(win.LoadedTurns.Count == 6 && win.HasMoreOlderTurns &&
                    sub.Text!.Contains(english ? "15 turns" : "15 轮"),
                    "initial session load uses fixed page size while showing total turn count");
                Check(win.ParseCache.Count > 0, "MarkdownCache populated on session render");

                // 2. Single-answer one-click copy
                var copyBtns = AvaloniaHarness.FindAll<Button>(body).Where(b => Equals(b.Tag, "CopyAnswerButton")).ToArray();
                Check(copyBtns.Length == 6, "every non-empty assistant answer has a one-click copy button");
                AvaloniaHarness.Click(copyBtns[0]);
                AvaloniaHarness.Flush(win);
                Check(copied.Count == 1 && copied[0] == win.LoadedTurns[0].Answer &&
                    Equals(copyBtns[0].Content, english ? "Copied" : "已复制"),
                    "single-answer copy copies exact raw answer with feedback");

                // 3. Same-session refresh preserves mid-scroll position
                Check(scroll.ScrollBarMaximum.Y > 100, "multi-turn session is scrollable");
                double midOffset = Math.Round(scroll.ScrollBarMaximum.Y * 0.5);
                scroll.Offset = new Vector(0, midOffset);
                AvaloniaHarness.Flush(win);
                vm.Refresh();
                AvaloniaHarness.Flush(win);
                Check(Math.Abs(scroll.Offset.Y - midOffset) <= 4,
                    "same-session refresh preserves reading scroll position");

                // 4. Near-bottom refresh auto-follows appended turn
                scroll.Offset = new Vector(0, scroll.ScrollBarMaximum.Y);
                AvaloniaHarness.Flush(win);
                double oldScrollable = scroll.ScrollBarMaximum.Y;
                using (var db = new History(sandbox))
                {
                    db.Save(new Turn("long-16", "codex", longSession, folder, now + 16 * 1000,
                        "Ask 16", "### Turn 16\n\nAppended reply.", "已完成", Model: "model-1", Source: "antigravity"));
                }
                var pollTask = vm.PollAsync();
                while (!pollTask.IsCompleted)
                {
                    Thread.Sleep(10);
                    AvaloniaHarness.Flush(win);
                }
                Check(pollTask.GetAwaiter().GetResult(), "background poll detects appended turn");
                AvaloniaHarness.Flush(win);
                Check(scroll.ScrollBarMaximum.Y > oldScrollable &&
                    Math.Abs(scroll.ScrollBarMaximum.Y - scroll.Offset.Y) <= 4,
                    "same-session refresh near bottom auto-follows appended turn");

                // 5. LoadOlderTurns prepends older page and keeps reading position
                int beforeCount = win.LoadedTurns.Count;
                scroll.Offset = new Vector(0, 120);
                AvaloniaHarness.Flush(win);
                double offsetBeforeOlder = scroll.Offset.Y;
                double extentBeforeOlder = scroll.Extent.Height;
                Check(win.LoadOlderTurns() && win.LoadedTurns.Count == beforeCount + 6,
                    "LoadOlderTurns prepends older page");
                AvaloniaHarness.Flush(win);
                double expectedOffset = offsetBeforeOlder + (scroll.Extent.Height - extentBeforeOlder);
                Check(Math.Abs(scroll.Offset.Y - expectedOffset) <= 6,
                    "loading older turns preserves reading position");

                // 6. Switching to a different session resets scroll to top
                var otherRow = list.ItemsSource!.OfType<LibraryRow>().First(r => r.Item?.Key == "fe-1");
                list.SelectedItem = otherRow;
                AvaloniaHarness.Flush(win);
                Check(scroll.Offset.Y == 0 && win.LoadedTurns.Count == 1,
                    "switching to another session resets scroll to top");

                var originalTree = vm.Tree;
                using (var db = new History(sandbox))
                    db.Save(win.LoadedTurns.Single() with { Answer = "Edit" });
                AvaloniaHarness.WaitFor(win, vm.PollAsync());
                Check(win.LoadedTurns.Single().Answer == "Edit" && vm.Tree == originalTree,
                    "equal-length answer-only update refreshes the loaded page and reuses the sidebar tree");

                // 7. Search locates deep turn outside initial page
                var search = win.FindControl<TextBox>("Search")!;
                search.Text = "outdated query";
                AvaloniaHarness.Flush(win);
                var superseded = vm.FilteringTask;
                search.Text = "DEEP_NEEDLE_TOKEN_086";
                AvaloniaHarness.Flush(win); AvaloniaHarness.WaitFor(win, vm.FilteringTask);
                AvaloniaHarness.WaitFor(win, superseded);
                Check(vm.Sessions.Count == 1 && win.LoadedTurns.Any(x => x.Key == "long-02"),
                    "search locates deep matching turn beyond initial page");
                search.Text = "";
                AvaloniaHarness.Flush(win); AvaloniaHarness.WaitFor(win, vm.FilteringTask);

                // 8. Access 5-level filter
                foreach (var (access, expectedKey) in new[]
                {
                    ("read-only", "long-16"),
                    ("file-edit", "fe-1"),
                    ("workspace-write", "ww-1"),
                    ("sandbox-shell", "ss-1"),
                    ("full-access", "fa-1")
                })
                {
                    vm.Limit(access: access);
                    AvaloniaHarness.Flush(win); AvaloniaHarness.WaitFor(win, vm.FilteringTask);
                    Check(vm.Sessions.Count == 1 && vm.Sessions[0].Key == expectedKey,
                        $"Access filter matches {access}");
                }
                vm.Limit();
                AvaloniaHarness.Flush(win); AvaloniaHarness.WaitFor(win, vm.FilteringTask);
                Check(vm.Sessions.Count == 5, "clearing Access filter restores all sessions");
            }
            finally
            {
                win.Close();
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", originalHome);
            Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", originalLang);
        }
    }
}
