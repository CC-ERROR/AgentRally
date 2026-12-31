using AgentRally.Core;
using AgentRally.Markdown;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using System.Diagnostics;

namespace Desktop;

public sealed record MarkdownTheme(
    IBrush Page,
    IBrush Ink,
    IBrush Muted,
    IBrush Line,
    IBrush Link,
    IBrush Success,
    IBrush CodeBackground,
    IBrush CodeHeader,
    IBrush InlineCodeBackground,
    IBrush QuoteBackground,
    IBrush QuoteBar,
    IBrush TableHeader,
    IBrush TableStripe,
    IBrush SyntaxKeyword,
    IBrush SyntaxString,
    IBrush SyntaxComment,
    IBrush SyntaxNumber,
    IBrush SyntaxType);

public sealed record MarkdownRenderOptions(
    MarkdownTheme Theme,
    FontFamily FontFamily,
    double FontSize,
    bool Chinese,
    Func<string, bool> CopyText,
    Action<Uri> OpenLink,
    TimeSpan? CopyFeedbackDuration = null,
    Func<string, MdDocument>? Parse = null,
    string? ProjectRoot = null,
    Action<string>? OpenFileDirectory = null);

public sealed record MarkdownRenderResult(
    Control Element,
    bool UsedFallback,
    string? FallbackReason = null);

public static class MarkdownView
{
    public const int CodeFoldLineThreshold = 24;
    public const int CodeFoldPreviewLines = 14;
    const int MaxHighlightChars = 65536;

    public static readonly FontFamily MonospaceFont = new(
        "Cascadia Mono, JetBrains Mono, SF Mono, Menlo, Consolas, DejaVu Sans Mono, Courier New, monospace");

    public static bool OpenExternalLink(Uri? uri, Action<string>? onError = null)
    {
        if (!SafeExternalLink.TryCreate(uri?.AbsoluteUri, out var verified) || verified == null)
            return false;
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(verified.AbsoluteUri) { UseShellExecute = true });
            else if (OperatingSystem.IsMacOS())
                Process.Start(new ProcessStartInfo("open", verified.AbsoluteUri) { UseShellExecute = false });
            else
                Process.Start(new ProcessStartInfo("xdg-open", verified.AbsoluteUri) { UseShellExecute = false });
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex.Message);
            return false;
        }
    }

    public static bool OpenDirectory(string? directory, bool chinese, Action<string>? onError = null)
    {
        if (PlatformDirectoryOpener.Default.OpenDirectory(directory, chinese, out var error))
            return true;
        if (!string.IsNullOrEmpty(error)) onError?.Invoke(error);
        return false;
    }

    public static bool OpenContainingDirectory(string? fullPath, string? projectRoot, bool chinese, Action<string>? onError = null)
    {
        if (PlatformDirectoryOpener.Default.RevealInDirectory(fullPath, projectRoot, chinese, out var error))
            return true;
        if (!string.IsNullOrEmpty(error)) onError?.Invoke(error);
        return false;
    }

    public static SelectableTextBlock CreatePlainText(string text, MarkdownRenderOptions options) => new()
    {
        Tag = "PlainTextBody",
        Text = text.TrimEnd('\r', '\n'),
        TextWrapping = TextWrapping.Wrap,
        FontFamily = options.FontFamily,
        FontSize = options.FontSize,
        LineHeight = options.FontSize * 1.65,
        Foreground = options.Theme.Ink,
        Background = Brushes.Transparent
    };

    public static MarkdownRenderResult Render(string markdown, MarkdownRenderOptions options)
    {
        try
        {
            var document = options.Parse != null
                ? options.Parse(markdown)
                : MarkdownReader.Parse(markdown, options.ProjectRoot);
            if (document.Blocks.Count == 0)
                return new MarkdownRenderResult(CreatePlainText(markdown, options), UsedFallback: false);

            var root = new StackPanel
            {
                Tag = "MarkdownBody",
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            AddBlocks(root.Children, document.Blocks, options, listDepth: 0, isFirstInContainer: true);
            return new MarkdownRenderResult(root, UsedFallback: false);
        }
        catch (Exception ex)
        {
            return new MarkdownRenderResult(CreatePlainText(markdown, options), UsedFallback: true, FallbackReason: ex.Message);
        }
    }

    static void AddBlocks(Controls target, IReadOnlyList<MdBlock> blocks, MarkdownRenderOptions options,
        int listDepth, bool isFirstInContainer)
    {
        for (int i = 0; i < blocks.Count; i++)
        {
            bool first = isFirstInContainer && i == 0;
            bool last = i == blocks.Count - 1;
            switch (blocks[i])
            {
                case MdHeading heading:
                    target.Add(BuildHeading(heading, options, first));
                    break;
                case MdParagraph paragraph:
                    target.Add(BuildParagraph(paragraph, options, first, last));
                    break;
                case MdQuote quote:
                    target.Add(BuildQuote(quote, options, listDepth, first));
                    break;
                case MdRule:
                    target.Add(BuildRule(options, first));
                    break;
                case MdList list:
                    target.Add(BuildList(list, options, listDepth, first));
                    break;
                case MdCodeBlock code:
                    target.Add(BuildCodeBlock(code, options, first));
                    break;
                case MdTable table:
                    target.Add(BuildTable(table, options, first));
                    break;
            }
        }
    }

    static Control BuildHeading(MdHeading heading, MarkdownRenderOptions options, bool isFirst)
    {
        double scale = heading.Level switch
        {
            1 => 1.42,
            2 => 1.26,
            3 => 1.14,
            4 => 1.05,
            5 => 1.0,
            _ => 0.95
        };
        double size = Math.Round(options.FontSize * scale, 1);
        var tb = new SelectableTextBlock
        {
            FontFamily = options.FontFamily,
            FontSize = size,
            FontWeight = heading.Level <= 2 ? FontWeight.Bold : FontWeight.SemiBold,
            Foreground = heading.Level == 6 ? options.Theme.Muted : options.Theme.Ink,
            LineSpacing = size * 0.1,
            TextWrapping = TextWrapping.Wrap
        };
        AddInlines(tb.Inlines!, heading.Inlines, options, size, bold: heading.Level <= 2, italic: false, strike: false);

        if (heading.Level <= 2)
        {
            return new Border
            {
                BorderBrush = options.Theme.Line,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 5),
                Margin = new Thickness(0, isFirst ? 0 : 14, 0, 8),
                Child = tb
            };
        }

        tb.Margin = new Thickness(0, isFirst ? 0 : 10, 0, 5);
        return tb;
    }

    static Control BuildParagraph(MdParagraph paragraph, MarkdownRenderOptions options, bool isFirst, bool isLast)
    {
        var tb = new SelectableTextBlock
        {
            FontFamily = options.FontFamily,
            FontSize = options.FontSize,
            Foreground = options.Theme.Ink,
            LineSpacing = options.FontSize * 0.3,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, isFirst ? 0 : 2, 0, isLast ? 2 : 9)
        };
        AddInlines(tb.Inlines!, paragraph.Inlines, options, options.FontSize, bold: false, italic: false, strike: false);
        return tb;
    }

    static Control BuildQuote(MdQuote quote, MarkdownRenderOptions options, int listDepth, bool isFirst)
    {
        var inner = new StackPanel { Orientation = Orientation.Vertical };
        AddBlocks(inner.Children, quote.Blocks, options, listDepth, isFirstInContainer: true);
        return new Border
        {
            Tag = "MarkdownQuote",
            Background = options.Theme.QuoteBackground,
            BorderBrush = options.Theme.QuoteBar,
            BorderThickness = new Thickness(3, 0, 0, 0),
            CornerRadius = new CornerRadius(0, 6, 6, 0),
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, isFirst ? 2 : 6, 0, 10),
            Child = inner
        };
    }

    static Control BuildRule(MarkdownRenderOptions options, bool isFirst) => new Border
    {
        Height = 1,
        Background = options.Theme.Line,
        Margin = new Thickness(0, isFirst ? 4 : 12, 0, 12),
        HorizontalAlignment = HorizontalAlignment.Stretch
    };

    static Control BuildList(MdList list, MarkdownRenderOptions options, int listDepth, bool isFirst)
    {
        var stack = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(listDepth == 0 ? 4 : 16, isFirst ? 0 : 4, 0, 8),
            Spacing = 4
        };

        int index = list.Start;
        foreach (var item in list.Items)
        {
            var markerText = list.Ordered
                ? $"{index++}."
                : (listDepth % 3) switch { 0 => "•", 1 => "◦", _ => "▪" };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*")
            };
            var marker = new TextBlock
            {
                Text = markerText,
                FontFamily = options.FontFamily,
                FontSize = options.FontSize,
                Foreground = options.Theme.Muted,
                LineSpacing = options.FontSize * 0.3,
                MinWidth = list.Ordered ? 24 : 16,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Top
            };
            Grid.SetColumn(marker, 0);
            grid.Children.Add(marker);

            var content = new StackPanel { Orientation = Orientation.Vertical };
            AddBlocks(content.Children, item.Blocks, options, listDepth + 1, isFirstInContainer: true);
            Grid.SetColumn(content, 1);
            grid.Children.Add(content);
            stack.Children.Add(grid);
        }
        return stack;
    }

    static Control BuildCodeBlock(MdCodeBlock code, MarkdownRenderOptions options, bool isFirst)
    {
        var rawCode = code.Code;
        var displayCode = rawCode.TrimEnd('\r', '\n');
        var lines = displayCode.Split('\n');
        bool foldable = lines.Length > CodeFoldLineThreshold;
        bool folded = foldable;

        var codeSize = Math.Max(11.5, options.FontSize - 1);
        var codeBlock = new SelectableTextBlock
        {
            Tag = "CodeBlockText",
            FontFamily = MonospaceFont,
            FontSize = codeSize,
            LineHeight = codeSize * 1.5,
            Foreground = options.Theme.Ink,
            TextWrapping = TextWrapping.NoWrap,
            Padding = new Thickness(12, 10, 12, 10)
        };

        void PopulateCode(bool collapsed)
        {
            var visible = collapsed
                ? string.Join('\n', lines.Take(CodeFoldPreviewLines))
                : displayCode;
            codeBlock.Inlines!.Clear();
            if (visible.Length <= MaxHighlightChars && SyntaxHighlighter.IsSupported(code.Language))
            {
                foreach (var token in SyntaxHighlighter.Tokenize(visible, code.Language))
                {
                    var brush = token.Kind switch
                    {
                        SyntaxTokenKind.Keyword => options.Theme.SyntaxKeyword,
                        SyntaxTokenKind.String => options.Theme.SyntaxString,
                        SyntaxTokenKind.Comment => options.Theme.SyntaxComment,
                        SyntaxTokenKind.Number => options.Theme.SyntaxNumber,
                        SyntaxTokenKind.Type => options.Theme.SyntaxType,
                        _ => options.Theme.Ink
                    };
                    codeBlock.Inlines.Add(new Run(token.Text) { Foreground = brush });
                }
            }
            else
            {
                codeBlock.Inlines.Add(new Run(visible) { Foreground = options.Theme.Ink });
            }
        }
        PopulateCode(folded);

        var headerDock = new DockPanel();
        var rightButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };

        Button? foldButton = null;
        Button? bottomFoldButton = null;

        void UpdateFoldButtons()
        {
            var text = folded
                ? (options.Chinese ? $"展开 ({lines.Length} 行)" : $"Expand ({lines.Length} lines)")
                : (options.Chinese ? "收起" : "Collapse");
            if (foldButton != null) foldButton.Content = text;
            if (bottomFoldButton != null)
            {
                bottomFoldButton.Content = folded
                    ? (options.Chinese ? $"展开剩余 {lines.Length - CodeFoldPreviewLines} 行…" : $"Show {lines.Length - CodeFoldPreviewLines} more lines…")
                    : (options.Chinese ? "收起长代码" : "Collapse code");
                bottomFoldButton.IsVisible = folded;
            }
        }

        void ToggleFold()
        {
            folded = !folded;
            PopulateCode(folded);
            UpdateFoldButtons();
        }

        if (foldable)
        {
            foldButton = new Button
            {
                Tag = "ToggleCodeFoldButton",
                FontFamily = options.FontFamily,
                FontSize = 11.5,
                Foreground = options.Theme.Muted,
                Padding = new Thickness(8, 2)
            };
            foldButton.Classes.Add("subtle");
            foldButton.Click += (_, _) => ToggleFold();
            rightButtons.Children.Add(foldButton);
        }

        var copyLabel = options.Chinese ? "复制" : "Copy";
        var copiedLabel = options.Chinese ? "已复制" : "Copied";
        var copyButton = new Button
        {
            Tag = "CopyCodeButton",
            Content = copyLabel,
            FontFamily = options.FontFamily,
            FontSize = 11.5,
            Foreground = options.Theme.Muted,
            Padding = new Thickness(8, 2)
        };
        copyButton.Classes.Add("subtle");
        AutomationProperties.SetName(copyButton, copyLabel);

        var feedbackTimer = new DispatcherTimer
        {
            Interval = options.CopyFeedbackDuration ?? TimeSpan.FromMilliseconds(1600)
        };
        feedbackTimer.Tick += (_, _) =>
        {
            feedbackTimer.Stop();
            copyButton.Content = copyLabel;
            copyButton.Foreground = options.Theme.Muted;
        };
        copyButton.DetachedFromVisualTree += (_, _) => feedbackTimer.Stop();
        copyButton.Click += (_, _) =>
        {
            // Always copy the full raw source regardless of fold state.
            if (options.CopyText(rawCode))
            {
                copyButton.Content = copiedLabel;
                copyButton.Foreground = options.Theme.Success;
                feedbackTimer.Stop();
                feedbackTimer.Start();
            }
        };
        rightButtons.Children.Add(copyButton);

        DockPanel.SetDock(rightButtons, Dock.Right);
        headerDock.Children.Add(rightButtons);

        var langLabel = string.IsNullOrWhiteSpace(code.Language)
            ? (options.Chinese ? "纯文本" : "Plain text")
            : code.Language.Trim();
        headerDock.Children.Add(new TextBlock
        {
            Tag = "CodeBlockLanguage",
            Text = langLabel,
            FontFamily = MonospaceFont,
            FontSize = 11.5,
            Foreground = options.Theme.Muted,
            VerticalAlignment = VerticalAlignment.Center
        });

        var header = new Border
        {
            Background = options.Theme.CodeHeader,
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 5, 8, 5),
            Child = headerDock
        };

        var scroller = new ScrollViewer
        {
            Tag = "CodeBlockScroll",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = codeBlock
        };

        var outerStack = new StackPanel { Orientation = Orientation.Vertical };
        outerStack.Children.Add(header);
        outerStack.Children.Add(scroller);

        if (foldable)
        {
            bottomFoldButton = new Button
            {
                Tag = "ExpandCodeFooterButton",
                FontFamily = options.FontFamily,
                FontSize = 12,
                Foreground = options.Theme.Link,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(0, 5),
                Background = options.Theme.CodeHeader,
                BorderBrush = options.Theme.Line,
                BorderThickness = new Thickness(0, 1, 0, 0),
                CornerRadius = new CornerRadius(0),
                Cursor = new Cursor(StandardCursorType.Hand)
            };
            bottomFoldButton.Click += (_, _) => ToggleFold();
            outerStack.Children.Add(bottomFoldButton);
            UpdateFoldButtons();
        }

        return new Border
        {
            Tag = "MarkdownCodeBlock",
            Background = options.Theme.CodeBackground,
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            ClipToBounds = true,
            Margin = new Thickness(0, isFirst ? 2 : 6, 0, 10),
            Child = outerStack
        };
    }

    static Control BuildTable(MdTable table, MarkdownRenderOptions options, bool isFirst)
    {
        int colCount = Math.Max(table.Columns.Count, table.Rows.Count > 0 ? table.Rows.Max(r => r.Cells.Count) : 0);
        if (colCount == 0) return new Border();

        var grid = new Grid { Tag = "MarkdownTableGrid" };
        for (int c = 0; c < colCount; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        for (int r = 0; r < table.Rows.Count; r++)
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));

        for (int r = 0; r < table.Rows.Count; r++)
        {
            var row = table.Rows[r];
            IBrush rowBg = row.IsHeader
                ? options.Theme.TableHeader
                : (r % 2 == 0 ? options.Theme.TableStripe : Brushes.Transparent);

            for (int c = 0; c < colCount; c++)
            {
                var alignment = c < table.Columns.Count ? table.Columns[c].Alignment : MdAlignment.None;
                var textAlign = alignment switch
                {
                    MdAlignment.Center => TextAlignment.Center,
                    MdAlignment.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };

                var tb = new SelectableTextBlock
                {
                    FontFamily = options.FontFamily,
                    FontSize = Math.Max(12, options.FontSize - 0.5),
                    FontWeight = row.IsHeader ? FontWeight.SemiBold : FontWeight.Normal,
                    Foreground = options.Theme.Ink,
                    TextAlignment = textAlign,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 360
                };
                if (c < row.Cells.Count)
                    AddInlines(tb.Inlines!, row.Cells[c].Inlines, options, tb.FontSize, bold: row.IsHeader, italic: false, strike: false);

                var cell = new Border
                {
                    Background = rowBg,
                    BorderBrush = options.Theme.Line,
                    BorderThickness = new Thickness(c == 0 ? 0 : 1, r == 0 ? 0 : 1, 0, 0),
                    Padding = new Thickness(10, 6),
                    Child = tb
                };
                Grid.SetRow(cell, r);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        var scroller = new ScrollViewer
        {
            Tag = "MarkdownTableScroll",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = grid
        };

        return new Border
        {
            Tag = "MarkdownTable",
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(7),
            ClipToBounds = true,
            Margin = new Thickness(0, isFirst ? 2 : 6, 0, 10),
            Child = scroller
        };
    }

    static void AddInlines(InlineCollection target, IReadOnlyList<MdInline> inlines, MarkdownRenderOptions options,
        double fontSize, bool bold, bool italic, bool strike)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText text:
                    target.Add(CreateRun(text.Text, fontSize, options.Theme.Ink, bold, italic, strike));
                    break;
                case MdLineBreak br:
                    if (br.Hard) target.Add(new LineBreak());
                    else target.Add(CreateRun(" ", fontSize, options.Theme.Ink, bold, italic, strike));
                    break;
                case MdCodeSpan code:
                    // A text run shares the surrounding baseline and can wrap across lines.
                    target.Add(new Run(code.Code)
                    {
                        Background = options.Theme.InlineCodeBackground,
                        FontFamily = MonospaceFont,
                        FontSize = Math.Max(11, fontSize - 1),
                        Foreground = options.Theme.Ink,
                        TextDecorations = strike ? TextDecorations.Strikethrough : null
                    });
                    break;
                case MdEmphasis em:
                    AddInlines(target, em.Inlines, options, fontSize,
                        bold || em.Style == MdEmphasisStyle.Bold,
                        italic || em.Style == MdEmphasisStyle.Italic,
                        strike || em.Style == MdEmphasisStyle.Strikethrough);
                    break;
                case MdLink link:
                    AddInteractiveLink(target, FlattenInlineText(link.Inlines, link.RawUrl), link.RawUrl, options, fontSize,
                        () => options.OpenLink(link.Uri), isFileLink: false);
                    break;
                case MdFileLink fileLink:
                    AddInteractiveLink(target, FlattenInlineText(fileLink.Inlines, fileLink.RawUrl),
                        (options.Chinese ? "打开所在目录：" : "Reveal folder: ") + fileLink.FullPath,
                        options, fontSize,
                        () =>
                        {
                            if (options.OpenFileDirectory != null) options.OpenFileDirectory(fileLink.FullPath);
                            else OpenContainingDirectory(fileLink.FullPath, options.ProjectRoot, options.Chinese);
                        }, isFileLink: true);
                    break;
            }
        }
    }

    static Run CreateRun(string text, double fontSize, IBrush foreground, bool bold, bool italic, bool strike)
    {
        var run = new Run(text)
        {
            FontSize = fontSize,
            Foreground = foreground,
            FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal,
            FontStyle = italic ? FontStyle.Italic : FontStyle.Normal
        };
        if (strike) run.TextDecorations = TextDecorations.Strikethrough;
        return run;
    }

    static void AddInteractiveLink(InlineCollection target, string label, string tooltip,
        MarkdownRenderOptions options, double fontSize, Action onClick, bool isFileLink)
    {
        var text = new TextBlock
        {
            Text = label,
            FontFamily = options.FontFamily,
            FontSize = fontSize,
            Foreground = options.Theme.Link,
            TextDecorations = TextDecorations.Underline
        };
        var button = new Button
        {
            Tag = isFileLink ? "MarkdownFileLink" : "MarkdownExternalLink",
            Content = text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(1, 0),
            Margin = new Thickness(0),
            Cursor = new Cursor(StandardCursorType.Hand),
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(button, tooltip);
        button.Click += (_, _) => onClick();
        TextBlock.SetBaselineOffset(button, text.TextLayout.TextLines[0].Baseline);
        target.Add(new InlineUIContainer(button));
    }

    static string FlattenInlineText(IReadOnlyList<MdInline> inlines, string fallback)
    {
        var parts = new List<string>(inlines.Count);
        void Collect(IReadOnlyList<MdInline> items)
        {
            foreach (var item in items)
            {
                switch (item)
                {
                    case MdText t: parts.Add(t.Text); break;
                    case MdCodeSpan c: parts.Add(c.Code); break;
                    case MdLineBreak: parts.Add(" "); break;
                    case MdEmphasis e: Collect(e.Inlines); break;
                    case MdLink l: Collect(l.Inlines); break;
                    case MdFileLink f: Collect(f.Inlines); break;
                }
            }
        }
        Collect(inlines);
        var joined = string.Concat(parts).Trim();
        return joined.Length > 0 ? joined : fallback;
    }
}
