using System.Text;
using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace BLL;

/// <summary>
/// מבנה משותף ל־PDF ול־Word של נוהל: פירוק תוכן העורך לשורות ממוספרות (6.1, 6.1.1 ...),
/// הזחה לכל רמה, וכתובת לחיצה לנספח. כך המספור וההזחה זהים בשני הקבצים.
/// </summary>
public static class ProcedureExportHelper
{
    private static readonly HashSet<string> BlockTags = ["p", "h1", "h2", "h3", "h4", "h5", "h6", "blockquote", "pre", "table"];
    private static readonly HashSet<string> ContainerTags = ["div", "section", "article", "main", "header", "footer", "nav", "aside"];

    public record NumberedLine(string Number, string Html)
    {
        /// <summary>0 לשורה ראשית (6.1), 1 לתת־סעיף (6.1.1) וכן הלאה.</summary>
        public int Level => Number.Count(c => c == '.') - 1;
    }

    // פריסה בנקודות (1/72 אינץ')
    public const float BaseIndent = 20;
    public const float IndentStep = 20;
    public static float IndentFor(int level) => BaseIndent + level * IndentStep;

    /// <summary>רוחב המספר (למשל "6.2.1.") בגופן 12, עם רווח עד הטקסט.</summary>
    public static float NumberWidth(string number) => Math.Max(40, number.Length * 6.5f + 8);

    /// <summary>רוחב עמודת המספר לכל רמה, לפי המספר הארוך ביותר בה, כדי ששורות באותה רמה יתחילו באותו קו.</summary>
    public static Dictionary<int, float> NumberWidthsByLevel(IEnumerable<NumberedLine> lines) =>
        lines.GroupBy(l => l.Level).ToDictionary(g => g.Key, g => g.Max(l => NumberWidth(l.Number + ".")));

    /// <summary>
    /// כתובת מלאה לנספח, או null כשאין (אז הנספח מוצג כטקסט בלי קישור).
    /// כתובת מלאה מוחזרת כמו שהיא; ערך יחסי מצורף ל־baseUrl, וכל חלק בנתיב מקודד כדי שעברית ורווחים יעבדו.
    /// </summary>
    public static string? GetAppendixUrl(string? url, string? baseUrl = null)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        url = url.Trim();
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return Uri.TryCreate(url, UriKind.Absolute, out _) ? url : null;
        if (string.IsNullOrWhiteSpace(baseUrl)) return null;

        var segments = url.TrimStart('/').Split('/').Select(s => Uri.EscapeDataString(Uri.UnescapeDataString(s)));
        var full = baseUrl.TrimEnd('/') + "/" + string.Join("/", segments);
        return Uri.TryCreate(full, UriKind.Absolute, out _) ? full : null;
    }

    /// <summary>
    /// מפרק HTML של העורך לשורות: פסקה, ירידת שורה בתוך פסקה, או פריט ברשימה. כל שורה מקבלת מספר לפי הסעיף,
    /// ושורה מוזחת (ql-indent-N) מקבלת תת־מספר. שורות ריקות מושמטות. מספרי הרשימה עצמה לא נשמרים.
    /// </summary>
    public static List<NumberedLine> SplitToNumberedLines(string? html, string prefix)
    {
        var lines = new List<NumberedLine>();
        if (string.IsNullOrWhiteSpace(html)) return lines;

        var doc = new HtmlDocument();
        doc.LoadHtml(html);

        var counters = new List<int>();
        var inline = new StringBuilder();

        void AddLine(string lineHtml, int level)
        {
            level = Math.Min(level, counters.Count); // אין תת־מספר בלי שורת אב
            if (level == counters.Count) counters.Add(0);
            else counters.RemoveRange(level + 1, counters.Count - level - 1);
            counters[level]++;
            lines.Add(new NumberedLine($"{prefix}.{string.Join(".", counters)}", lineHtml));
        }

        void FlushInline()
        {
            var content = inline.ToString();
            inline.Clear();
            if (HasText(content)) AddLine($"<p>{content}</p>", 0);
        }

        void AddList(HtmlNode list, int baseLevel)
        {
            foreach (var child in list.ChildNodes)
            {
                if (IsList(child)) { AddList(child, baseLevel + 1); continue; }
                if (child.Name != "li") continue;

                var level = baseLevel + GetQuillIndent(child);
                var content = string.Concat(child.ChildNodes.Where(n => !IsList(n)).Select(n => n.OuterHtml));

                if (child.ChildNodes.Any(n => BlockTags.Contains(n.Name) || ContainerTags.Contains(n.Name)))
                {
                    if (HasText(content)) AddLine(content, level);
                }
                else
                    foreach (var segment in SplitOnBreaks(child.ChildNodes.Where(n => !IsList(n))))
                        AddLine($"<p>{segment}</p>", level);

                foreach (var nested in child.ChildNodes.Where(IsList))
                    AddList(nested, level + 1);
            }
        }

        void Walk(HtmlNodeCollection nodes)
        {
            foreach (var node in nodes)
            {
                if (node.NodeType == HtmlNodeType.Comment) continue;

                if (IsList(node)) { FlushInline(); AddList(node, 0); }
                else if (node.Name is "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                {
                    FlushInline();
                    foreach (var segment in SplitOnBreaks(node.ChildNodes))
                        AddLine($"<{node.Name}{Attributes(node)}>{segment}</{node.Name}>", GetQuillIndent(node));
                }
                else if (BlockTags.Contains(node.Name))
                {
                    FlushInline();
                    if (HasText(node.OuterHtml)) AddLine(node.OuterHtml, GetQuillIndent(node));
                }
                else if (ContainerTags.Contains(node.Name))
                {
                    FlushInline();
                    Walk(node.ChildNodes);
                    FlushInline();
                }
                else if (node.Name is "br" or "hr") FlushInline();
                else inline.Append(node.OuterHtml);
            }
        }

        Walk(doc.DocumentNode.ChildNodes);
        FlushInline();
        return lines;
    }

    private static IEnumerable<string> SplitOnBreaks(IEnumerable<HtmlNode> nodes)
    {
        var current = new StringBuilder();
        foreach (var node in nodes)
        {
            if (node.Name == "br")
            {
                if (HasText(current.ToString())) yield return current.ToString();
                current.Clear();
            }
            else current.Append(node.OuterHtml);
        }
        if (HasText(current.ToString())) yield return current.ToString();
    }

    private static string Attributes(HtmlNode node) =>
        string.Concat(node.Attributes.Select(a => $" {a.Name}=\"{HtmlEntity.Entitize(a.Value)}\""));

    private static bool IsList(HtmlNode node) => node.Name is "ol" or "ul";

    private static int GetQuillIndent(HtmlNode node)
    {
        var match = Regex.Match(node.GetAttributeValue("class", ""), @"ql-indent-(\d+)");
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    /// <summary>יש בשורה טקסט גלוי או תמונה שהודבקה בעורך.</summary>
    public static bool HasText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return false;
        if (html.Contains("<img", StringComparison.OrdinalIgnoreCase)) return true;
        var text = HtmlEntity.DeEntitize(Regex.Replace(html, "<[^>]+>", "")) ?? "";
        return text.Any(c => !char.IsWhiteSpace(c) && c != '\u200B' && c != '\uFEFF');
    }
}
