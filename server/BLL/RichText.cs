using Ganss.Xss;

namespace BLL;

/// <summary>מנקה את הטקסט מעורך הנהלים לפני שמירה: נשאר רק עיצוב, בלי סקריפטים ובלי תוכן ממקורות חיצוניים.</summary>
public static class RichText
{
    private static readonly HtmlSanitizer Sanitizer = Create();

    public static string Clean(string? html) => string.IsNullOrWhiteSpace(html) ? "" : Sanitizer.Sanitize(html);

    private static HtmlSanitizer Create()
    {
        var s = new HtmlSanitizer(new HtmlSanitizerOptions
        {
            AllowedTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
                { "p", "br", "h1", "h2", "h3", "h4", "strong", "b", "em", "i", "u", "s", "ol", "ul", "li", "a", "img", "span", "blockquote" },
            AllowedAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "href", "src", "class", "style", "target", "rel" },
            AllowedCssProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "color", "background-color", "text-align" },
            AllowedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "http", "https", "mailto", "data" },
            UriAttributes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "href", "src" }
        });
        // data מותר רק לתמונות שהודבקו בעורך, ותמונות מותרות רק כך
        s.FilterUrl += (_, e) =>
        {
            var isData = e.OriginalUrl.TrimStart().StartsWith("data:", StringComparison.OrdinalIgnoreCase);
            var isImage = e.Tag.TagName.Equals("img", StringComparison.OrdinalIgnoreCase);
            var isPicture = new[] { "png", "jpeg", "gif", "webp", "bmp" }.Any(t => e.OriginalUrl.StartsWith($"data:image/{t};base64,", StringComparison.OrdinalIgnoreCase));
            if (isData != isImage || (isImage && !isPicture)) e.SanitizedUrl = null;
        };
        return s;
    }
}
