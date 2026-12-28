using AgentRally.Core;
using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.IO;

static class PerformanceChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Performance check failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    public static void Run(string home, int[] scales)
    {
        Console.WriteLine("| Scale | Build (ms) | Summary (ms) | Sessions | FirstPage (ms) | PageTurns | Search (ms) | Export (ms) |");
        Console.WriteLine("| ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
        foreach (var totalTurns in scales)
        {
            var dir = Directory.CreateDirectory(Path.Combine(home, $"perf-{totalTurns}")).FullName;
            var sw = Stopwatch.StartNew();
            string longSession = "long-session-001";
            int longTurns = Math.Min(500, totalTurns / 2);
            int shortTurns = totalTurns - longTurns;
            using (var init = new History(dir)) { }

            using (var conn = new SqliteConnection(new SqliteConnectionStringBuilder
                { DataSource = Path.Combine(dir, "AgentRally.db"), Pooling = false }.ToString()))
            {
                conn.Open();
                using var tx = conn.BeginTransaction();
                using var cmd = conn.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO turns (id,target,session,folder,started,question,answer,state,model)
                    VALUES ($id,$target,$session,$folder,$started,$q,$a,$state,$model);
                    INSERT INTO turn_routes VALUES ($id,$source,'','',$model);
                    """;
                var pId = cmd.Parameters.Add("$id", SqliteType.Text);
                var pTarget = cmd.Parameters.Add("$target", SqliteType.Text);
                var pSession = cmd.Parameters.Add("$session", SqliteType.Text);
                var pFolder = cmd.Parameters.Add("$folder", SqliteType.Text);
                var pStarted = cmd.Parameters.Add("$started", SqliteType.Integer);
                var pQ = cmd.Parameters.Add("$q", SqliteType.Text);
                var pA = cmd.Parameters.Add("$a", SqliteType.Text);
                var pState = cmd.Parameters.Add("$state", SqliteType.Text);
                var pModel = cmd.Parameters.Add("$model", SqliteType.Text);
                var pSource = cmd.Parameters.Add("$source", SqliteType.Text);

                string richAnswer = "# Summary\n\n```csharp\nfor (int i = 0; i < 10; i++) Console.WriteLine(i);\n```\n\n| C1 | C2 | C3 | C4 |\n| --- | --- | --- | --- |\n| A | B | C | D |\n";
                long ts = 1_700_000_000_000;
                for (int i = 0; i < longTurns; i++)
                {
                    pId.Value = $"L-{i:D6}";
                    pTarget.Value = "codex";
                    pSession.Value = longSession;
                    pFolder.Value = @"C:\PerfProject";
                    pStarted.Value = ts + (i / 2) * 1000;
                    pQ.Value = $"Long session question {i}";
                    pA.Value = i == 5 ? richAnswer + "\nPERF_NEEDLE_LONG" : richAnswer;
                    pState.Value = i == longTurns - 1 ? "进行中" : "已完成";
                    pModel.Value = "gpt-5";
                    pSource.Value = "antigravity";
                    cmd.ExecuteNonQuery();
                }
                for (int i = 0; i < shortTurns; i++)
                {
                    int sessIdx = i / 2;
                    pId.Value = $"S-{i:D6}";
                    pTarget.Value = (sessIdx % 3) switch { 0 => "codex", 1 => "claude", _ => "antigravity" };
                    pSession.Value = $"short-{sessIdx:D6}";
                    pFolder.Value = @"C:\PerfProject";
                    pStarted.Value = ts + 1_000_000 + i * 10;
                    pQ.Value = $"Short question {i}";
                    pA.Value = $"Short answer {i}";
                    pState.Value = "已完成";
                    pModel.Value = "gpt-5";
                    pSource.Value = "codex";
                    cmd.ExecuteNonQuery();
                }
                tx.Commit();
            }
            long buildMs = sw.ElapsedMilliseconds;

            sw.Restart();
            var summaries = History.ReadExistingSummaries(dir, out _, out _);
            long summaryMs = sw.ElapsedMilliseconds;
            Check(summaries.Sum(s => s.TurnCount) == totalTurns && summaries.All(s => s.Latest.Answer == ""),
                $"perf({totalTurns}): summaries count exact without loading answer bodies");

            sw.Restart();
            var page = History.ReadExistingSessionPage(dir, "codex", longSession, "", pageSize: 30);
            long pageMs = sw.ElapsedMilliseconds;
            Check(page.Turns.Count == 30 && page.TotalCount == longTurns && page.HasMore,
                $"perf({totalTurns}): fixed page size loads 30 turns regardless of total history");

            sw.Restart();
            var hits = History.SearchExistingGroups(dir, "PERF_NEEDLE_LONG", "", "", "", "");
            long searchMs = sw.ElapsedMilliseconds;
            Check(hits.Count == 1 && hits.Values.Single() == "L-000005",
                $"perf({totalTurns}): search locates needle turn");

            var longSummary = summaries.Single(s => s.Latest.Session == longSession).Latest;
            sw.Restart();
            var fullLong = History.ReadExistingSession(dir, longSummary);
            var md = History.Markdown(longSummary, fullLong);
            long exportMs = sw.ElapsedMilliseconds;
            Check(fullLong.Count == longTurns && md.Contains("PERF_NEEDLE_LONG"),
                $"perf({totalTurns}): export includes all turns");

            Console.WriteLine($"| {totalTurns:N0} | {buildMs} | {summaryMs} | {summaries.Count:N0} | {pageMs} | {page.Turns.Count} | {searchMs} | {exportMs} |");
        }
    }
}
