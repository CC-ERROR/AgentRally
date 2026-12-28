using AgentRally.Markdown;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ui = Wpf.Ui.Controls;

namespace Desktop;

public sealed record MarkdownTheme(
    Brush Page,
    Brush Ink,
    Brush Muted,
    Brush Line,
    Brush Link,
    Brush Success,
    Brush CodeBackground,
    Brush CodeHeader,
    Brush InlineCodeBackground,
    Brush QuoteBackground,
    Brush QuoteBar,
    Brush TableHeader,
    Brush TableStripe);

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
    FrameworkElement Element,
    bool UsedFallback,
    string? FallbackReason = null);

public static class MarkdownView
{
    public static readonly FontFamily MonospaceFont = new("Cascadia Mono, Consolas, Courier New");

    public static bool OpenExternalLink(Uri? uri, Action<string>? onError = null)
    {
        if (!SafeExternalLink.TryCreate(uri?.AbsoluteUri, out var verified) || verified == null)
            return false;
        try
        {
            Process.Start(new ProcessStartInfo(verified.AbsoluteUri) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex.Message);
            return false;
        }
    }

    public static bool OpenContainingDirectory(string? fullPath, string? projectRoot, bool chinese, Action<string>? onError = null)
    {
        if (string.IsNullOrWhiteSpace(fullPath) ||
            fullPath.Any(ch => char.IsControl(ch) || ch == '"') ||
            !SafeLocalFileLink.IsWithinRoot(fullPath, projectRoot))
            return false;

        static bool OpenFolder(string dir)
        {
            var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            info.ArgumentList.Add(dir);
            Process.Start(info);
            return true;
        }

        try
        {
            var normalized = Path.GetFullPath(fullPath);
            if (Directory.Exists(normalized))
                return OpenFolder(normalized);

            if (File.Exists(normalized))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{normalized}\"") { UseShellExecute = false });
                return true;
            }

            var parent = Path.GetDirectoryName(normalized);
            if (SafeLocalFileLink.IsWithinRoot(parent, projectRoot) && Directory.Exists(parent))
                return OpenFolder(parent!);

            onError?.Invoke(chinese ? "找不到该文件或目录" : "File or folder not found");
            return false;
        }
        catch (Exception ex)
        {
            onError?.Invoke(ex.Message);
            return false;
        }
    }

    public static TextBox CreatePlainText(string text, MarkdownRenderOptions options)
    {
        var box = new TextBox
        {
            Tag = "PlainTextBody",
            Text = text.TrimEnd('\r', '\n'),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = options.FontFamily,
            FontSize = options.FontSize,
            IsReadOnlyCaretVisible = false,
            Foreground = options.Theme.Ink,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            ContextMenu = BuildSelectionContextMenu(options.Chinese, options.FontFamily)
        };
        TextBlock.SetLineHeight(box, options.FontSize * 1.65);
        return box;
    }

    public static MarkdownRenderResult Render(string markdown, MarkdownRenderOptions options)
    {
        try
        {
            var document = options.Parse != null
                ? options.Parse(markdown)
                : MarkdownReader.Parse(markdown, options.ProjectRoot);
            if (document.Blocks.Count == 0)
            {
                return new MarkdownRenderResult(CreatePlainText(markdown, options), UsedFallback: false);
            }

            var root = new StackPanel
            {
                Tag = "MarkdownBody",
                Orientation = Orientation.Vertical,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var prose = new List<MdBlock>();
            bool isFirstBlock = true;

            void FlushProse()
            {
                if (prose.Count == 0) return;
                root.Children.Add(BuildProseViewer(prose, options, isFirstBlock));
                prose.Clear();
                isFirstBlock = false;
            }

            foreach (var block in document.Blocks)
            {
                switch (block)
                {
                    case MdCodeBlock code:
                        FlushProse();
                        root.Children.Add(BuildCodeBlock(code, options, isFirstBlock));
                        isFirstBlock = false;
                        break;
                    case MdTable table:
                        FlushProse();
                        root.Children.Add(BuildTable(table, options, isFirstBlock));
                        isFirstBlock = false;
                        break;
                    default:
                        prose.Add(block);
                        break;
                }
            }

            FlushProse();
            return new MarkdownRenderResult(root, UsedFallback: false);
        }
        catch (Exception ex)
        {
            return new MarkdownRenderResult(CreatePlainText(markdown, options), UsedFallback: true, FallbackReason: ex.Message);
        }
    }

    static FlowDocumentScrollViewer BuildProseViewer(IReadOnlyList<MdBlock> blocks, MarkdownRenderOptions options, bool isFirstSegment)
    {
        var doc = CreateFlowDocument(options);
        AddFlowBlocks(doc.Blocks, blocks, options, listDepth: 0, isFirstInContainer: isFirstSegment, compactParagraph: false);
        var viewer = new FlowDocumentScrollViewer
        {
            Tag = "MarkdownProse",
            Document = doc,
            IsToolBarVisible = false,
            IsSelectionEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            ContextMenu = BuildSelectionContextMenu(options.Chinese, options.FontFamily)
        };
        ForwardVerticalWheel(viewer, allowShiftHorizontal: false);
        return viewer;
    }

    static FlowDocument CreateFlowDocument(MarkdownRenderOptions options) => new()
    {
        PagePadding = new Thickness(0),
        ColumnWidth = double.PositiveInfinity,
        FontFamily = options.FontFamily,
        FontSize = options.FontSize,
        Foreground = options.Theme.Ink,
        Background = Brushes.Transparent,
        TextAlignment = TextAlignment.Left,
        IsOptimalParagraphEnabled = false,
        IsHyphenationEnabled = false
    };

    static void AddFlowBlocks(BlockCollection target, IReadOnlyList<MdBlock> blocks, MarkdownRenderOptions options,
        int listDepth, bool isFirstInContainer, bool compactParagraph)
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
                    target.Add(BuildParagraph(paragraph, options, first, last, compactParagraph));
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
                    target.Add(new BlockUIContainer(BuildCodeBlock(code, options, isFirst: true))
                    {
                        Margin = new Thickness(0, first ? 0 : 4, 0, last ? 2 : 8)
                    });
                    break;
                case MdTable table:
                    target.Add(new BlockUIContainer(BuildTable(table, options, isFirst: true))
                    {
                        Margin = new Thickness(0, first ? 0 : 4, 0, last ? 2 : 8)
                    });
                    break;
            }
        }
    }

    static Paragraph BuildHeading(MdHeading heading, MarkdownRenderOptions options, bool isFirst)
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
        var p = new Paragraph
        {
            FontSize = size,
            FontWeight = heading.Level <= 2 ? FontWeights.Bold : FontWeights.SemiBold,
            Foreground = heading.Level == 6 ? options.Theme.Muted : options.Theme.Ink,
            LineHeight = size * 1.35,
            Margin = new Thickness(0, isFirst ? 0 : (heading.Level <= 2 ? 14 : 10), 0, heading.Level <= 2 ? 6 : 4)
        };
        if (heading.Level == 1)
        {
            p.BorderBrush = options.Theme.Line;
            p.BorderThickness = new Thickness(0, 0, 0, 1);
            p.Padding = new Thickness(0, 0, 0, 4);
        }
        AddInlines(p.Inlines, heading.Inlines, options);
        return p;
    }

    static Paragraph BuildParagraph(MdParagraph paragraph, MarkdownRenderOptions options, bool isFirst, bool isLast, bool compact)
    {
        var p = new Paragraph
        {
            FontSize = options.FontSize,
            Foreground = options.Theme.Ink,
            LineHeight = options.FontSize * 1.65,
            Margin = new Thickness(0, isFirst ? 0 : (compact ? 2 : 4), 0, isLast && compact ? 0 : (compact ? 3 : 8))
        };
        AddInlines(p.Inlines, paragraph.Inlines, options);
        return p;
    }

    static Section BuildQuote(MdQuote quote, MarkdownRenderOptions options, int listDepth, bool isFirst)
    {
        var section = new Section
        {
            BorderBrush = options.Theme.QuoteBar,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Background = options.Theme.QuoteBackground,
            Padding = new Thickness(12, 6, 10, 6),
            Margin = new Thickness(0, isFirst ? 0 : 4, 0, 8),
            Foreground = options.Theme.Ink
        };
        AddFlowBlocks(section.Blocks, quote.Blocks, options, listDepth, isFirstInContainer: true, compactParagraph: true);
        return section;
    }

    static BlockUIContainer BuildRule(MarkdownRenderOptions options, bool isFirst) => new(
        new Border
        {
            Height = 1,
            Background = options.Theme.Line,
            SnapsToDevicePixels = true
        })
    {
        Margin = new Thickness(0, isFirst ? 4 : 8, 0, 8)
    };

    static List BuildList(MdList list, MarkdownRenderOptions options, int listDepth, bool isFirst)
    {
        var wpfList = new List
        {
            MarkerStyle = list.Ordered
                ? TextMarkerStyle.Decimal
                : (listDepth % 3) switch
                {
                    0 => TextMarkerStyle.Disc,
                    1 => TextMarkerStyle.Circle,
                    _ => TextMarkerStyle.Square
                },
            StartIndex = list.Ordered ? Math.Max(1, list.Start) : 1,
            MarkerOffset = 10,
            Padding = new Thickness(24, 0, 0, 0),
            Margin = new Thickness(0, isFirst && listDepth == 0 ? 0 : 3, 0, listDepth == 0 ? 8 : 2)
        };

        foreach (var item in list.Items)
        {
            var listItem = new ListItem
            {
                Margin = new Thickness(0, 1, 0, 2)
            };
            AddFlowBlocks(listItem.Blocks, item.Blocks, options, listDepth + 1, isFirstInContainer: true, compactParagraph: true);
            wpfList.ListItems.Add(listItem);
        }
        return wpfList;
    }

    static Border BuildCodeBlock(MdCodeBlock code, MarkdownRenderOptions options, bool isFirst)
    {
        var copyLabel = options.Chinese ? "复制" : "Copy";
        var copiedLabel = options.Chinese ? "已复制" : "Copied";

        var copyButton = new Ui.Button
        {
            Tag = "CopyCodeButton",
            Content = copyLabel,
            Appearance = Ui.ControlAppearance.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(8, 2, 8, 2),
            FontFamily = options.FontFamily,
            FontSize = 12,
            Foreground = options.Theme.Muted,
            VerticalAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(copyButton, options.Chinese ? "复制代码" : "Copy code");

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
        copyButton.Unloaded += (_, _) => feedbackTimer.Stop();
        copyButton.Click += (_, _) =>
        {
            if (options.CopyText(code.Code))
            {
                copyButton.Content = copiedLabel;
                copyButton.Foreground = options.Theme.Success;
                feedbackTimer.Stop();
                feedbackTimer.Start();
            }
        };

        var languageLabel = new TextBlock
        {
            Tag = "CodeLanguage",
            Text = code.Language.Length > 0 ? code.Language : (options.Chinese ? "纯文本" : "Plain text"),
            FontFamily = options.FontFamily,
            FontSize = 12,
            Foreground = options.Theme.Muted,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis
        };

        var headerDock = new DockPanel();
        DockPanel.SetDock(copyButton, Dock.Right);
        headerDock.Children.Add(copyButton);
        headerDock.Children.Add(languageLabel);

        var header = new Border
        {
            Background = options.Theme.CodeHeader,
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(12, 5, 8, 5),
            Child = headerDock
        };
        DockPanel.SetDock(header, Dock.Top);

        var codeSize = Math.Max(11, options.FontSize - 1);
        var codeBox = new TextBox
        {
            Tag = "CodeTextBox",
            Text = code.Code,
            IsReadOnly = true,
            IsReadOnlyCaretVisible = false,
            TextWrapping = TextWrapping.NoWrap,
            AcceptsReturn = true,
            FontFamily = MonospaceFont,
            FontSize = codeSize,
            Foreground = options.Theme.Ink,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(12, 10, 12, 10),
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            ContextMenu = BuildSelectionContextMenu(options.Chinese, options.FontFamily)
        };
        TextBlock.SetLineHeight(codeBox, codeSize * 1.5);

        var scroller = new ScrollViewer
        {
            Tag = "CodeScrollViewer",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = codeBox
        };
        ForwardVerticalWheel(scroller, allowShiftHorizontal: true);

        var container = new DockPanel();
        container.Children.Add(header);
        container.Children.Add(scroller);

        return new Border
        {
            Tag = "MarkdownCodeBlock",
            Background = options.Theme.CodeBackground,
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, isFirst ? 0 : 6, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            ClipToBounds = true,
            Child = container
        };
    }

    static Border BuildTable(MdTable table, MarkdownRenderOptions options, bool isFirst)
    {
        var columnWidths = MeasureTableColumns(table, options);
        double totalWidth = Math.Ceiling(columnWidths.Sum()) + 2;

        var wpfTable = new Table
        {
            CellSpacing = 0,
            Margin = new Thickness(0),
            FontFamily = options.FontFamily,
            FontSize = options.FontSize,
            Foreground = options.Theme.Ink
        };

        foreach (var width in columnWidths)
        {
            wpfTable.Columns.Add(new TableColumn { Width = new GridLength(width) });
        }

        var rowGroup = new TableRowGroup();
        int colCount = table.Columns.Count;

        for (int r = 0; r < table.Rows.Count; r++)
        {
            var mdRow = table.Rows[r];
            var wpfRow = new TableRow
            {
                Background = mdRow.IsHeader
                    ? options.Theme.TableHeader
                    : (r % 2 == 0 ? options.Theme.TableStripe : options.Theme.Page)
            };
            if (mdRow.IsHeader) wpfRow.FontWeight = FontWeights.SemiBold;

            for (int c = 0; c < colCount; c++)
            {
                var mdCell = c < mdRow.Cells.Count ? mdRow.Cells[c] : new MdTableCell([]);
                var alignment = table.Columns[c].Alignment switch
                {
                    MdAlignment.Center => TextAlignment.Center,
                    MdAlignment.Right => TextAlignment.Right,
                    _ => TextAlignment.Left
                };

                var cellParagraph = new Paragraph
                {
                    Margin = new Thickness(0),
                    LineHeight = options.FontSize * 1.5,
                    TextAlignment = alignment
                };
                AddInlines(cellParagraph.Inlines, mdCell.Inlines, options);

                var wpfCell = new TableCell(cellParagraph)
                {
                    Padding = new Thickness(10, 6, 10, 6),
                    BorderBrush = options.Theme.Line,
                    BorderThickness = new Thickness(0, r == 0 ? 0 : 1, c == colCount - 1 ? 0 : 1, 0),
                    TextAlignment = alignment
                };
                wpfRow.Cells.Add(wpfCell);
            }
            rowGroup.Rows.Add(wpfRow);
        }

        wpfTable.RowGroups.Add(rowGroup);

        var tableDoc = CreateFlowDocument(options);
        tableDoc.PageWidth = totalWidth;
        tableDoc.Blocks.Add(wpfTable);

        var tableViewer = new FlowDocumentScrollViewer
        {
            Tag = "MarkdownTableViewer",
            Document = tableDoc,
            Width = totalWidth,
            HorizontalAlignment = HorizontalAlignment.Left,
            IsToolBarVisible = false,
            IsSelectionEnabled = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(0),
            Margin = new Thickness(0),
            ContextMenu = BuildSelectionContextMenu(options.Chinese, options.FontFamily)
        };

        var scroller = new ScrollViewer
        {
            Tag = "TableScrollViewer",
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = tableViewer
        };
        ForwardVerticalWheel(scroller, allowShiftHorizontal: true);

        return new Border
        {
            Tag = "MarkdownTable",
            Background = options.Theme.Page,
            BorderBrush = options.Theme.Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, isFirst ? 0 : 6, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
            ClipToBounds = true,
            Child = scroller
        };
    }

    static double[] MeasureTableColumns(MdTable table, MarkdownRenderOptions options)
    {
        const double MinColWidth = 76;
        const double MaxColWidth = 260;
        const double CellPadding = 26;

        int colCount = table.Columns.Count;
        var widths = new double[colCount];
        var typeface = new Typeface(options.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        for (int c = 0; c < colCount; c++)
        {
            double maxText = 0;
            foreach (var row in table.Rows)
            {
                if (c >= row.Cells.Count) continue;
                var plain = MarkdownReader.PlainText(row.Cells[c].Inlines);
                if (plain.Length == 0) continue;
                foreach (var segment in plain.Split('\n'))
                {
                    if (segment.Length == 0) continue;
                    var formatted = new FormattedText(
                        segment,
                        CultureInfo.CurrentUICulture,
                        FlowDirection.LeftToRight,
                        typeface,
                        options.FontSize,
                        Brushes.Black,
                        1.0);
                    if (formatted.WidthIncludingTrailingWhitespace > maxText)
                        maxText = formatted.WidthIncludingTrailingWhitespace;
                }
            }
            widths[c] = Math.Clamp(Math.Ceiling(maxText) + CellPadding, MinColWidth, MaxColWidth);
        }

        return widths;
    }

    static void AddInlines(InlineCollection target, IReadOnlyList<MdInline> inlines, MarkdownRenderOptions options)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText text:
                    target.Add(new Run(text.Text));
                    break;
                case MdLineBreak lb:
                    target.Add(lb.Hard ? new LineBreak() : new Run(" "));
                    break;
                case MdCodeSpan code:
                    target.Add(new Run(code.Code)
                    {
                        FontFamily = MonospaceFont,
                        FontSize = Math.Max(11, options.FontSize - 0.5),
                        Background = options.Theme.InlineCodeBackground,
                        Foreground = options.Theme.Ink
                    });
                    break;
                case MdEmphasis emphasis:
                {
                    Span span = emphasis.Style switch
                    {
                        MdEmphasisStyle.Bold => new Bold(),
                        MdEmphasisStyle.Italic => new Italic(),
                        MdEmphasisStyle.Strikethrough => new Span { TextDecorations = TextDecorations.Strikethrough },
                        _ => new Span()
                    };
                    AddInlines(span.Inlines, emphasis.Inlines, options);
                    target.Add(span);
                    break;
                }
                case MdLink link:
                {
                    var hyperlink = new Hyperlink
                    {
                        NavigateUri = link.Uri,
                        Foreground = options.Theme.Link,
                        TextDecorations = TextDecorations.Underline,
                        ToolTip = link.Uri.AbsoluteUri,
                        Cursor = Cursors.Hand
                    };
                    hyperlink.Click += (_, e) =>
                    {
                        e.Handled = true;
                        options.OpenLink(link.Uri);
                    };
                    AddInlines(hyperlink.Inlines, link.Inlines, options);
                    target.Add(hyperlink);
                    break;
                }
                case MdFileLink fileLink:
                {
                    if (options.OpenFileDirectory != null)
                    {
                        var hyperlink = new Hyperlink
                        {
                            Tag = "LocalFileLink",
                            Foreground = options.Theme.Link,
                            TextDecorations = TextDecorations.Underline,
                            ToolTip = (options.Chinese ? "打开所在目录：" : "Open folder: ") + fileLink.FullPath,
                            Cursor = Cursors.Hand
                        };
                        hyperlink.Click += (_, e) =>
                        {
                            e.Handled = true;
                            options.OpenFileDirectory(fileLink.FullPath);
                        };
                        AddInlines(hyperlink.Inlines, fileLink.Inlines, options);
                        target.Add(hyperlink);
                    }
                    else
                    {
                        AddInlines(target, fileLink.Inlines, options);
                    }
                    break;
                }
            }
        }
    }

    static ContextMenu BuildSelectionContextMenu(bool chinese, FontFamily fontFamily)
    {
        var menu = new ContextMenu { FontFamily = fontFamily };
        menu.Items.Add(new MenuItem
        {
            Header = chinese ? "复制" : "Copy",
            Command = ApplicationCommands.Copy
        });
        menu.Items.Add(new MenuItem
        {
            Header = chinese ? "全选" : "Select all",
            Command = ApplicationCommands.SelectAll
        });
        return menu;
    }

    static void ForwardVerticalWheel(UIElement element, bool allowShiftHorizontal)
    {
        element.PreviewMouseWheel += (sender, e) =>
        {
            if (e.Handled) return;
            if (allowShiftHorizontal &&
                (Keyboard.Modifiers & ModifierKeys.Shift) != 0 &&
                sender is ScrollViewer sv &&
                sv.ScrollableWidth > 0)
            {
                sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
                e.Handled = true;
                return;
            }

            e.Handled = true;
            if (VisualTreeHelper.GetParent((DependencyObject)sender) is UIElement parent)
            {
                parent.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                {
                    RoutedEvent = UIElement.MouseWheelEvent,
                    Source = sender
                });
            }
        };
    }
}
