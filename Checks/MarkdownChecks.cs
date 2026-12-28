using AgentRally.Core;
using AgentRally.Markdown;
using Desktop;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

static class MarkdownChecks
{
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception("Markdown check failed: " + name);
        Console.WriteLine("PASS " + name);
    }

    public static void RunPure()
    {
        // 1. Mixed CJK/English typography, headings, emphasis, blockquote, rule, inline code
        var mixed = """
            # 一级标题 Title 1

            ## 二级标题 Section

            普通段落包含 **粗体 Bold**、*斜体 Italic*、***粗斜体***、~~删除线~~ 以及行内代码 `var x = 1 + 2;`。

            > 引用第一段，含 `inline` 与 **重点**。
            >
            > > 嵌套引用第二层。

            ---

            ### 嵌套列表 Nested Lists

            3. 第一项 ordered item
               - 无序子项 A
                 - 深层子项 A.1
               - 无序子项 B
            4. 第二项含行内代码 `foo()`
               1. 嵌套有序 1
               2. 嵌套有序 2
            """;
        var doc = MarkdownReader.Parse(mixed);
        Check(doc.Blocks.OfType<MdHeading>().Count() == 3 &&
            doc.Blocks.OfType<MdHeading>().ElementAt(0).Level == 1 &&
            doc.Blocks.OfType<MdHeading>().ElementAt(1).Level == 2 &&
            doc.Blocks.OfType<MdHeading>().ElementAt(2).Level == 3, "headings H1-H3 parsed");
        Check(doc.Blocks.OfType<MdRule>().Count() == 1, "horizontal rule parsed");

        var para = doc.Blocks.OfType<MdParagraph>().First();
        Check(HasInline<MdEmphasis>(para.Inlines, e => e.Style == MdEmphasisStyle.Bold) &&
            HasInline<MdEmphasis>(para.Inlines, e => e.Style == MdEmphasisStyle.Italic) &&
            HasInline<MdEmphasis>(para.Inlines, e => e.Style == MdEmphasisStyle.Strikethrough) &&
            HasInline<MdCodeSpan>(para.Inlines, c => c.Code == "var x = 1 + 2;"),
            "mixed CJK/English bold, italic, strikethrough and inline code");

        var quote = doc.Blocks.OfType<MdQuote>().Single();
        Check(quote.Blocks.OfType<MdParagraph>().Any() && quote.Blocks.OfType<MdQuote>().Any(),
            "nested blockquotes parsed");

        var topList = doc.Blocks.OfType<MdList>().Single();
        Check(topList.Ordered && topList.Start == 3 && topList.Items.Count == 2, "ordered list with custom start");
        var nestedUnordered = topList.Items[0].Blocks.OfType<MdList>().Single();
        var deepUnordered = nestedUnordered.Items[0].Blocks.OfType<MdList>().Single();
        var nestedOrdered = topList.Items[1].Blocks.OfType<MdList>().Single();
        Check(!nestedUnordered.Ordered && !deepUnordered.Ordered && nestedOrdered.Ordered && nestedOrdered.Start == 1,
            "nested ordered and unordered lists");

        // 2. Code blocks (fenced + indented) copy fidelity: preserve indentation and internal blank lines
        var fencedSample = "```python title=\"demo\"\r\ndef greet(name):\r\n    if not name:\r\n        return \"\"\r\n\r\n\r\n    return f\"Hello, {name}\"\r\n```";
        var fencedDoc = MarkdownReader.Parse(fencedSample);
        var fencedCode = fencedDoc.Blocks.OfType<MdCodeBlock>().Single();
        var expectedPython = "def greet(name):\n    if not name:\n        return \"\"\n\n\n    return f\"Hello, {name}\"";
        Check(fencedCode.Fenced && fencedCode.Language == "python" && fencedCode.Code == expectedPython,
            "fenced code block preserves indentation, double blank lines and language token");

        var leadingBlankSample = "```text\n\n  indented first\n\n\tTabbed line\n```";
        var leadingBlankCode = MarkdownReader.Parse(leadingBlankSample).Blocks.OfType<MdCodeBlock>().Single();
        Check(leadingBlankCode.Code == "\n  indented first\n\n\tTabbed line",
            "fenced code block preserves leading blank line, spaces and tabs");

        var indentedSample = "Paragraph:\n\n    line1()\n      nested_indent()\n\n    line2()\n";
        var indentedCode = MarkdownReader.Parse(indentedSample).Blocks.OfType<MdCodeBlock>().Single();
        Check(!indentedCode.Fenced && indentedCode.Language == "" &&
            indentedCode.Code == "line1()\n  nested_indent()\n\nline2()",
            "indented code block preserves relative indentation and internal blank lines");

        // 3. Tables: normal aligned, ragged/incomplete, and malformed non-table
        var tableSample = """
            | 项目 | 状态 | 耗时 |
            | :--- | :---: | ---: |
            | **解析** | `OK` | 12ms |
            | [文档](https://example.com/guide) | 缺列 |
            | 溢出 | A | B | 多余列 |
            """;
        var table = MarkdownReader.Parse(tableSample).Blocks.OfType<MdTable>().Single();
        Check(table.Columns.Count == 4 &&
            table.Columns[0].Alignment == MdAlignment.Left &&
            table.Columns[1].Alignment == MdAlignment.Center &&
            table.Columns[2].Alignment == MdAlignment.Right &&
            table.Rows.Count == 4 &&
            table.Rows[0].IsHeader &&
            table.Rows.All(r => r.Cells.Count == 4),
            "GFM table alignments and ragged row normalization");
        Check(HasInline<MdLink>(table.Rows[2].Cells[0].Inlines, l => l.Uri.AbsoluteUri == "https://example.com/guide"),
            "safe https link inside table cell");

        var brokenTable = "| 列A | 列B |\n| 缺少分隔行 | 仍应可读 |";
        var brokenDoc = MarkdownReader.Parse(brokenTable);
        Check(brokenDoc.Blocks.Count > 0 && CollectAllText(brokenDoc).Contains("缺少分隔行"),
            "incomplete pipe table without separator remains readable");

        // 4. Malformed / unclosed / pathological nesting
        var unclosedFence = "前缀说明\n\n```json\n{\n  \"key\": \"value\"\n";
        var unclosedDoc = MarkdownReader.Parse(unclosedFence);
        var unclosedCode = unclosedDoc.Blocks.OfType<MdCodeBlock>().Single();
        Check(unclosedCode.Language == "json" && unclosedCode.Code == "{\n  \"key\": \"value\"",
            "unclosed fenced code block remains readable");

        var unclosedEmphasis = "文本 **未闭合粗体 和 ~~未闭合删除线 与 `未闭合代码";
        var unclosedEmDoc = MarkdownReader.Parse(unclosedEmphasis);
        Check(CollectAllText(unclosedEmDoc).Contains("未闭合粗体") && CollectAllText(unclosedEmDoc).Contains("未闭合代码"),
            "unclosed emphasis and code span remain readable");

        var deepQuotes = string.Concat(Enumerable.Repeat("> ", 60)) + "deep-quote-leaf";
        var deepQuoteDoc = MarkdownReader.Parse(deepQuotes);
        Check(CollectAllText(deepQuoteDoc).Contains("deep-quote-leaf"), "deeply nested blockquotes survive depth guard");

        var deepLists = string.Join("\n", Enumerable.Range(0, 45).Select(i => new string(' ', i * 2) + "- item" + i));
        var deepListDoc = MarkdownReader.Parse(deepLists);
        Check(CollectAllText(deepListDoc).Contains("item44"), "deeply nested lists survive depth guard");

        Check(MarkdownReader.Parse("").Blocks.Count == 0 && MarkdownReader.Parse(null).Blocks.Count == 0,
            "empty and null markdown inputs return empty document");

        // 5. Security boundaries: untrusted HTML, images, unsafe link schemes vs safe http/https
        string[] unsafeUrls =
        [
            "javascript:alert(1)",
            "JAVASCRIPT:alert(1)",
            "file:///C:/Windows/win.ini",
            "file://server/share/run.exe",
            @"C:\Windows\System32\cmd.exe",
            "../secret.md",
            "./local.txt",
            "cmd:///c/calc",
            "ms-msdt:/id",
            "data:text/html,<script>alert(1)</script>",
            "mailto:user@example.com",
            "codex://threads/123",
            "http://",
            "https:///missing-host",
            "http://example.com\n/injected",
            ""
        ];
        foreach (var bad in unsafeUrls)
            Check(!SafeExternalLink.TryCreate(bad, out _), "reject unsafe url: " + bad);

        Check(SafeExternalLink.TryCreate("https://example.com/docs?a=1#top", out var okHttps) &&
            okHttps?.AbsoluteUri == "https://example.com/docs?a=1#top", "accept valid https url");
        Check(SafeExternalLink.TryCreate("http://localhost:8080/health", out var okHttp) &&
            okHttp?.Scheme == "http", "accept valid http url");

        var untrusted = """
            <script>alert('xss')</script>
            <a href="https://evil.example/raw-html">raw-html-link</a>
            <img src="https://evil.example/pixel.png" onerror="alert(1)">

            ![远程图片](https://evil.example/track.png)
            ![](file:///C:/Windows/win.ini)

            [js](javascript:alert(1))
            [local](file:///C:/Windows/win.ini)
            [rel](../README.md)
            [cmd](cmd:///c/calc)
            [mail](mailto:test@example.com)
            [safe-https](https://example.com/safe?x=1)
            [safe-http](http://example.org/plain)
            <https://example.com/auto>
            <file:///C:/Windows/win.ini>
            """;
        var secDoc = MarkdownReader.Parse(untrusted);
        var links = CollectAllLinks(secDoc);
        Check(links.Count == 3 &&
            links.Select(l => l.Uri.AbsoluteUri).SequenceEqual([
                "https://example.com/safe?x=1",
                "http://example.org/plain",
                "https://example.com/auto"
            ]),
            "only validated absolute http/https links survive untrusted markdown");
        var secText = CollectAllText(secDoc);
        Check(secText.Contains("<script>alert('xss')</script>") &&
            secText.Contains("[远程图片]") &&
            secText.Contains("[image]") &&
            secText.Contains("js") &&
            secText.Contains("local"),
            "raw HTML, images and blocked links degrade to inert plain text");

        // 6. Project-scoped local file:/// links
        var fakeRoot = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "AgentRallyFileLinkRoot"));
        var inProjectFile = Path.Combine(fakeRoot, "Core", "Runner.cs");
        var inProjectSpaceFile = Path.Combine(fakeRoot, "sub dir", "note 1.txt");
        var siblingCollisionFile = Path.Combine(Path.GetTempPath(), "AgentRallyFileLinkRoot2", "secret.txt");
        var outsideFile = Path.Combine(Path.GetTempPath(), "outside.txt");

        var inProjectUri = new Uri(inProjectFile).AbsoluteUri + "#L10-L20";
        var inProjectSpaceUri = new Uri(inProjectSpaceFile).AbsoluteUri;
        var traversalUri = new Uri(fakeRoot + Path.DirectorySeparatorChar).AbsoluteUri + "../outside.txt";
        var siblingUri = new Uri(siblingCollisionFile).AbsoluteUri;
        var outsideUri = new Uri(outsideFile).AbsoluteUri;

        Check(!SafeLocalFileLink.TryResolve(inProjectUri, null, out _), "reject local file link without project root");
        Check(SafeLocalFileLink.TryResolve(inProjectUri, fakeRoot, out var resolvedIn) &&
            string.Equals(resolvedIn, inProjectFile, StringComparison.OrdinalIgnoreCase),
            "resolve in-project file:/// link and strip line fragment");
        Check(SafeLocalFileLink.TryResolve(inProjectSpaceUri, fakeRoot, out var resolvedSpace) &&
            string.Equals(resolvedSpace, inProjectSpaceFile, StringComparison.OrdinalIgnoreCase),
            "resolve URL-encoded in-project file:/// link");
        Check(!SafeLocalFileLink.TryResolve(traversalUri, fakeRoot, out _), "reject traversal outside project root");
        Check(!SafeLocalFileLink.TryResolve(siblingUri, fakeRoot, out _), "reject sibling prefix-collision folder");
        Check(!SafeLocalFileLink.TryResolve(outsideUri, fakeRoot, out _), "reject file outside project root");
        Check(!SafeLocalFileLink.TryResolve("file://server/share/run.exe", fakeRoot, out _), "reject UNC file link");

        var fileLinkMd = $"[Runner.cs]({inProjectUri})、[note]({inProjectSpaceUri})、[outside]({outsideUri})、[win](file:///C:/Windows/win.ini)";
        var fileLinkDoc = MarkdownReader.Parse(fileLinkMd, fakeRoot);
        var fileLinks = CollectAllFileLinks(fileLinkDoc);
        Check(fileLinks.Count == 2 &&
            string.Equals(fileLinks[0].FullPath, inProjectFile, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(fileLinks[1].FullPath, inProjectSpaceFile, StringComparison.OrdinalIgnoreCase),
            "MarkdownReader emits MdFileLink only for in-project file:/// links");
    }

    public static void RunWpf(string home, bool english)
    {
        var originalHome = Environment.GetEnvironmentVariable("AGENT_RALLY_HOME");
        var originalLang = Environment.GetEnvironmentVariable("AGENT_RALLY_LANG");
        var sandbox = Directory.CreateDirectory(Path.Combine(home, "md-wpf-" + (english ? "en" : "zh"))).FullName;
        Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", sandbox);
        Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", english ? "en" : "zh");

        try
        {
            var pref = new Preferences
            {
                SetupCompleted = true,
                SetupVersion = Preferences.CurrentSetupVersion,
                Theme = english ? "light" : "dark",
                TextSize = 15,
                RefreshSeconds = 0
            };
            pref.Save();

            var folder = Directory.CreateDirectory(Path.Combine(sandbox, "DemoProject")).FullName;
            var projectFile = Path.Combine(folder, "Core", "Runner.cs");
            Directory.CreateDirectory(Path.GetDirectoryName(projectFile)!);
            File.WriteAllText(projectFile, "// sample");
            var projectFileUri = new Uri(projectFile).AbsoluteUri + "#L1-L5";
            var outsideFileUri = new Uri(Path.Combine(sandbox, "outside.txt")).AbsoluteUri;

            var longCodeLine = "const payload = \"" + new string('x', 160) + "\";";
            var expectedCode = "def check(items):\n    for item in items:\n        print(item)\n\n    " + longCodeLine;
            var answer1 =
                "# 方案总结 Summary\n\n" +
                $"包含 **粗体**、*斜体*、~~旧方案~~、`InlineCode()`、[Runner.cs]({projectFileUri}) 和 [安全文档](https://example.com/docs?v=1)。\n\n" +
                $"不可信项：[脚本](javascript:alert(1))、[本地](file:///C:/Windows/win.ini)、[越界]({outsideFileUri})、![禁图](https://evil.example/img.png)、<script>alert(1)</script>。\n\n" +
                "> 引用内容：确保安全边界。\n\n" +
                "---\n\n" +
                "1. 第一步\n" +
                "   - 子步骤 A\n" +
                "   - 子步骤 B\n" +
                "2. 第二步\n\n" +
                "```python\n" + expectedCode + "\n```\n\n" +
                "    indented_block()\n\n" +
                "      deeper_line()\n\n" +
                "| 列1 | 列2 | 列3 | 列4 | 列5 | 列6 | 列7 | 列8 | 列9 | 列10 |\n" +
                "| --- | :---: | ---: | --- | --- | --- | --- | --- | --- | --- |\n" +
                "| Alpha值1 | Beta值2 | Gamma值3 | Delta值4 | Epsilon值5 | Zeta值6 | Eta值7 | Theta值8 | Iota值9 | Kappa值10 |\n" +
                "| [表内链接](http://example.org/table) | 短行 |\n";

            var answer2 = "## 第二轮回复\n\n- 独立切换检查\n- `kept_rendered`";
            var sessionId = Guid.NewGuid().ToString();
            var now = DateTimeOffset.Now.ToUnixTimeMilliseconds();

            var turn1 = new Turn(Guid.NewGuid().ToString(), "codex", sessionId, folder, now,
                "# 用户提问不应渲染\n**保持纯文本**", answer1, "已完成", Source: "antigravity", Model: "model-x");
            var turn2 = new Turn(Guid.NewGuid().ToString(), "codex", sessionId, folder, now + 1000,
                "第二轮提问", answer2, "已完成", Source: "antigravity", Model: "model-x");
            var turnPending = new Turn(Guid.NewGuid().ToString(), "codex", sessionId, folder, now + 2000,
                "第三轮提问", "", "进行中", Source: "antigravity", Model: "model-x");
            var turnEmpty = new Turn(Guid.NewGuid().ToString(), "codex", sessionId, folder, now + 3000,
                "第四轮提问", "", "已完成", Source: "antigravity", Model: "model-x");
            var otherSession = new Turn(Guid.NewGuid().ToString(), "claude", Guid.NewGuid().ToString(), folder, now + 4000,
                "另一个会话", "独立 **内容**", "已完成", Source: "codex", Model: "model-y");

            using (var db = new History(sandbox))
            {
                db.Save(turn1);
                db.Save(turn2);
                db.Save(turnPending);
                db.Save(turnEmpty);
                db.Save(otherSession);
                // Verify raw storage and Markdown export remain exact
                var stored = db.Read().Single(x => x.Key == turn1.Key);
                Check(stored.Answer == answer1, "SQLite preserves exact raw Markdown answer");
                Check(History.Markdown(stored, [stored]).Contains(answer1), "session Markdown export preserves raw answer");
            }

            var vm = new WorkspaceViewModel { Home = sandbox };
            var win = new MainWindow(vm)
            {
                ShowInTaskbar = false,
                ShowActivated = false,
                WindowStartupLocation = WindowStartupLocation.Manual,
                Left = -16000,
                Top = -16000,
                Width = 1040,
                Height = 700
            };

            var copiedPayloads = new List<string>();
            var openedLinks = new List<Uri>();
            var openedDirs = new List<string>();
            win.ClipboardWriter = text => { copiedPayloads.Add(text); return true; };
            win.LinkOpener = uri => openedLinks.Add(uri);
            win.FileDirectoryOpener = path => openedDirs.Add(path);

            void Flush()
            {
                win.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
                win.UpdateLayout();
            }

            win.Show();
            try
            {
                Flush();
                // Select the 4-turn session explicitly
                var list = (ListBox)win.FindName("Threads");
                var targetRow = list.Items.OfType<LibraryRow>().Single(r => r.Item?.Group == turn1.Group);
                list.SelectedItem = targetRow;
                Flush();

                var mainScroll = (ScrollViewer)win.FindName("Scroll");
                var body = (StackPanel)win.FindName("Body");

                // 1. Questions & empty status turns stay plain text, and no RawToggle button is shown
                var toggles = FindVisualChildren<Button>(body).Where(b => Equals(b.Tag, "RawToggle")).ToArray();
                Check(toggles.Length == 0, "no raw/rendered toggle buttons are shown");

                var topBorders = body.Children.OfType<Border>().ToArray();
                var questionBoxes = topBorders.Where(b => b.Child is TextBox && b.HorizontalAlignment == HorizontalAlignment.Right)
                    .Select(b => (TextBox)b.Child).ToArray();
                Check(questionBoxes.Length == 4 && questionBoxes[0].Text == turn1.Question,
                    "questions stay plain text without Markdown rendering");

                var statusBoxes = topBorders.Where(b => !Equals(b.Tag, "AnswerContent") && b.HorizontalAlignment == HorizontalAlignment.Stretch)
                    .Select(b => b.Child).OfType<TextBox>().ToArray();
                Check(statusBoxes.Length == 2 &&
                    statusBoxes[0].Text == (english ? "Waiting for a reply…" : "等待回复…") &&
                    statusBoxes[1].Text == (english ? "No final response" : "未找到最终回复"),
                    "empty and pending assistant status messages stay plain text");

                // 2. Rendered answer structure, no Images loaded, headings/lists/quotes/inline styles present
                var answerContainers = topBorders.Where(b => Equals(b.Tag, "AnswerContent")).ToArray();
                Check(answerContainers.Length == 2 &&
                    answerContainers.All(c => c.Child is StackPanel { Tag: "MarkdownBody" }),
                    "non-empty assistant answers default to rendered Markdown");
                Check(!FindVisualChildren<Image>(answerContainers[0]).Any(),
                    "no WPF Image controls created for untrusted markdown");

                var proseViewers = FindVisualChildren<FlowDocumentScrollViewer>(answerContainers[0])
                    .Where(v => Equals(v.Tag, "MarkdownProse")).ToArray();
                Check(proseViewers.Length >= 1 && proseViewers.All(v => v.IsSelectionEnabled),
                    "prose viewers support text selection");

                // Verify actual cross-paragraph selection in WPF FlowDocumentScrollViewer
                var firstViewer = proseViewers[0];
                firstViewer.Selection.Select(firstViewer.Document.ContentStart, firstViewer.Document.ContentEnd);
                var selectedProse = firstViewer.Selection.Text;
                Check(selectedProse.Contains("方案总结 Summary") &&
                    selectedProse.Contains("InlineCode()") &&
                    selectedProse.Contains("引用内容") &&
                    selectedProse.Contains("子步骤 A") &&
                    selectedProse.Contains("<script>alert(1)</script>") &&
                    selectedProse.Contains("[禁图]"),
                    "WPF selection spans headings, paragraphs, quotes, nested lists and inert text");

                var firstDocBlocks = firstViewer.Document.Blocks.ToArray();
                Check(firstDocBlocks.OfType<Paragraph>().First().FontSize > pref.TextSize &&
                    firstDocBlocks.OfType<Section>().Any() &&
                    firstDocBlocks.OfType<List>().Any(l => l.ListItems.Any(li => li.Blocks.OfType<List>().Any())),
                    "WPF FlowDocument renders scaled headings, blockquotes and nested lists");

                // 3. Code blocks: monospace, language tag, local horizontal scroll, copy fidelity & feedback
                var codeCards = FindVisualChildren<Border>(answerContainers[0])
                    .Where(b => Equals(b.Tag, "MarkdownCodeBlock")).ToArray();
                Check(codeCards.Length == 2, "fenced and indented code blocks rendered as code cards");

                var firstLang = FindVisualChildren<TextBlock>(codeCards[0]).Single(t => Equals(t.Tag, "CodeLanguage"));
                var secondLang = FindVisualChildren<TextBlock>(codeCards[1]).Single(t => Equals(t.Tag, "CodeLanguage"));
                Check(firstLang.Text == "python" && secondLang.Text == (english ? "Plain text" : "纯文本"),
                    "code block language labels localized and accurate");

                var firstCodeBox = FindVisualChildren<TextBox>(codeCards[0]).Single(t => Equals(t.Tag, "CodeTextBox"));
                var firstCodeScroll = FindVisualChildren<ScrollViewer>(codeCards[0]).Single(s => Equals(s.Tag, "CodeScrollViewer"));
                firstCodeBox.SelectAll();
                Check(firstCodeBox.FontFamily.Equals(MarkdownView.MonospaceFont) &&
                    firstCodeBox.TextWrapping == TextWrapping.NoWrap &&
                    firstCodeBox.SelectedText == expectedCode,
                    "code block uses monospace font, nowrap and selectable exact text");
                Check(firstCodeScroll.ExtentWidth > firstCodeScroll.ViewportWidth &&
                    codeCards[0].ActualWidth <= body.ActualWidth + 1,
                    "long code line scrolls horizontally inside code card without widening page");

                var copyBtn = FindVisualChildren<Button>(codeCards[0]).Single(b => Equals(b.Tag, "CopyCodeButton"));
                Check(Equals(copyBtn.Content, english ? "Copy" : "复制"), "initial code copy button label");
                copyBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Flush();
                Check(copiedPayloads.Count == 1 && copiedPayloads[0] == expectedCode &&
                    Equals(copyBtn.Content, english ? "Copied" : "已复制"),
                    "code copy preserves exact indentation and blank lines with brief feedback");

                // 4. Wide table: independent horizontal scroll without stretching page
                var tableCard = FindVisualChildren<Border>(answerContainers[0])
                    .Single(b => Equals(b.Tag, "MarkdownTable"));
                var tableScroll = FindVisualChildren<ScrollViewer>(tableCard)
                    .Single(s => Equals(s.Tag, "TableScrollViewer"));
                var tableViewer = FindVisualChildren<FlowDocumentScrollViewer>(tableCard)
                    .Single(v => Equals(v.Tag, "MarkdownTableViewer"));
                tableViewer.Selection.Select(tableViewer.Document.ContentStart, tableViewer.Document.ContentEnd);
                Check(tableViewer.Selection.Text.Contains("Alpha值1") && tableViewer.Selection.Text.Contains("Kappa值10"),
                    "WPF table cells are selectable");
                Check(tableScroll.ExtentWidth > tableScroll.ViewportWidth &&
                    tableCard.ActualWidth <= body.ActualWidth + 1 &&
                    mainScroll.ExtentWidth <= mainScroll.ViewportWidth + 1,
                    "wide table scrolls independently without widening page");

                // 5. Safe links only, active click required (http/https + in-project file directory links)
                var allHyperlinks = FindVisualChildren<FlowDocumentScrollViewer>(answerContainers[0])
                    .SelectMany(v => CollectHyperlinks(v.Document)).ToArray();
                var externalHyperlinks = allHyperlinks.Where(h => !Equals(h.Tag, "LocalFileLink")).ToArray();
                var localFileHyperlinks = allHyperlinks.Where(h => Equals(h.Tag, "LocalFileLink")).ToArray();
                Check(externalHyperlinks.Length == 2 &&
                    externalHyperlinks.Select(h => h.NavigateUri.AbsoluteUri).OrderBy(x => x).SequenceEqual([
                        "http://example.org/table",
                        "https://example.com/docs?v=1"
                    ]) && openedLinks.Count == 0,
                    "only verified http/https hyperlinks created and none auto-opened");

                Check(localFileHyperlinks.Length == 1 &&
                    localFileHyperlinks[0].NavigateUri == null &&
                    openedDirs.Count == 0,
                    "only in-project file:/// link becomes clickable folder link without NavigateUri");

                externalHyperlinks.Single(h => h.NavigateUri.AbsoluteUri == "https://example.com/docs?v=1")
                    .RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                Check(openedLinks.Count == 1 && openedLinks[0].AbsoluteUri == "https://example.com/docs?v=1" && openedDirs.Count == 0,
                    "active hyperlink click opens verified external https URL");

                localFileHyperlinks[0].RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
                Check(openedDirs.Count == 1 &&
                    string.Equals(openedDirs[0], projectFile, StringComparison.OrdinalIgnoreCase) &&
                    openedLinks.Count == 1,
                    "active local file link click opens containing directory only");

                // 6. Theme and font size update rendered Markdown cleanly
                var initialCodeBg = FindVisualChildren<Border>(answerContainers[0])
                    .First(b => Equals(b.Tag, "MarkdownCodeBlock")).Background;
                var toggledTheme = pref.Theme == "dark" ? "light" : "dark";
                (pref with { Theme = toggledTheme, TextSize = 18 }).Save();
                ((Button)win.FindName("PreferencesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)win.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                // Force reload from saved preferences via workspace Load + Refresh
                vm.Load();
                ((Button)win.FindName("PreferencesButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ((Button)win.FindName("CancelButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Flush();
                var updatedContainer = body.Children.OfType<Border>().Where(b => Equals(b.Tag, "AnswerContent")).First();
                var updatedCodeBg = FindVisualChildren<Border>(updatedContainer)
                    .First(b => Equals(b.Tag, "MarkdownCodeBlock")).Background;
                var updatedProse = FindVisualChildren<FlowDocumentScrollViewer>(updatedContainer)
                    .First(v => Equals(v.Tag, "MarkdownProse"));
                Check(!Equals(initialCodeBg, updatedCodeBg) && updatedProse.Document.FontSize == 18,
                    "theme switch and font size change update rendered Markdown");

                // 8. Search still finds raw Markdown terms
                var search = (TextBox)win.FindName("Search");
                search.Text = "Kappa值10";
                Flush();
                Check(list.Items.OfType<LibraryRow>().Count(r => r.Item != null) == 1,
                    "search matches raw Markdown table content");
                search.Clear();
                Flush();

                // 8. Failure fallback to raw text in MainWindow
                win.MarkdownParser = _ => throw new InvalidOperationException("simulated render error");
                ((Button)win.FindName("RefreshButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Flush();
                var fallbackContainer = body.Children.OfType<Border>().Where(b => Equals(b.Tag, "AnswerContent")).First();
                var fallbackToggles = FindVisualChildren<Button>(body).Where(b => Equals(b.Tag, "RawToggle")).ToArray();
                Check(fallbackContainer.Child is TextBox { Tag: "PlainTextBody" } fbBox &&
                    fbBox.Text == answer1.TrimEnd('\r', '\n') &&
                    fallbackToggles.Length == 0,
                    "parser/render exception falls back safely to raw text");
                win.MarkdownParser = null;
            }
            finally
            {
                win.Close();
            }

            // 10. Direct WPF test of copy feedback timer auto-reset and direct fallback API
            var theme = new MarkdownTheme(
                Brushes.White, Brushes.Black, Brushes.Gray, Brushes.LightGray, Brushes.Blue, Brushes.Green,
                Brushes.WhiteSmoke, Brushes.Gainsboro, Brushes.WhiteSmoke, Brushes.WhiteSmoke, Brushes.Gray,
                Brushes.Gainsboro, Brushes.WhiteSmoke);
            string? copiedDirect = null;
            var directOpts = new MarkdownRenderOptions(
                Theme: theme,
                FontFamily: SystemFonts.MessageFontFamily,
                FontSize: 14,
                Chinese: !english,
                CopyText: s => { copiedDirect = s; return true; },
                OpenLink: _ => { },
                CopyFeedbackDuration: TimeSpan.FromMilliseconds(60));
            var directResult = MarkdownView.Render("```cs\n  int a = 1;\n\n  int b = 2;\n```", directOpts);
            Check(!directResult.UsedFallback, "direct MarkdownView.Render succeeds");
            var directBtn = FindVisualChildren<Button>(directResult.Element).Single(b => Equals(b.Tag, "CopyCodeButton"));
            directBtn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(copiedDirect == "  int a = 1;\n\n  int b = 2;" && Equals(directBtn.Content, english ? "Copied" : "已复制"),
                "direct code copy sets brief feedback");
            var deadline = DateTime.UtcNow.AddSeconds(2);
            while (Equals(directBtn.Content, english ? "Copied" : "已复制") && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(20);
                Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
            }
            Check(Equals(directBtn.Content, english ? "Copy" : "复制"),
                "code copy feedback reverts automatically after brief interval");

            var directFallback = MarkdownView.Render("# raw", directOpts with { Parse = _ => throw new Exception("boom") });
            Check(directFallback.UsedFallback && directFallback.Element is TextBox { Text: "# raw" },
                "direct MarkdownView.Render returns UsedFallback with raw text");
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENT_RALLY_HOME", originalHome);
            Environment.SetEnvironmentVariable("AGENT_RALLY_LANG", originalLang);
        }
    }

    static bool HasInline<T>(IReadOnlyList<MdInline> inlines, Func<T, bool> predicate) where T : MdInline
    {
        foreach (var inline in inlines)
        {
            if (inline is T match && predicate(match)) return true;
            if (inline is MdEmphasis em && HasInline(em.Inlines, predicate)) return true;
            if (inline is MdLink link && HasInline(link.Inlines, predicate)) return true;
        }
        return false;
    }

    static List<MdLink> CollectAllLinks(MdDocument doc)
    {
        var links = new List<MdLink>();
        void WalkBlocks(IReadOnlyList<MdBlock> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case MdHeading h: WalkInlines(h.Inlines); break;
                    case MdParagraph p: WalkInlines(p.Inlines); break;
                    case MdQuote q: WalkBlocks(q.Blocks); break;
                    case MdList l: foreach (var it in l.Items) WalkBlocks(it.Blocks); break;
                    case MdTable t: foreach (var r in t.Rows) foreach (var c in r.Cells) WalkInlines(c.Inlines); break;
                }
            }
        }
        void WalkInlines(IReadOnlyList<MdInline> inlines)
        {
            foreach (var i in inlines)
            {
                if (i is MdLink link) { links.Add(link); WalkInlines(link.Inlines); }
                else if (i is MdEmphasis em) WalkInlines(em.Inlines);
            }
        }
        WalkBlocks(doc.Blocks);
        return links;
    }

    static List<MdFileLink> CollectAllFileLinks(MdDocument doc)
    {
        var links = new List<MdFileLink>();
        void WalkBlocks(IReadOnlyList<MdBlock> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case MdHeading h: WalkInlines(h.Inlines); break;
                    case MdParagraph p: WalkInlines(p.Inlines); break;
                    case MdQuote q: WalkBlocks(q.Blocks); break;
                    case MdList l: foreach (var it in l.Items) WalkBlocks(it.Blocks); break;
                    case MdTable t: foreach (var r in t.Rows) foreach (var c in r.Cells) WalkInlines(c.Inlines); break;
                }
            }
        }
        void WalkInlines(IReadOnlyList<MdInline> inlines)
        {
            foreach (var i in inlines)
            {
                if (i is MdFileLink link) { links.Add(link); WalkInlines(link.Inlines); }
                else if (i is MdEmphasis em) WalkInlines(em.Inlines);
            }
        }
        WalkBlocks(doc.Blocks);
        return links;
    }

    static string CollectAllText(MdDocument doc)
    {
        var parts = new List<string>();
        void WalkBlocks(IReadOnlyList<MdBlock> blocks)
        {
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case MdHeading h: parts.Add(MarkdownReader.PlainText(h.Inlines)); break;
                    case MdParagraph p: parts.Add(MarkdownReader.PlainText(p.Inlines)); break;
                    case MdQuote q: WalkBlocks(q.Blocks); break;
                    case MdList l: foreach (var it in l.Items) WalkBlocks(it.Blocks); break;
                    case MdCodeBlock c: parts.Add(c.Code); break;
                    case MdTable t: foreach (var r in t.Rows) foreach (var c in r.Cells) parts.Add(MarkdownReader.PlainText(c.Inlines)); break;
                }
            }
        }
        WalkBlocks(doc.Blocks);
        return string.Join("\n", parts);
    }

    static IEnumerable<T> FindVisualChildren<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T self) yield return self;
        var count = VisualTreeHelper.GetChildrenCount(root);
        if (count > 0)
        {
            for (int i = 0; i < count; i++)
            {
                foreach (var child in FindVisualChildren<T>(VisualTreeHelper.GetChild(root, i)))
                    yield return child;
            }
            yield break;
        }
        foreach (var logical in LogicalTreeHelper.GetChildren(root))
        {
            if (logical is DependencyObject dep)
            {
                foreach (var child in FindVisualChildren<T>(dep))
                    yield return child;
            }
        }
    }

    static IEnumerable<Hyperlink> CollectHyperlinks(FlowDocument doc)
    {
        IEnumerable<Hyperlink> WalkInlines(InlineCollection inlines)
        {
            foreach (var inline in inlines)
            {
                if (inline is Hyperlink h) yield return h;
                if (inline is Span s)
                {
                    foreach (var nested in WalkInlines(s.Inlines)) yield return nested;
                }
            }
        }
        IEnumerable<Hyperlink> WalkBlocks(BlockCollection blocks)
        {
            foreach (var block in blocks)
            {
                switch (block)
                {
                    case Paragraph p:
                        foreach (var h in WalkInlines(p.Inlines)) yield return h;
                        break;
                    case Section sec:
                        foreach (var h in WalkBlocks(sec.Blocks)) yield return h;
                        break;
                    case List list:
                        foreach (var item in list.ListItems)
                            foreach (var h in WalkBlocks(item.Blocks)) yield return h;
                        break;
                    case Table table:
                        foreach (var group in table.RowGroups)
                            foreach (var row in group.Rows)
                                foreach (var cell in row.Cells)
                                    foreach (var h in WalkBlocks(cell.Blocks)) yield return h;
                        break;
                }
            }
        }
        return WalkBlocks(doc.Blocks);
    }
}
