namespace Desktop;

public enum SyntaxTokenKind
{
    Plain,
    Keyword,
    String,
    Comment,
    Number,
    Type
}

public readonly record struct SyntaxToken(SyntaxTokenKind Kind, string Text);

/// <summary>
/// Lightweight, offline, zero-dependency code tokenizer for Markdown code blocks.
/// Unknown languages safely fall back to a single Plain token.
/// </summary>
public static class SyntaxHighlighter
{
    static readonly HashSet<string> CLikeKeywords = new(StringComparer.Ordinal)
    {
        "abstract","as","async","await","base","bool","break","byte","case","catch","char","checked","class","const",
        "continue","decimal","default","delegate","do","double","else","enum","event","explicit","extern","false",
        "finally","fixed","float","for","foreach","from","function","get","global","goto","if","implements","implicit",
        "import","in","init","int","interface","internal","is","let","lock","long","match","namespace","new","null",
        "object","operator","out","override","package","params","private","protected","public","readonly","record",
        "ref","required","return","sbyte","sealed","select","set","short","sizeof","stackalloc","static","string",
        "struct","super","switch","this","throw","true","try","type","typeof","uint","ulong","unchecked","unsafe",
        "ushort","using","val","var","virtual","void","volatile","where","while","with","yield","export","extends",
        "fn","impl","mod","mut","pub","trait","use","crate","func","defer","go","chan","map","range","final","throws"
    };

    static readonly HashSet<string> PythonKeywords = new(StringComparer.Ordinal)
    {
        "and","as","assert","async","await","break","class","continue","def","del","elif","else","except","False",
        "finally","for","from","global","if","import","in","is","lambda","None","nonlocal","not","or","pass",
        "raise","return","True","try","while","with","yield","match","case"
    };

    static readonly HashSet<string> ShellKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "if","then","else","elif","fi","for","in","do","done","while","until","case","esac","function","return",
        "local","export","unset","exit","param","foreach","switch","try","catch","finally","throw","true","false",
        "null","echo","cd","set","let"
    };

    static readonly HashSet<string> SqlKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "select","from","where","insert","into","values","update","set","delete","create","table","index","drop",
        "alter","add","join","left","right","inner","outer","on","as","and","or","not","null","is","in","like",
        "order","by","group","having","limit","offset","distinct","union","all","case","when","then","else","end",
        "primary","key","foreign","references","exists","begin","commit","rollback","transaction","pragma","count"
    };

    static readonly HashSet<string> JsonKeywords = new(StringComparer.Ordinal) { "true", "false", "null" };

    enum LanguageFamily { Unknown, CLike, Python, Shell, Sql, Json, Yaml }

    static LanguageFamily Classify(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return LanguageFamily.Unknown;
        return language.Trim().ToLowerInvariant() switch
        {
            "cs" or "c#" or "csharp" or "java" or "js" or "javascript" or "jsx" or "ts" or "typescript" or "tsx"
                or "go" or "golang" or "rust" or "rs" or "c" or "cpp" or "c++" or "h" or "hpp" or "kt" or "kotlin"
                or "swift" or "dart" or "php" => LanguageFamily.CLike,
            "py" or "python" => LanguageFamily.Python,
            "sh" or "bash" or "zsh" or "shell" or "ps1" or "powershell" or "pwsh" => LanguageFamily.Shell,
            "sql" or "sqlite" or "postgresql" or "mysql" => LanguageFamily.Sql,
            "json" or "jsonc" => LanguageFamily.Json,
            "yaml" or "yml" or "toml" => LanguageFamily.Yaml,
            _ => LanguageFamily.Unknown
        };
    }

    public static bool IsSupported(string? language) => Classify(language) != LanguageFamily.Unknown;

    public static IReadOnlyList<SyntaxToken> Tokenize(string code, string? language)
    {
        if (string.IsNullOrEmpty(code)) return [];
        var family = Classify(language);
        if (family == LanguageFamily.Unknown) return [new SyntaxToken(SyntaxTokenKind.Plain, code)];

        var tokens = new List<SyntaxToken>(Math.Min(code.Length / 4 + 8, 4096));
        int i = 0;
        int n = code.Length;
        int plainStart = 0;

        void FlushPlain(int end)
        {
            if (end > plainStart)
                tokens.Add(new SyntaxToken(SyntaxTokenKind.Plain, code[plainStart..end]));
        }

        void Emit(SyntaxTokenKind kind, int start, int end)
        {
            FlushPlain(start);
            tokens.Add(new SyntaxToken(kind, code[start..end]));
            plainStart = end;
        }

        bool hashComment = family is LanguageFamily.Python or LanguageFamily.Shell or LanguageFamily.Yaml;
        bool slashComment = family is LanguageFamily.CLike or LanguageFamily.Json;
        bool dashComment = family == LanguageFamily.Sql;
        var keywords = family switch
        {
            LanguageFamily.Python => PythonKeywords,
            LanguageFamily.Shell => ShellKeywords,
            LanguageFamily.Sql => SqlKeywords,
            LanguageFamily.Json => JsonKeywords,
            LanguageFamily.Yaml => JsonKeywords,
            _ => CLikeKeywords
        };

        while (i < n)
        {
            char c = code[i];

            // Line comments
            if ((hashComment && c == '#') ||
                (slashComment && c == '/' && i + 1 < n && code[i + 1] == '/') ||
                (dashComment && c == '-' && i + 1 < n && code[i + 1] == '-'))
            {
                int start = i;
                while (i < n && code[i] != '\n') i++;
                Emit(SyntaxTokenKind.Comment, start, i);
                continue;
            }

            // Block comments /* ... */
            if ((slashComment || dashComment) && c == '/' && i + 1 < n && code[i + 1] == '*')
            {
                int start = i;
                i += 2;
                while (i + 1 < n && !(code[i] == '*' && code[i + 1] == '/')) i++;
                i = Math.Min(n, i + 2);
                Emit(SyntaxTokenKind.Comment, start, i);
                continue;
            }

            // Strings ("...", '...', `...`)
            if (c is '"' or '\'' or '`')
            {
                int start = i;
                char quote = c;
                i++;
                while (i < n)
                {
                    if (code[i] == '\\' && i + 1 < n && quote != '`') { i += 2; continue; }
                    if (code[i] == quote) { i++; break; }
                    if (code[i] == '\n' && quote != '`') break;
                    i++;
                }
                Emit(SyntaxTokenKind.String, start, i);
                continue;
            }

            // Numbers
            if (char.IsAsciiDigit(c) && (i == 0 || !IsIdentChar(code[i - 1])))
            {
                int start = i;
                if (c == '0' && i + 1 < n && (code[i + 1] is 'x' or 'X'))
                {
                    i += 2;
                    while (i < n && (char.IsAsciiHexDigit(code[i]) || code[i] == '_')) i++;
                }
                else
                {
                    while (i < n && (char.IsAsciiDigit(code[i]) || code[i] == '.' || code[i] == '_')) i++;
                }
                Emit(SyntaxTokenKind.Number, start, i);
                continue;
            }

            // Identifiers / Keywords / Types
            if (char.IsAsciiLetter(c) || c == '_')
            {
                int start = i;
                while (i < n && IsIdentChar(code[i])) i++;
                var word = code[start..i];
                if (keywords.Contains(word))
                    Emit(SyntaxTokenKind.Keyword, start, i);
                else if (family == LanguageFamily.CLike && word.Length >= 2 && char.IsAsciiLetterUpper(word[0]) && word.Any(char.IsAsciiLetterLower))
                    Emit(SyntaxTokenKind.Type, start, i);
                continue;
            }

            i++;
        }

        FlushPlain(n);
        return tokens;
    }

    static bool IsIdentChar(char c) => char.IsAsciiLetterOrDigit(c) || c == '_';
}
