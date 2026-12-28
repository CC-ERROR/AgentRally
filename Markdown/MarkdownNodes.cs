namespace AgentRally.Markdown;

public sealed record MdDocument(IReadOnlyList<MdBlock> Blocks);

public abstract record MdBlock;

public sealed record MdHeading(int Level, IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdParagraph(IReadOnlyList<MdInline> Inlines) : MdBlock;

public sealed record MdQuote(IReadOnlyList<MdBlock> Blocks) : MdBlock;

public sealed record MdRule() : MdBlock;

public sealed record MdList(bool Ordered, int Start, IReadOnlyList<MdListItem> Items) : MdBlock;

public sealed record MdListItem(IReadOnlyList<MdBlock> Blocks);

public sealed record MdCodeBlock(string Code, string Language, bool Fenced) : MdBlock;

public enum MdAlignment
{
    None,
    Left,
    Center,
    Right
}

public sealed record MdTableColumn(MdAlignment Alignment);

public sealed record MdTableCell(IReadOnlyList<MdInline> Inlines);

public sealed record MdTableRow(bool IsHeader, IReadOnlyList<MdTableCell> Cells);

public sealed record MdTable(IReadOnlyList<MdTableColumn> Columns, IReadOnlyList<MdTableRow> Rows) : MdBlock;

public abstract record MdInline;

public sealed record MdText(string Text) : MdInline;

public sealed record MdLineBreak(bool Hard) : MdInline;

public sealed record MdCodeSpan(string Code) : MdInline;

public enum MdEmphasisStyle
{
    Italic,
    Bold,
    Strikethrough
}

public sealed record MdEmphasis(MdEmphasisStyle Style, IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdLink(Uri Uri, string RawUrl, IReadOnlyList<MdInline> Inlines) : MdInline;

public sealed record MdFileLink(string FullPath, string RawUrl, IReadOnlyList<MdInline> Inlines) : MdInline;
