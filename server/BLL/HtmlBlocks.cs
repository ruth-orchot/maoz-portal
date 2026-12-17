using System.Text.RegularExpressions;
using HtmlAgilityPack;

namespace BLL;

public record HtmlRun(string Text, bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false, string? Color = null, string? Href = null);

/// <summary>פסקה אחת מתוך עורך הטקסט: רצפי טקסט, מספור אם היא פריט ברשימה, או תמונה.</summary>
public record HtmlBlock(List<HtmlRun> Runs, double Size, string? Marker, int Indent, byte[]? Image);

public static partial class HtmlBlocks
{
    [GeneratedRegex(@"ql-indent-(\d)")] private static partial Regex IndentRx();
    [GeneratedRegex(@"(?<![-\w])color:\s*(?:#(?<h>[0-9a-fA-F]{6})|rgba?\((?<r>\d+),\s*(?<g>\d+),\s*(?<b>\d+)[^)]*\))")] private static partial Regex ColorRx();

    public static List<HtmlBlock> Parse(string? html, string numberPrefix = "")
    {
        var blocks = new List<HtmlBlock>();
        if (string.IsNullOrWhiteSpace(html)) return blocks;
        var doc = new HtmlDocument();
        doc.LoadHtml(html);
        foreach (var node in doc.DocumentNode.ChildNodes) Block(node, blocks, numberPrefix, 0);
        return blocks;
    }

    private static void Block(HtmlNode n, List<HtmlBlock> to, string prefix, int depth)
    {
        if (n.NodeType == HtmlNodeType.Comment) return;
        if (n.Name is "ul" or "ol") { List(n, to, prefix, depth); return; }
        if (n.Name is "div" or "blockquote" && n.ChildNodes.Any(c => c.Name is "p" or "div" or "ul" or "ol"))
        {
            foreach (var c in n.ChildNodes) Block(c, to, prefix, depth);
            return;
        }
        var size = n.Name switch { "h1" => 18, "h2" => 16, "h3" => 14, "h4" => 13, _ => 12d };
        Paragraph(n, to, size, null, Indent(n), n.Name is "h1" or "h2" or "h3" or "h4" or "h5" or "h6");
    }

    private static void List(HtmlNode list, List<HtmlBlock> to, string prefix, int depth)
    {
        var counters = new int[12];
        foreach (var li in list.ChildNodes.Where(c => c.Name == "li"))
        {
            var level = Math.Min(depth + Indent(li), 10);
            counters[level]++;
            Array.Clear(counters, level + 1, counters.Length - level - 1);
            var number = string.Join(".", counters.Take(level + 1).Where(x => x > 0));
            var marker = list.Name == "ul" ? "•" : prefix == "" ? number + "." : $"{prefix}.{number}";
            Paragraph(li, to, 12, marker, level, false);
            foreach (var sub in li.ChildNodes.Where(c => c.Name is "ul" or "ol")) List(sub, to, marker.TrimEnd('.', '•'), level + 1);
        }
    }

    private static void Paragraph(HtmlNode n, List<HtmlBlock> to, double size, string? marker, int indent, bool bold)
    {
        var runs = new List<HtmlRun>();
        var images = new List<byte[]>();
        Inline(n, new HtmlRun("", Bold: bold), runs, images);
        if (marker != null || runs.Any(r => !string.IsNullOrWhiteSpace(r.Text))) to.Add(new(runs, size, marker, indent, null));
        to.AddRange(images.Select(i => new HtmlBlock([], size, null, indent, i)));
    }

    private static void Inline(HtmlNode n, HtmlRun s, List<HtmlRun> runs, List<byte[]> images)
    {
        if (n.NodeType == HtmlNodeType.Text)
        {
            var t = Regex.Replace(HtmlEntity.DeEntitize(n.InnerText), @"\s+", " ");
            if (t.Length > 0) runs.Add(s with { Text = t });
            return;
        }
        if (n.NodeType == HtmlNodeType.Comment || (n.Name is "ul" or "ol" && runs.Count > 0)) return;
        s = n.Name switch
        {
            "strong" or "b" => s with { Bold = true },
            "em" or "i" => s with { Italic = true },
            "u" => s with { Underline = true },
            "s" or "del" or "strike" => s with { Strike = true },
            "a" when Uri.TryCreate(n.GetAttributeValue("href", ""), UriKind.Absolute, out var u) && u.Scheme is "http" or "https" or "mailto"
                => s with { Href = n.GetAttributeValue("href", ""), Underline = true, Color = "#1565C0" },
            _ => s
        };
        if (n.Name == "br") { runs.Add(s with { Text = "\n" }); return; }
        if (n.Name == "img")
        {
            var src = n.GetAttributeValue("src", "");
            var comma = src.IndexOf(";base64,", StringComparison.Ordinal);
            if (src.StartsWith("data:image/") && comma > 0)
                try { images.Add(Convert.FromBase64String(src[(comma + 8)..])); } catch (FormatException) { }
            return;
        }
        var m = ColorRx().Match(n.GetAttributeValue("style", ""));
        if (m.Success)
            s = s with { Color = m.Groups["h"].Success ? "#" + m.Groups["h"].Value.ToUpperInvariant()
                : "#" + string.Concat(new[] { "r", "g", "b" }.Select(g => Math.Min(255, int.Parse(m.Groups[g].Value)).ToString("X2"))) };
        foreach (var c in n.ChildNodes) Inline(c, s, runs, images);
    }

    private static int Indent(HtmlNode n) => IndentRx().Match(n.GetAttributeValue("class", "")) is { Success: true } m ? int.Parse(m.Groups[1].Value) : 0;
}
