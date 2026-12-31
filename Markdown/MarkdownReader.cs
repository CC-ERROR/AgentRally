using System.Globalization;
using System.Text;
using Markdig;
using Markdig.Extensions.EmphasisExtras;
using Markdig.Extensions.Tables;
using Markdig.Helpers;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;

namespace AgentRally.Markdown;

public static class MarkdownReader
{
    const int MaxNestingDepth = 32;

    public static MarkdownPipeline Pipeline { get; } = new MarkdownPipelineBuilder()
        .DisableHtml()
        .UsePipeTables()
        .UseEmphasisExtras(EmphasisExtraOptions.Strikethrough)
        .UseCjkFriendlyEmphasis()
        .UseAutoLinks()
        .Build();

    public static MdDocument Parse(string? markdown, string? projectRoot = null)
    {
        if (string.IsNullOrEmpty(markdown)) return new MdDocument([]);

        var normalized = NormalizeLineEndings(markdown);
        var document = Markdig.Markdown.Parse(normalized, Pipeline);
        var blocks = ConvertBlocks(document, 0, projectRoot);
        return new MdDocument(blocks);
    }

    public static string NormalizeLineEndings(string text)
    {
        if (!text.Contains('\r')) return text;
        return text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
    }

    public static string PlainText(IReadOnlyList<MdInline> inlines)
    {
        var sb = new StringBuilder();
        AppendPlainText(inlines, sb);
        return sb.ToString();
    }

    static void AppendPlainText(IReadOnlyList<MdInline> inlines, StringBuilder sb)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MdText text:
                    sb.Append(text.Text);
                    break;
                case MdLineBreak lb:
                    sb.Append(lb.Hard ? '\n' : ' ');
                    break;
                case MdCodeSpan code:
                    sb.Append(code.Code);
                    break;
                case MdEmphasis em:
                    AppendPlainText(em.Inlines, sb);
                    break;
                case MdLink link:
                    AppendPlainText(link.Inlines, sb);
                    break;
                case MdFileLink fileLink:
                    AppendPlainText(fileLink.Inlines, sb);
                    break;
            }
        }
    }

    static List<MdBlock> ConvertBlocks(ContainerBlock container, int depth, string? projectRoot)
    {
        var result = new List<MdBlock>();
        foreach (var block in container)
        {
            ConvertBlock(block, depth, projectRoot, result);
        }
        return result;
    }

    static void ConvertBlock(Block block, int depth, string? projectRoot, List<MdBlock> output)
    {
        switch (block)
        {
            case HeadingBlock heading:
            {
                var inlines = ConvertInlines(heading.Inline, depth + 1, projectRoot);
                output.Add(new MdHeading(Math.Clamp(heading.Level, 1, 6), inlines));
                break;
            }
            case ParagraphBlock paragraph:
            {
                var inlines = ConvertInlines(paragraph.Inline, depth + 1, projectRoot);
                if (inlines.Count > 0) output.Add(new MdParagraph(inlines));
                break;
            }
            case QuoteBlock quote:
            {
                if (depth >= MaxNestingDepth)
                {
                    FlattenContainer(quote, projectRoot, output);
                }
                else
                {
                    var children = ConvertBlocks(quote, depth + 1, projectRoot);
                    if (children.Count > 0) output.Add(new MdQuote(children));
                }
                break;
            }
            case ThematicBreakBlock:
            {
                output.Add(new MdRule());
                break;
            }
            case ListBlock list:
            {
                if (depth >= MaxNestingDepth)
                {
                    FlattenContainer(list, projectRoot, output);
                }
                else
                {
                    var items = new List<MdListItem>();
                    foreach (var child in list)
                    {
                        if (child is ListItemBlock itemBlock)
                        {
                            var itemBlocks = ConvertBlocks(itemBlock, depth + 1, projectRoot);
                            items.Add(new MdListItem(itemBlocks));
                        }
                    }
                    if (items.Count > 0)
                    {
                        int start = 1;
                        if (list.IsOrdered && !string.IsNullOrWhiteSpace(list.OrderedStart) &&
                            int.TryParse(list.OrderedStart, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                            parsed >= 0)
                        {
                            start = parsed;
                        }
                        output.Add(new MdList(list.IsOrdered, start, items));
                    }
                }
                break;
            }
            case FencedCodeBlock fenced:
            {
                var code = ExtractCode(fenced.Lines, isFenced: true);
                var language = ExtractLanguage(fenced.Info);
                output.Add(new MdCodeBlock(code, language, Fenced: true));
                break;
            }
            case CodeBlock indented:
            {
                var code = ExtractCode(indented.Lines, isFenced: false);
                output.Add(new MdCodeBlock(code, "", Fenced: false));
                break;
            }
            case Table table:
            {
                var mdTable = ConvertTable(table, depth + 1, projectRoot);
                if (mdTable != null) output.Add(mdTable);
                break;
            }
            case HtmlBlock html:
            {
                var raw = ExtractLines(html.Lines);
                if (raw.Length > 0) output.Add(new MdParagraph([new MdText(raw)]));
                break;
            }
            case LinkReferenceDefinitionGroup:
            case LinkReferenceDefinition:
            case BlankLineBlock:
                break;
            case LeafBlock leaf:
            {
                if (leaf.Inline != null)
                {
                    var inlines = ConvertInlines(leaf.Inline, depth + 1, projectRoot);
                    if (inlines.Count > 0) output.Add(new MdParagraph(inlines));
                }
                else
                {
                    var raw = ExtractLines(leaf.Lines);
                    if (raw.Length > 0) output.Add(new MdParagraph([new MdText(raw)]));
                }
                break;
            }
            case ContainerBlock otherContainer:
            {
                if (depth >= MaxNestingDepth) FlattenContainer(otherContainer, projectRoot, output);
                else output.AddRange(ConvertBlocks(otherContainer, depth + 1, projectRoot));
                break;
            }
        }
    }

    static void FlattenContainer(ContainerBlock container, string? projectRoot, List<MdBlock> output)
    {
        foreach (var child in container)
        {
            if (child is ContainerBlock nested)
            {
                FlattenContainer(nested, projectRoot, output);
            }
            else if (child is LeafBlock leaf)
            {
                if (leaf.Inline != null)
                {
                    var inlines = ConvertInlines(leaf.Inline, MaxNestingDepth, projectRoot);
                    if (inlines.Count > 0) output.Add(new MdParagraph(inlines));
                }
                else
                {
                    var raw = ExtractLines(leaf.Lines);
                    if (raw.Length > 0) output.Add(new MdParagraph([new MdText(raw)]));
                }
            }
        }
    }

    static MdTable? ConvertTable(Table table, int depth, string? projectRoot)
    {
        var columns = new List<MdTableColumn>();
        foreach (var def in table.ColumnDefinitions)
        {
            var align = def.Alignment switch
            {
                TableColumnAlign.Left => MdAlignment.Left,
                TableColumnAlign.Center => MdAlignment.Center,
                TableColumnAlign.Right => MdAlignment.Right,
                _ => MdAlignment.None
            };
            columns.Add(new MdTableColumn(align));
        }

        var rawRows = new List<(bool IsHeader, List<MdTableCell> Cells)>();
        int maxCols = columns.Count;

        foreach (var rowObj in table)
        {
            if (rowObj is not TableRow row) continue;
            var cells = new List<MdTableCell>();
            foreach (var cellObj in row)
            {
                if (cellObj is not TableCell cell) continue;
                var cellInlines = new List<MdInline>();
                bool firstBlock = true;
                foreach (var cellBlock in cell)
                {
                    if (!firstBlock && cellInlines.Count > 0) cellInlines.Add(new MdLineBreak(Hard: true));
                    firstBlock = false;
                    if (cellBlock is LeafBlock leaf)
                    {
                        if (leaf.Inline != null)
                            cellInlines.AddRange(ConvertInlines(leaf.Inline, depth + 1, projectRoot));
                        else
                        {
                            var raw = ExtractLines(leaf.Lines);
                            if (raw.Length > 0) cellInlines.Add(new MdText(raw));
                        }
                    }
                    else if (cellBlock is ContainerBlock nested)
                    {
                        var flattened = new List<MdBlock>();
                        FlattenContainer(nested, projectRoot, flattened);
                        foreach (var fb in flattened)
                        {
                            if (fb is MdParagraph p) cellInlines.AddRange(p.Inlines);
                        }
                    }
                }
                cells.Add(new MdTableCell(CoalesceText(cellInlines)));
            }
            if (cells.Count > maxCols) maxCols = cells.Count;
            rawRows.Add((row.IsHeader, cells));
        }

        if (maxCols == 0 || rawRows.Count == 0) return null;

        while (columns.Count < maxCols)
            columns.Add(new MdTableColumn(MdAlignment.None));

        var normalizedRows = new List<MdTableRow>(rawRows.Count);
        foreach (var (isHeader, cells) in rawRows)
        {
            while (cells.Count < maxCols)
                cells.Add(new MdTableCell([]));
            normalizedRows.Add(new MdTableRow(isHeader, cells));
        }

        return new MdTable(columns, normalizedRows);
    }

    static List<MdInline> ConvertInlines(ContainerInline? container, int depth, string? projectRoot)
    {
        var list = new List<MdInline>();
        if (container == null) return list;

        for (var node = container.FirstChild; node != null; node = node.NextSibling)
        {
            ConvertInline(node, depth, projectRoot, list);
        }
        return CoalesceText(list);
    }

    static void ConvertInline(Inline inline, int depth, string? projectRoot, List<MdInline> output)
    {
        switch (inline)
        {
            case LiteralInline literal:
            {
                var text = literal.Content.ToString();
                if (text.Length > 0) output.Add(new MdText(text));
                break;
            }
            case HtmlEntityInline entity:
            {
                var decoded = entity.Transcoded.ToString();
                if (decoded.Length > 0) output.Add(new MdText(decoded));
                break;
            }
            case HtmlInline html:
            {
                if (!string.IsNullOrEmpty(html.Tag)) output.Add(new MdText(html.Tag));
                break;
            }
            case LineBreakInline lb:
            {
                output.Add(new MdLineBreak(lb.IsHard));
                break;
            }
            case CodeInline code:
            {
                output.Add(new MdCodeSpan(code.Content));
                break;
            }
            case EmphasisInline emphasis:
            {
                var children = depth >= MaxNestingDepth
                    ? [new MdText(ExtractRawInlineText(emphasis))]
                    : ConvertInlines(emphasis, depth + 1, projectRoot);
                if (children.Count == 0) break;

                if (emphasis.DelimiterChar == '~' && emphasis.DelimiterCount >= 2)
                {
                    output.Add(new MdEmphasis(MdEmphasisStyle.Strikethrough, children));
                }
                else if (emphasis.DelimiterChar is '*' or '_')
                {
                    var style = emphasis.DelimiterCount >= 2 ? MdEmphasisStyle.Bold : MdEmphasisStyle.Italic;
                    output.Add(new MdEmphasis(style, children));
                }
                else
                {
                    output.AddRange(children);
                }
                break;
            }
            case AutolinkInline autolink:
            {
                var raw = autolink.Url ?? "";
                if (SafeExternalLink.TryCreate(raw, out var uri) && uri != null)
                {
                    output.Add(new MdLink(uri, raw, [new MdText(raw)]));
                }
                else if (SafeLocalFileLink.TryResolve(raw, projectRoot, out var filePath) && filePath != null)
                {
                    output.Add(new MdFileLink(filePath, raw, [new MdText(raw)]));
                }
                else if (raw.Length > 0)
                {
                    output.Add(new MdText(raw));
                }
                break;
            }
            case LinkInline link:
            {
                var children = depth >= MaxNestingDepth
                    ? [new MdText(ExtractRawInlineText(link))]
                    : ConvertInlines(link, depth + 1, projectRoot);

                if (link.IsImage)
                {
                    var alt = PlainText(children).Trim();
                    output.Add(new MdText(alt.Length > 0 ? $"[{alt}]" : "[image]"));
                    break;
                }

                var rawUrl = link.Url ?? "";
                if (SafeExternalLink.TryCreate(rawUrl, out var uri) && uri != null)
                {
                    var label = children.Count > 0 ? children : [new MdText(uri.AbsoluteUri)];
                    output.Add(new MdLink(uri, rawUrl, label));
                }
                else if (SafeLocalFileLink.TryResolve(rawUrl, projectRoot, out var filePath) && filePath != null)
                {
                    var label = children.Count > 0 ? StripLinks(children) : [new MdText(Path.GetFileName(filePath))];
                    output.Add(new MdFileLink(filePath, rawUrl, label));
                }
                else
                {
                    // Unsafe or out-of-project link: render label as inert plain text only.
                    if (children.Count > 0)
                    {
                        output.AddRange(StripLinks(children));
                    }
                    else if (rawUrl.Length > 0)
                    {
                        output.Add(new MdText(rawUrl));
                    }
                }
                break;
            }
            case ContainerInline otherContainer:
            {
                if (depth >= MaxNestingDepth)
                {
                    var text = ExtractRawInlineText(otherContainer);
                    if (text.Length > 0) output.Add(new MdText(text));
                }
                else
                {
                    output.AddRange(ConvertInlines(otherContainer, depth + 1, projectRoot));
                }
                break;
            }
        }
    }

    static IReadOnlyList<MdInline> StripLinks(IReadOnlyList<MdInline> inlines)
    {
        var result = new List<MdInline>(inlines.Count);
        foreach (var item in inlines)
        {
            switch (item)
            {
                case MdLink nestedLink:
                    result.AddRange(StripLinks(nestedLink.Inlines));
                    break;
                case MdFileLink nestedFileLink:
                    result.AddRange(StripLinks(nestedFileLink.Inlines));
                    break;
                case MdEmphasis em:
                    result.Add(new MdEmphasis(em.Style, StripLinks(em.Inlines)));
                    break;
                default:
                    result.Add(item);
                    break;
            }
        }
        return result;
    }

    static string ExtractRawInlineText(ContainerInline container)
    {
        var sb = new StringBuilder();
        for (var node = container.FirstChild; node != null; node = node.NextSibling)
        {
            switch (node)
            {
                case LiteralInline lit:
                    sb.Append(lit.Content.ToString());
                    break;
                case CodeInline code:
                    sb.Append(code.Content);
                    break;
                case HtmlEntityInline ent:
                    sb.Append(ent.Transcoded.ToString());
                    break;
                case HtmlInline html:
                    sb.Append(html.Tag);
                    break;
                case LineBreakInline lb:
                    sb.Append(lb.IsHard ? '\n' : ' ');
                    break;
                case ContainerInline nested:
                    sb.Append(ExtractRawInlineText(nested));
                    break;
            }
        }
        return sb.ToString();
    }

    static List<MdInline> CoalesceText(List<MdInline> inlines)
    {
        if (inlines.Count <= 1) return inlines;
        var merged = new List<MdInline>(inlines.Count);
        foreach (var item in inlines)
        {
            if (item is MdText current && merged.Count > 0 && merged[^1] is MdText prev)
            {
                merged[^1] = new MdText(prev.Text + current.Text);
            }
            else
            {
                merged.Add(item);
            }
        }
        return merged;
    }

    static string ExtractLanguage(string? info)
    {
        if (string.IsNullOrWhiteSpace(info)) return "";
        var trimmed = info.Trim();
        int space = trimmed.IndexOfAny([' ', '\t', '\r', '\n']);
        var token = space >= 0 ? trimmed[..space] : trimmed;
        var sb = new StringBuilder(token.Length);
        foreach (var ch in token)
        {
            if (!char.IsControl(ch)) sb.Append(ch);
        }
        return sb.ToString();
    }

    static string ExtractCode(StringLineGroup lines, bool isFenced)
    {
        if (lines.Lines == null || lines.Count == 0) return "";
        int count = lines.Count;
        // Markdig can include a trailing empty StringLine slot for the closing line in some blocks.
        if (!isFenced)
        {
            while (count > 0 && lines.Lines[count - 1].Slice.IsEmpty) count--;
        }
        else if (count > 0 && lines.Lines[count - 1].Slice.IsEmpty && lines.Lines[count - 1].Slice.Start == 0 && lines.Lines[count - 1].Slice.End == -1)
        {
            count--;
        }
        if (count == 0) return "";

        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines.Lines[i].Slice.ToString());
        }
        return sb.ToString();
    }

    static string ExtractLines(StringLineGroup lines)
    {
        if (lines.Lines == null || lines.Count == 0) return "";
        var sb = new StringBuilder();
        for (int i = 0; i < lines.Count; i++)
        {
            if (i > 0) sb.Append('\n');
            sb.Append(lines.Lines[i].Slice.ToString());
        }
        return sb.ToString().TrimEnd('\n');
    }
}
