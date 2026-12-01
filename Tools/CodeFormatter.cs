using System.Text;
using System.Text.RegularExpressions;

namespace UtilMaster3000;

// ======================================================
// CODE PRETTIER  (Code mode)
// Tidies C# and Luau: indentation, spacing, brace style, missing semicolons / then / do,
// blank lines. Strings and comments are never touched (they are lifted out of each line
// first and put back afterwards).
//
//   CodeResult r = CodeFormatter.Format(text, CodeLanguage.CSharp);   // whole text
//   string add   = CodeFormatter.Complete("int x = 5", CodeLanguage.CSharp);  // ";" for one typed line
// ======================================================

internal enum CodeLanguage
{
    CSharp,
    Luau
}

internal sealed record CodeResult(string Text, List<string> Warnings);

internal static class CodeFormatter
{
    public static readonly string[] LanguageNames = { "C#", "Luau" };

    // 0 = tabs, 1 = two spaces, 2 = four spaces.
    public static readonly string[] IndentNames = { "Tabs", "2 spaces", "4 spaces" };
    private static readonly string[] IndentUnits = { "\t", "  ", "    " };

    // A literal (string, character, inline comment) that was lifted out of a line.
    private const char Hole = '';

    private const string Operand = @"[\w\)\]]";

    private static readonly HashSet<string> BeforeUnary = new()
    {
        "return", "case", "in", "yield", "and", "or", "not", "then", "else", "do", "until", "if", "elseif",
        "while", "throw", "await", "when", "is"
    };

    // ---------------------------------------------------------------- lines

    private sealed class Line
    {
        public string Code = "";                 // literals replaced by Hole, trimmed
        public List<string> Lits = new();
        public string Comment = "";              // trailing comment (with its // or --)
        public bool Raw;                         // inside a multi-line string / comment: left alone
        public string RawText = "";
        public bool Preproc;
        public bool StartsInLiteral;             // begins with the end of a multi-line string / comment
        public bool OpensLiteral;                // ends inside a multi-line string / comment
        public bool Blank => !Raw && Code.Length == 0 && Comment.Length == 0;
    }

    private enum Open
    {
        None,
        BlockComment,
        Verbatim,
        RawString,
        LuaLong
    }

    private sealed class Scanner
    {
        public Open Mode;
        public int Level;     // quotes of a raw string, or = signs of a Lua long bracket
        public bool InComment;
    }

    private static string Restore(string code, List<string> lits)
    {
        if (lits.Count == 0 || code.IndexOf(Hole) < 0)
            return code;

        StringBuilder sb = new(code.Length + 16);
        int next = 0;

        foreach (char c in code)
        {
            if (c == Hole && next < lits.Count)
                sb.Append(lits[next++]);
            else
                sb.Append(c);
        }

        return sb.ToString();
    }

    // Reads one line of source. Literals become holes; a trailing comment is split off.
    private static Line Scan(string text, Scanner st, CodeLanguage lang)
    {
        Line line = new();
        bool luau = lang == CodeLanguage.Luau;
        StringBuilder code = new();
        int i = 0;

        // Continuing something from an earlier line.
        if (st.Mode != Open.None)
        {
            int end = FindEnd(text, 0, st, luau);

            if (end < 0)
            {
                line.Raw = true;
                line.RawText = text;
                return line;
            }

            // A comment that ends and leaves nothing after it is just a comment line.
            if (st.InComment && text[end..].Trim().Length == 0)
            {
                st.Mode = Open.None;
                line.Raw = true;
                line.RawText = text;
                return line;
            }

            // The rest of the line after the closing part is code again.
            line.Lits.Add(text[..end]);
            line.StartsInLiteral = true;
            code.Append(Hole);
            i = end;
            st.Mode = Open.None;
        }
        else if (!luau && text.TrimStart().StartsWith('#'))
        {
            line.Preproc = true;
            line.Code = text.Trim();
            return line;
        }

        while (i < text.Length)
        {
            char c = text[i];

            // ---- comments
            if (!luau && c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                line.Comment = text[i..].TrimEnd();
                break;
            }

            if (!luau && c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int close = text.IndexOf("*/", i + 2, StringComparison.Ordinal);

                if (close < 0)
                {
                    st.Mode = Open.BlockComment;
                    st.InComment = true;
                    line.Lits.Add(text[i..]);
                    code.Append(Hole);
                    i = text.Length;
                    break;
                }

                line.Lits.Add(text[i..(close + 2)]);
                code.Append(Hole);
                i = close + 2;
                continue;
            }

            if (luau && c == '-' && i + 1 < text.Length && text[i + 1] == '-')
            {
                int level = LongBracketLevel(text, i + 2);

                if (level < 0)
                {
                    line.Comment = text[i..].TrimEnd();
                    break;
                }

                string closer = "]" + new string('=', level) + "]";
                int close = text.IndexOf(closer, i + 2, StringComparison.Ordinal);

                if (close < 0)
                {
                    st.Mode = Open.LuaLong;
                    st.Level = level;
                    st.InComment = true;
                    line.Lits.Add(text[i..]);
                    code.Append(Hole);
                    i = text.Length;
                    break;
                }

                line.Lits.Add(text[i..(close + closer.Length)]);
                code.Append(Hole);
                i = close + closer.Length;
                continue;
            }

            // ---- strings
            if (c == '"' || c == '\'' || (luau && c == '`'))
            {
                int start = i;

                // C# prefixes ($, @) were already copied into the code; take them with the literal.
                while (!luau && code.Length > 0 && (code[^1] == '@' || code[^1] == '$'))
                {
                    start--;
                    code.Length--;
                }

                bool verbatim = !luau && c == '"' && text[start..i].Contains('@');

                if (!luau && c == '"' && i + 2 < text.Length && text[i + 1] == '"' && text[i + 2] == '"')
                {
                    int quotes = 3;

                    while (i + quotes < text.Length && text[i + quotes] == '"')
                        quotes++;

                    string closer = new('"', quotes);
                    int close = text.IndexOf(closer, i + quotes, StringComparison.Ordinal);

                    if (close < 0)
                    {
                        st.Mode = Open.RawString;
                        st.InComment = false;
                        st.Level = quotes;
                        line.Lits.Add(text[start..]);
                        code.Append(Hole);
                        i = text.Length;
                        break;
                    }

                    line.Lits.Add(text[start..(close + quotes)]);
                    code.Append(Hole);
                    i = close + quotes;
                    continue;
                }

                int j = i + 1;
                bool closed = false;

                while (j < text.Length)
                {
                    if (verbatim)
                    {
                        if (text[j] == '"')
                        {
                            if (j + 1 < text.Length && text[j + 1] == '"')
                            {
                                j += 2;
                                continue;
                            }

                            closed = true;
                            j++;
                            break;
                        }

                        j++;
                        continue;
                    }

                    if (text[j] == '\\')
                    {
                        j += 2;
                        continue;
                    }

                    if (text[j] == c)
                    {
                        closed = true;
                        j++;
                        break;
                    }

                    j++;
                }

                if (j > text.Length)
                    j = text.Length;

                line.Lits.Add(text[start..j]);
                code.Append(Hole);

                if (!closed && verbatim)
                {
                    st.Mode = Open.Verbatim;
                    st.InComment = false;
                }

                i = j;
                continue;
            }

            if (luau && c == '[')
            {
                int level = LongBracketLevel(text, i);

                if (level >= 0)
                {
                    string closer = "]" + new string('=', level) + "]";
                    int close = text.IndexOf(closer, i + level + 2, StringComparison.Ordinal);

                    if (close < 0)
                    {
                        st.Mode = Open.LuaLong;
                        st.Level = level;
                        st.InComment = false;
                        line.Lits.Add(text[i..]);
                        code.Append(Hole);
                        i = text.Length;
                        break;
                    }

                    line.Lits.Add(text[i..(close + closer.Length)]);
                    code.Append(Hole);
                    i = close + closer.Length;
                    continue;
                }
            }

            code.Append(c);
            i++;
        }

        line.Code = code.ToString().Trim();
        line.OpensLiteral = st.Mode != Open.None;
        return line;
    }

    // "[[" or "[=[" at index: the number of = signs, or -1 when it is not a long bracket.
    private static int LongBracketLevel(string text, int at)
    {
        if (at >= text.Length || text[at] != '[')
            return -1;

        int j = at + 1;

        while (j < text.Length && text[j] == '=')
            j++;

        return j < text.Length && text[j] == '[' ? j - at - 1 : -1;
    }

    // Where the multi-line thing that is open ends in this line (index after it), or -1.
    private static int FindEnd(string text, int from, Scanner st, bool luau)
    {
        switch (st.Mode)
        {
            case Open.BlockComment:
            {
                int e = text.IndexOf("*/", from, StringComparison.Ordinal);
                return e < 0 ? -1 : e + 2;
            }

            case Open.Verbatim:
            {
                for (int j = from; j < text.Length; j++)
                {
                    if (text[j] != '"')
                        continue;

                    if (j + 1 < text.Length && text[j + 1] == '"')
                    {
                        j++;
                        continue;
                    }

                    return j + 1;
                }

                return -1;
            }

            case Open.RawString:
            {
                string closer = new('"', st.Level);
                int e = text.IndexOf(closer, from, StringComparison.Ordinal);
                return e < 0 ? -1 : e + st.Level;
            }

            case Open.LuaLong:
            {
                string closer = "]" + new string('=', st.Level) + "]";
                int e = text.IndexOf(closer, from, StringComparison.Ordinal);
                return e < 0 ? -1 : e + closer.Length;
            }
        }

        return -1;
    }

    // ---------------------------------------------------------------- public API

    public static CodeResult Format(string source, CodeLanguage lang, int indentStyle = 2)
    {
        List<string> warnings = new();
        string unit = IndentUnits[Math.Clamp(indentStyle, 0, IndentUnits.Length - 1)];
        bool endsWithNewline = source.EndsWith('\n');

        string[] texts = source.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        Scanner scanner = new();
        List<Line> lines = new();

        foreach (string t in texts)
        {
            Line line = Scan(t, scanner, lang);

            if (!line.Raw && !line.Preproc)
                line.Code = Tidy(line.Code, lang);

            lines.Add(line);
        }

        if (scanner.Mode != Open.None)
            warnings.Add("a string or comment is never closed");

        if (lang == CodeLanguage.CSharp)
            lines = SplitCSharp(lines);

        List<string> output = lang == CodeLanguage.CSharp
            ? LayoutCSharp(lines, unit, warnings)
            : LayoutLuau(lines, unit, warnings);

        output = CollapseBlanks(output, lang);

        string text = string.Join("\n", output).Replace("\u0001", "").TrimEnd('\n');

        if (endsWithNewline)
            text += "\n";

        return new CodeResult(text.Replace("\n", "\r\n"), warnings);
    }

    // What to add to one typed line before Enter (";" or " then" / " do"), or "".
    public static string Complete(string typed, CodeLanguage lang)
    {
        Line line = Scan(typed, new Scanner(), lang);

        if (line.Raw || line.Preproc || line.Code.Length == 0)
            return "";

        string code = Tidy(line.Code, lang);

        if (lang == CodeLanguage.Luau)
        {
            string fixedCode = LuauKeywords(code);
            return fixedCode.Length > code.Length && fixedCode.StartsWith(code) ? fixedCode[code.Length..] : "";
        }

        // Unbalanced brackets: the statement goes on.
        if (Depth(code) > 0)
            return "";

        // Plain words (a chat message, a sentence) are left alone.
        if (!Regex.IsMatch(code, @"[=\(\)\[\]\.]|\+\+|--|^(return|break|continue|throw|yield)\b"))
            return "";

        return NeedsSemicolon(code, "", false, false) ? ";" : "";
    }

    // ---------------------------------------------------------------- spacing

    private static string Tidy(string code, CodeLanguage lang)
    {
        if (code.Length == 0)
            return code;

        bool luau = lang == CodeLanguage.Luau;
        string s = Regex.Replace(code, @"[ \t]+", " ");

        if (luau)
        {
            s = s.Replace("!=", "~=").Replace("&&", " and ").Replace("||", " or ");
            s = Regex.Replace(s, @"\bnull\b", "nil");
            s = Regex.Replace(s, @"(?<![=~<>!])!(?!=)\s*", "not ");
            s = Regex.Replace(s, @"^([\w\.\[\]]+)\+\+;?$", "$1 += 1");
            s = Regex.Replace(s, @";$", "");
        }

        s = Regex.Replace(s, @"\s*,\s*", ", ");
        s = Regex.Replace(s, @"\s+;", ";");
        s = Regex.Replace(s, @";(?=[^\s;)\}])", "; ");
        s = Regex.Replace(s, @"([\(\[])\s+", "$1");
        s = Regex.Replace(s, @"\s+([\)\]])", "$1");

        string compound = luau
            ? @"==|~=|<=|>=|\.\.=|//=|\+=|-=|\*=|/=|%=|\^="
            : @"==|!=|<=|>=|&&|\|\||=>|\+=|-=|\*=|/=|%=|&=|\|=|\^=|<<=|>>=|\?\?=|\?\?";

        s = Regex.Replace(s, @"\s*(" + compound + @")\s*", " $1 ");

        string assignGuard = luau ? @"=!<>+\-*/%&|^?~." : @"=!<>+\-*/%&|^?";
        s = Regex.Replace(s, @"\s*(?<![" + assignGuard + @"])=(?![=>])\s*", " = ");

        if (luau)
        {
            s = Regex.Replace(s, @"\s*(?<![.])\.\.(?![.=])\s*", " .. ");
            s = Regex.Replace(s, @"\s*(?<![\w])//(?![=])\s*", " // ");
        }

        string arithmetic = Operand.Replace("]", "") + "]";
        s = Regex.Replace(s, @"(?<=" + arithmetic + @") *(\+\+|--|->|\+=|-=|\*=|/=|%=|[+\-*/%]) *(?=[\w\(!~])",
            m =>
            {
                string op = m.Groups[1].Value;

                if (op.Length > 1)
                    return m.Value;

                // "return -1", "case -1:" ... a minus after a keyword is a sign, not a subtraction.
                if (op is "-" or "+")
                {
                    int end = m.Index;

                    while (end > 0 && s[end - 1] == ' ')
                        end--;

                    int start = end;

                    while (start > 0 && char.IsLetter(s[start - 1]))
                        start--;

                    if (BeforeUnary.Contains(s[start..end]))
                        return m.Value;

                    // "1e-9", "2.5E+3": the sign of an exponent.
                    if (Regex.IsMatch(s[..end], @"(?<![\w.])\d[\d.]*[eE]$") && m.Index + m.Length < s.Length && char.IsDigit(s[m.Index + m.Length]))
                        return m.Value;
                }

                return " " + op + " ";
            });

        // "x>3" / "3<x": a comparison, when a number is next to it (otherwise it may be a generic like List<int>).
        s = Regex.Replace(s, @"(?<=[\w\)\]]) *([<>]) *(?=\d)", " $1 ");
        s = Regex.Replace(s, @"(?<=\d) *([<>]) *(?=[\w\(])", " $1 ");

        if (!luau)
        {
            // "{get; set;}" -> "{ get; set; }", "}while" -> "} while"
            s = Regex.Replace(s, @"(?<=\S)\{(?=.)", " {");
            s = Regex.Replace(s, @"\{(?=[^\s\}])", "{ ");
            s = Regex.Replace(s, @"(?<=[^\s\{])\}(?=.)", " }");
            s = Regex.Replace(s, @"^\}(?=\w)", "} ");
            s = Regex.Replace(s, @"(?<=[^\s\{])\}$", " }");
            s = Regex.Replace(s, @"(?<=\S)\{$", " {");

            // "a?b:c" -> "a ? b : c" (not "?." / "??" / "?[" / a nullable type)
            if (Regex.IsMatch(s, @"(?<=[\w\)\]])\?(?=[\w\(!-])") && !Regex.IsMatch(s, @"^(case|default)\b"))
            {
                s = Regex.Replace(s, @"(?<=[\w\)\]])\?(?=[\w\(!-])", " ? ");
                s = Regex.Replace(s, @"(?<=[\w\)\]]):(?=[\w\(!-])", " : ");
            }
        }

        s = luau
            ? Regex.Replace(s, @"\b(if|elseif|while|until|return|in|and|or|not)\s*\(", "$1 (")
            : Regex.Replace(s, @"\b(if|for|foreach|while|switch|catch|using|lock|fixed|when)\s*\(", "$1 (");

        s = Regex.Replace(s, @" {2,}", " ");

        return s.Trim();
    }

    private static string Comment(string comment, CodeLanguage lang)
    {
        if (comment.Length == 0)
            return comment;

        // "//note" -> "// note" (but not "///", "//!" or a Lua "--[[" / "--!strict")
        return lang == CodeLanguage.CSharp
            ? Regex.Replace(comment, @"^//(?=[A-Za-z0-9])", "// ")
            : Regex.Replace(comment, @"^--(?=[A-Za-z0-9])", "-- ");
    }

    // The code with the brackets that are still open at its end (strings are holes already).
    private static int Depth(string code)
    {
        int depth = 0;

        foreach (char c in code)
        {
            if (c is '(' or '[')
                depth++;
            else if (c is ')' or ']')
                depth--;
        }

        return depth;
    }

    // ---------------------------------------------------------------- C#

    private static readonly Regex ClassLike = new(
        @"^((public|private|protected|internal|static|sealed|abstract|partial|readonly|unsafe|new|file|ref)\s+)*(namespace|class|struct|interface|enum|record(\s+(class|struct))?)\b",
        RegexOptions.Compiled);

    private static readonly Regex DeclPattern = new(
        @"^(?:(?:[\w.<>\[\],?]+)\s+)+[\w.<>]+\s*\([^=]*\)(\s*(:\s*(base|this)\s*\(.*\)|where\b.*))?$",
        RegexOptions.Compiled);

    private static readonly Regex Modifiers = new(
        @"^(public|private|protected|internal|static|override|virtual|abstract|async|sealed|partial|unsafe|extern|new|readonly)\b.*\)$",
        RegexOptions.Compiled);

    private static readonly HashSet<string> NotDecl = new()
    {
        "return", "await", "throw", "new", "yield", "else", "var", "goto", "case", "using", "delegate", "break"
    };

    // Statements joined on one line are split, and "} else {" becomes three lines.
    private static List<Line> SplitCSharp(List<Line> lines)
    {
        List<Line> result = new();

        foreach (Line line in lines)
        {
            if (line.Raw || line.Preproc || line.Code.Length == 0)
            {
                result.Add(line);
                continue;
            }

            Queue<Line> work = new();
            work.Enqueue(line);

            while (work.Count > 0)
            {
                Line l = work.Dequeue();
                string code = l.Code;
                int cut = -1;
                string tail = "";

                // "}else", "} catch", "} finally": the brace is its own line.
                Match close = Regex.Match(code, @"^\}\s*(else|catch|finally)\b");

                if (close.Success)
                {
                    cut = 1;
                }
                else if (code.EndsWith('{') && code.Length > 1 && Allman(code[..^1].TrimEnd()))
                {
                    cut = code.Length - 1;
                }
                else if (!code.Contains('{') && !code.Contains('}') && code.StartsWith("for", StringComparison.Ordinal) == false)
                {
                    // "a = 1; b = 2;"
                    int depth = 0;

                    for (int i = 0; i < code.Length - 1; i++)
                    {
                        char c = code[i];

                        if (c is '(' or '[')
                            depth++;
                        else if (c is ')' or ']')
                            depth--;
                        else if (c == ';' && depth == 0 && code[i + 1] == ' ' && i + 2 < code.Length)
                        {
                            cut = i + 1;
                            break;
                        }
                    }
                }

                if (cut <= 0 || cut >= code.Length)
                {
                    result.Add(l);
                    continue;
                }

                string head = code[..cut].TrimEnd();
                tail = code[cut..].TrimStart();

                int holes = head.Count(c => c == Hole);

                Line first = new() { Code = head, Lits = l.Lits.Take(holes).ToList() };
                Line second = new()
                {
                    Code = tail,
                    Lits = l.Lits.Skip(holes).ToList(),
                    Comment = l.Comment
                };

                result.Add(first);
                work.Enqueue(second);
            }
        }

        return result;
    }

    // Does the text before an opening brace get the brace on a line of its own?
    private static bool Allman(string head)
    {
        if (head.Length == 0 || head.Contains("=>") || head.Contains("new ") || head.Contains("delegate"))
            return false;

        if (head.EndsWith('=') || head.EndsWith(',') || head.EndsWith('(') || head.EndsWith('['))
            return false;

        if (head is "else" or "try" or "finally" or "do" or "get" or "set" or "init" or "add" or "remove" or "unsafe")
            return true;

        if (head.EndsWith(')'))
            return true;

        if (ClassLike.IsMatch(head))
            return true;

        // "else if (x)" and friends already end with ")". "where T : class" ends a generic method.
        return false;
    }

    private enum Kind
    {
        Block,
        Switch,
        Init,
        DoBlock
    }

    private sealed class Frame
    {
        public Kind Kind;
        public int SavedParens;
        public bool LabelSeen;
        public string Header = "";   // the statement text in front of the brace
    }

    // "new" is left out on purpose: "new Foo()" in front of a brace is an object initializer, not a declaration.
    private static readonly Regex DeclModifiers = new(
        @"^(public|private|protected|internal|static|override|virtual|abstract|async|sealed|partial|unsafe|extern|readonly)b", RegexOptions.Compiled);

    private static readonly Regex ControlStart = new(
        @"^((else\s+if|if|for|foreach|while|lock|fixed|catch|using|switch)\s*\(|(else|try|finally|unsafe|checked)$)", RegexOptions.Compiled);

    // What a "{" opens, from the statement before it: a block of statements, a switch, a do, or a list of
    // values (object / collection initializer, "with", enum, switch expression) where no ";" belongs.
    private static Kind ClassifyBrace(string header)
    {
        header = header.Trim();

        if (Regex.IsMatch(header, @"^switch\s*\("))
            return Kind.Switch;

        if (header == "do")
            return Kind.DoBlock;

        if (Regex.IsMatch(header, @"\benum\b"))
            return Kind.Init;

        // A brace inside an unfinished argument list (an array or object being built) holds values.
        if (Depth(header) > 0 && !header.EndsWith("=>") && !Regex.IsMatch(header, @"bdelegateb"))
            return Kind.Init;

        // A lambda or anonymous method body is a block, whatever "new" is in front of it.
        if (header.EndsWith("=>") || Regex.IsMatch(header, @"\bdelegate\b"))
            return Kind.Block;

        // A declaration or a control statement, unless the text before its first "(" assigns something ("Client = new(...").
        string beforeParen = header.Contains('(') ? header[..header.IndexOf('(')] : header;
        bool assigns = Regex.IsMatch(beforeParen, @"(?<![=!<>])=(?![=>])");

        bool declaration = !assigns && (ControlStart.IsMatch(header) || DeclModifiers.IsMatch(header) || ClassLike.IsMatch(header) ||
                           Regex.IsMatch(header, @"\)\s*:\s*(base|this)\s*\("));

        if (!declaration && (Regex.IsMatch(header, @"\bnew\b") || Regex.IsMatch(header, @"\b(with|switch)$") ||
                             Regex.IsMatch(header, @"(=|\]|,)$")))
            return Kind.Init;

        return Kind.Block;
    }

    private static bool IsLabel(string code) =>
        Regex.IsMatch(code, @"^(case\b.*|default):\s*$") || Regex.IsMatch(code, @"^(case\b.*|default):\s+\S") ;

    private static readonly Regex Header = new(
        @"^(else\s+if|if|for|foreach|while|switch|lock|using|fixed|catch)\s*\(", RegexOptions.Compiled);

    // Index after the ')' that closes the '(' at the given position, or -1.
    private static int MatchParen(string s, int open)
    {
        int depth = 0;

        for (int i = open; i < s.Length; i++)
        {
            if (s[i] == '(')
                depth++;
            else if (s[i] == ')' && --depth == 0)
                return i + 1;
        }

        return -1;
    }

    private static bool NeedsSemicolon(string stmt, string next, bool lastClosedDo, bool inInit)
    {
        string t = stmt.Trim();

        if (inInit || t.Length == 0 || t[0] == '#')
            return false;

        char last = t[^1];

        if (last is ';' or '{' or '}' or ',' or ':')
            return t.StartsWith('}') && Regex.IsMatch(t, @"^\}\s*while\s*\(.*\)$") && last != ';' && last != ':' ? true : false;

        if (t.StartsWith('[') && last == ']')
            return false;

        // "List<(int A, int B)>" alone on a line: the name comes on the next one. "x is" / "a and": the pattern goes on.
        if (last == '>' || Regex.IsMatch(t, @"\b(is|and|or|not|as|when|with)$"))
            return false;

        if (last is '=' or '+' or '-' or '*' or '/' or '&' or '|' or '?' or '.' or '<' or '(' or '[' or '^' or '%' or '!' or '~')
            return t.EndsWith("++") || t.EndsWith("--");

        if (t.EndsWith("=>"))
            return false;

        string n = next.TrimStart();

        // The next line is a body, a continuation or a generic constraint.
        if (n.StartsWith('{') || n.StartsWith('.') || n.StartsWith("?") || n.StartsWith("&&") || n.StartsWith("||") ||
            n.StartsWith("=>") || Regex.IsMatch(n, @"^(or|and|is|as|when|with)\b") || n.StartsWith("where ") || n.StartsWith(": ") || n.StartsWith("+ ") || n.StartsWith("% ") || n.StartsWith("| ") || n.StartsWith("& ") || n.StartsWith("^ ") ||
            n.StartsWith("- ") || n.StartsWith("* ") || n.StartsWith("/ ") || n.StartsWith("??"))
            return false;

        if (lastClosedDo && Regex.IsMatch(t, @"^while\s*\(.*\)$"))
            return true;

        if (t.StartsWith("else", StringComparison.Ordinal) && (t.Length == 4 || !char.IsLetterOrDigit(t[4])))
        {
            string rest = t[4..].Trim();
            return rest.Length > 0 && NeedsSemicolon(rest, next, false, false);
        }

        if (t is "try" or "finally" or "do" or "checked" or "unsafe" or "default")
            return false;

        Match header = Header.Match(t);

        if (header.Success)
        {
            int close = MatchParen(t, header.Length - 1);

            if (close < 0)
                return false;

            string rest = t[close..].Trim();

            if (rest.Length == 0 || rest.StartsWith("when ") || rest.StartsWith("{"))
                return false;

            return NeedsSemicolon(rest, next, false, false);
        }

        if (Regex.IsMatch(t, @"^catch\b") || Regex.IsMatch(t, @"^finally\b"))
            return false;

        if (ClassLike.IsMatch(t) && !t.StartsWith("record", StringComparison.Ordinal))
            return false;

        if (t.StartsWith("delegate", StringComparison.Ordinal) && !t.Contains('='))
            return true;

        if (t.EndsWith(')') && !t.Contains('=') && !t.Contains("=>"))
        {
            string first = Regex.Match(t, @"^\w+").Value;

            if (!NotDecl.Contains(first) && (Modifiers.IsMatch(t) || DeclPattern.IsMatch(t)))
                return false;
        }

        // "get" / "set" accessors and "public int X" followed by a brace are handled by the next-line check above.
        if (Regex.IsMatch(t, @"^(get|set|init)$"))
            return false;

        return true;
    }

    private static List<string> LayoutCSharp(List<Line> lines, string unit, List<string> warnings)
    {
        List<string> output = new();
        List<Frame> stack = new();

        int parens = 0;          // open ( and [ inside the current block
        int pending = 0;         // headers waiting for a one-statement body
        bool continued = false;  // the previous line does not finish its statement
        bool lastClosedDo = false;
        StringBuilder stmt = new();
        string previousCode = "";
        string lastStmt = "";

        string NextCode(int from)
        {
            for (int k = from; k < lines.Count; k++)
            {
                if (lines[k].Raw)
                    return "";

                if (lines[k].Code.Length > 0)
                    return lines[k].Code;
            }

            return "";
        }

        for (int index = 0; index < lines.Count; index++)
        {
            Line line = lines[index];

            if (line.Raw)
            {
                output.Add("\u0001" + line.RawText);
                continue;
            }

            if (line.Preproc)
            {
                output.Add(line.Code);
                continue;
            }

            if (line.Code.Length == 0)
            {
                output.Add(line.Comment.Length == 0 ? "" : Indent(stack, parens, pending, false, unit) + Comment(line.Comment, CodeLanguage.CSharp));
                continue;
            }

            string code = line.Code;
            bool leadClose = code[0] == '}';
            bool label = IsLabel(code);
            bool inInit = stack.Any(f => f.Kind == Kind.Init);

            // ---- indentation
            int level = stack.Count - (leadClose ? 1 : 0);
            Frame? top = stack.Count > 0 ? stack[^1] : null;

            int extra = stack.Count(f => f.Kind == Kind.Switch && f.LabelSeen);

            if (top is { Kind: Kind.Switch } && (label || leadClose))
                extra -= top.LabelSeen ? 1 : 0;

            level += extra;

            if (code == "{")
                level += Math.Max(pending - 1, 0);
            else
                level += pending;

            bool startsHanging = Regex.IsMatch(code, @"^(\.|\?|:|&&|\|\||\+ |- |\* |/ |% |\| |& |\^ |=>|\?\?|(or|and|is|as|when|with)\b)") && !label;

            if (parens > 0 && code[0] is not (')' or ']'))
                level += 1;
            else if (startsHanging || (continued && parens == 0 && !leadClose))
                level += 1;

            // "foo(" ... ")" closer sits back at the statement's level
            if (code[0] is ')' or ']' && parens > 0)
                level += 0;

            // The end of a multi-line string must stay exactly where it is.
            output.Add((line.OpensLiteral ? "\u0001" : "") + (line.StartsInLiteral ? "" : Indent(level, unit)) + Restore(code, line.Lits) +
                       (line.Comment.Length > 0 ? " " + Comment(line.Comment, CodeLanguage.CSharp) : ""));

            // ---- track brackets
            bool openedBlock = false;
            string? resumeText = null;

            for (int c = 0; c < code.Length; c++)
            {
                char ch = code[c];

                if (ch is '(' or '[')
                {
                    parens++;
                }
                else if (ch is ')' or ']')
                {
                    parens = Math.Max(parens - 1, 0);
                }
                else if (ch == '{')
                {
                    string before = code[..c].TrimEnd();

                    // The header is the whole statement before the brace (it may span several lines).
                    string joined = (stmt.ToString() + " " + before).Trim();
                    string header = joined.Length > 0 ? joined : (lastStmt.Length > 0 ? lastStmt : previousCode);

                    Kind kind = ClassifyBrace(header);

                    stack.Add(new Frame { Kind = kind, SavedParens = parens, Header = header });
                    parens = 0;
                    openedBlock = true;
                }
                else if (ch == '}')
                {
                    if (stack.Count == 0)
                    {
                        warnings.Add("a } has no matching {");
                    }
                    else
                    {
                        Frame closed = stack[^1];
                        stack.RemoveAt(stack.Count - 1);
                        parens = closed.SavedParens;
                        lastClosedDo = closed.Kind == Kind.DoBlock;

                        // A block that was only part of a statement (a lambda, an initializer): the statement goes on.
                        if (closed.SavedParens > 0 || closed.Kind == Kind.Init || closed.Header.EndsWith("=>"))
                            resumeText = closed.Header;
                    }
                }
            }

            if (label && stack.Count > 0 && stack[^1].Kind == Kind.Switch)
                stack[^1].LabelSeen = true;

            // ---- statements, semicolons
            if (resumeText != null)
            {
                stmt.Clear();
                stmt.Append(resumeText);
            }

            stmt.Append(stmt.Length > 0 ? " " : "").Append(code);

            string text = stmt.ToString();
            bool statementDone = false;

            if (line.OpensLiteral)
            {
                // The statement carries on in the lines of the string (its last line closes it).
                continued = false;
                previousCode = code;
                continue;
            }

            if (parens == 0 && !openedBlock && stack.All(f => f.Kind != Kind.Init))
            {
                string next = NextCode(index + 1);

                if (NeedsSemicolon(text, next, lastClosedDo && !code.StartsWith('}'), false) && !text.TrimEnd().EndsWith(';'))
                {
                    int at = output.Count - 1;
                    string written = output[at];
                    string body = Restore(code, line.Lits);
                    int comment = line.Comment.Length > 0 ? written.Length - line.Comment.Length - 1 : written.Length;

                    output[at] = written[..comment] + ";" + written[comment..];
                    code += ";";
                }

                statementDone = true;
            }

            // A header without a brace waits for its body on the next line.
            bool endsOpen = code.EndsWith('{') || code.EndsWith('}') || code.EndsWith(';');
            bool isHeader = Header.IsMatch(code) && MatchParen(code, Header.Match(code).Length - 1) == code.Length ||
                            code is "else" or "do" or "try" or "finally";

            if (isHeader && !endsOpen)
                pending++;
            else if (code != "{" && !isHeader)
                pending = 0;

            if (code == "{")
                pending = 0;

            if (code.EndsWith('{') && code.Length > 1)
                pending = 0;

            bool operatorEnd = Regex.IsMatch(code, @"(=|\+|-|\*|/|&&|\|\||\?|:|\.|=>|\?\?|\b(is|and|or|not|as|when|with))$") && !label && !code.EndsWith("++") && !code.EndsWith("--");
            continued = parens == 0 && operatorEnd;

            // The statement text is kept while it is still going: after a lambda or an initializer closes, or
            // when a brace on the next line belongs to it ("new Foo(...)" then "{").
            bool keep = (resumeText != null && !code.EndsWith(';')) || (!endsOpen && NextCode(index + 1).StartsWith('{'));

            if (statementDone || endsOpen)
            {
                lastStmt = stmt.ToString();

                if (!keep)
                    stmt.Clear();
            }

            if (!label)
                previousCode = code;

            if (!code.StartsWith('}'))
                lastClosedDo = false;
        }

        if (stack.Count > 0)
            warnings.Add(stack.Count == 1 ? "1 { is never closed" : $"{stack.Count} {{ are never closed");

        if (parens > 0)
            warnings.Add("a ( or [ is never closed");

        return output;
    }

    private static string Indent(int level, string unit) =>
        level <= 0 ? "" : string.Concat(Enumerable.Repeat(unit, level));

    private static string Indent(List<Frame> stack, int parens, int pending, bool _, string unit) =>
        Indent(stack.Count + Math.Min(parens, 1) + pending, unit);

    // ---------------------------------------------------------------- Luau

    // "if x" -> "if x then", "for ..." -> "for ... do", when the keyword is missing.
    private static string LuauKeywords(string code)
    {
        if (code.Length == 0 || Depth(code) != 0)
            return code;

        char last = code[^1];

        if (last is ',' or '(' or '{' or '=' or '+' or '-' or '*' or '/' or '.' or '<' or '>' or '~')
            return code;

        if (Regex.IsMatch(code, @"\b(and|or|not)$"))
            return code;

        if (Regex.IsMatch(code, @"^(if|elseif)\b") && !Regex.IsMatch(code, @"\bthen\b"))
            return code + " then";

        if (Regex.IsMatch(code, @"^(for|while)\b") && !Regex.IsMatch(code, @"\bdo\b"))
            return code + " do";

        return code;
    }

    private static readonly Regex LuaToken = new(
        @"\b(function|if|do|repeat|end|until|elseif|else)\b|[\{\}\(\)\[\]]", RegexOptions.Compiled);

    private static List<string> LayoutLuau(List<Line> lines, string unit, List<string> warnings)
    {
        List<string> output = new();
        List<int> stack = new();       // the line each open block / bracket began on
        string previous = "";

        int Distinct() => stack.Distinct().Count();

        for (int index = 0; index < lines.Count; index++)
        {
            Line line = lines[index];

            if (line.Raw)
            {
                output.Add("\u0001" + line.RawText);
                continue;
            }

            if (line.Code.Length == 0)
            {
                output.Add(line.Comment.Length == 0
                    ? ""
                    : Indent(Distinct(), unit) + Comment(line.Comment, CodeLanguage.Luau));
                continue;
            }

            string code = LuauKeywords(line.Code);

            // Closers at the start of the line step back before it is written.
            MatchCollection tokens = LuaToken.Matches(code);
            int lead = 0;
            int simulated = stack.Count;
            int expected = 0;
            List<int> work = new(stack);

            foreach (Match m in tokens)
            {
                bool closer = m.Value is "end" or "until" or "else" or "elseif" or "}" or ")" or "]";

                if (!closer || code[expected..m.Index].Trim().Length > 0)
                    break;

                expected = m.Index + m.Length;

                if (work.Count > 0)
                    work.RemoveAt(work.Count - 1);

                lead++;
            }

            int level = work.Distinct().Count();

            bool hanging = Regex.IsMatch(code, @"^(\.\.|and\b|or\b|\+ |- |\* |/ |== |~= )") ||
                           Regex.IsMatch(previous, @"(\.\.|\band|\bor|\+|-|\*|/|==|~=|=)$") && Depth(previous) <= 0;

            if (hanging && !Regex.IsMatch(previous, @"(\bthen|\bdo|\belse|\brepeat|\bfunction\b.*\))$"))
                level++;

            output.Add((line.OpensLiteral ? "\u0001" : "") + (line.StartsInLiteral ? "" : Indent(level, unit)) + Restore(code, line.Lits) +
                       (line.Comment.Length > 0 ? " " + Comment(line.Comment, CodeLanguage.Luau) : ""));

            foreach (Match m in tokens)
            {
                switch (m.Value)
                {
                    case "function":
                    case "if":
                    case "do":
                    case "repeat":
                    case "{":
                    case "(":
                    case "[":
                        stack.Add(index);
                        break;

                    case "end":
                    case "until":
                    case "}":
                    case ")":
                    case "]":
                        if (stack.Count > 0)
                            stack.RemoveAt(stack.Count - 1);
                        else
                            warnings.Add(m.Value is "end" or "until" ? $"an extra '{m.Value}'" : $"a {m.Value} has no match");
                        break;

                    case "else":
                    case "elseif":
                        if (stack.Count > 0)
                            stack[^1] = index;
                        break;
                }
            }

            previous = code;
            _ = simulated;
            _ = lead;
        }

        int open = 0;

        foreach (int _ in stack)
            open++;

        if (open > 0)
            warnings.Add(open == 1 ? "1 block (or bracket) is never closed: an 'end' is missing" : $"{open} blocks (or brackets) are never closed: 'end' is missing");

        return output;
    }

    // ---------------------------------------------------------------- blank lines

    private static List<string> CollapseBlanks(List<string> lines, CodeLanguage lang)
    {
        List<string> result = new();

        foreach (string raw in lines)
        {
            // A line inside a multi-line string or comment is kept exactly as it was.
            if (raw.StartsWith('\u0001'))
            {
                result.Add(raw);
                continue;
            }

            string line = raw.TrimEnd();
            bool blank = line.Length == 0;

            if (blank && result.Count > 0 && result[^1].Length == 0)
                continue;

            // No blank line straight after "{" or before "}" (C#).
            if (lang == CodeLanguage.CSharp)
            {
                string trimmed = line.TrimStart();

                if (trimmed.StartsWith('}') && result.Count > 0 && result[^1].Length == 0)
                    result.RemoveAt(result.Count - 1);

                if (blank && result.Count > 0 && result[^1].TrimEnd().EndsWith('{'))
                    continue;
            }

            result.Add(line);
        }

        return result;
    }
}
