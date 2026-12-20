using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using Entity;
using QuestPDF.Drawing;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using A = DocumentFormat.OpenXml.Drawing;
using DW = DocumentFormat.OpenXml.Drawing.Wordprocessing;
using PIC = DocumentFormat.OpenXml.Drawing.Pictures;

namespace BLL;

/// <summary>מסמכי הנוהל על הבלאנק של מעוז: PDF ו־Word, וייצוא המעקב לאקסל.</summary>
public static class DocumentService
{
    private const string Purple = "#8C2DB5", Ink = "#2A1833";
    private static readonly string[] FooterLines = ["שירותי מעוז מוגשים בפריסה ארצית · זאב ז'בוטינסקי 61, פ\"ת", "לפניות: 03-3788888 · moked24@maoz-med.com"];
    private static readonly byte[] Logo = Asset("logo.png"), Icons = Asset("icons.png");
    private static readonly string LogoSvg = System.Text.Encoding.UTF8.GetString(Asset("logo.svg"));

    // הגופן מגיע עם המערכת, כי בשרת Linux אין גופנים עבריים. גופני המחשב כבויים כדי שהמסמך ייראה זהה בפיתוח ובשרת
    static DocumentService()
    {
        QuestPDF.Settings.License = LicenseType.Community;
        QuestPDF.Settings.UseEnvironmentFonts = false;
        QuestPDF.Settings.CheckIfAllTextGlyphsAreAvailable = false; // תו שחסר בגופן לא מונע את הפקת המסמך
        foreach (var style in new[] { "Regular", "Bold", "Italic", "BoldItalic" })
            FontManager.RegisterFont(new MemoryStream(Asset($"Rubik-{style}.ttf")));
    }

    private static byte[] Asset(string name)
    {
        using var s = typeof(DocumentService).Assembly.GetManifestResourceStream("BLL.Assets." + name)!;
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>מבנה המסמך, כמו בפורטל: כללי, מטרות, שיטה, נספחים.</summary>
    private static IEnumerable<(string Number, string Title, (string Number, string Title, string Html)[] Items)> Sections(Procedure p) =>
    [
        ("1", "כללי", [("1.1", "כללי", p.General), ("1.2", "הגדרות", p.Definitions), ("1.3", "הנוהל חל על", p.AppliesTo), ("1.4", "אחריות וסמכות", p.Responsibility)]),
        ("2", "מטרות", [("2.1", "מטרות הנוהל", p.Purpose)]),
        ("3", "שיטה", [("3.1", "תהליך העבודה", p.Process)])
    ];

    private static List<(string Name, string? Url)> Attachments(Procedure p, Func<ProcedureFile, string?>? url) =>
        p.Files.Where(f => f.Kind == FileKind.Attachment).Select(f => (f.FileName, url?.Invoke(f))).ToList();

    public static byte[] Pdf(Procedure p, string number, Func<ProcedureFile, string?>? fileUrl = null)
    {
        return QuestPDF.Fluent.Document.Create(c => c.Page(page =>
        {
            page.Size(PageSizes.A4);
            page.MarginHorizontal(50);
            page.MarginVertical(28);
            page.ContentFromRightToLeft();
            page.DefaultTextStyle(t => t.FontFamily("Rubik").FontSize(12).FontColor(Ink));
            page.Header().PaddingBottom(18).AlignCenter().Width(135).Svg(LogoSvg);
            page.Content().Column(col =>
            {
                col.Spacing(6);
                col.Item().Text(p.Name).FontSize(20).Bold().FontColor(Purple);
                col.Item().PaddingBottom(8).Text($"נוהל מספר {number}  |  אחראי נוהל: {p.Manager?.FullName}  |  בתוקף מ־{p.EffectiveDate:dd/MM/yyyy} עד {p.ExpirationDate:dd/MM/yyyy}");
                foreach (var s in Sections(p))
                {
                    col.Item().PaddingTop(10).Text($"{s.Number}. {s.Title}").FontSize(15).Bold().FontColor(Purple);
                    foreach (var i in s.Items)
                    {
                        col.Item().PaddingTop(4).Text($"{i.Number} {i.Title}").Bold();
                        foreach (var b in HtmlBlocks.Parse(i.Html, i.Number)) PdfBlock(col, b);
                    }
                }
                var files = Attachments(p, fileUrl);
                if (files.Count == 0) return;
                col.Item().PaddingTop(10).Text("4. נספחים").FontSize(15).Bold().FontColor(Purple);
                for (var n = 0; n < files.Count; n++)
                {
                    var (name, url) = files[n];
                    var label = $"4.{n + 1} ";
                    col.Item().Text(t =>
                    {
                        t.Span(label);
                        if (url == null) t.Span(name); else t.Hyperlink(name, url).FontColor(Purple).Underline();
                    });
                }
            });
            page.Footer().PaddingTop(14).Column(f =>
            {
                f.Item().AlignCenter().Width(330).Image(Icons);
                foreach (var l in FooterLines) f.Item().AlignCenter().Text(l).FontSize(9);
                f.Item().AlignCenter().Text(t => { t.DefaultTextStyle(x => x.FontSize(9)); t.Span("עמוד "); t.CurrentPageNumber(); t.Span(" מתוך "); t.TotalPages(); });
            });
        })).GeneratePdf();
    }

    private static void PdfBlock(ColumnDescriptor col, HtmlBlock b)
    {
        var item = col.Item().PaddingRight(12 + b.Indent * 16);
        if (b.Image != null)
        {
            try { item.MaxWidth(380).MaxHeight(380).Image(QuestPDF.Infrastructure.Image.FromBinaryData(b.Image)).FitArea(); }
            catch (Exception) { /* תמונה פגומה לא מונעת את הפקת המסמך */ }
            return;
        }
        void Body(TextDescriptor t)
        {
            foreach (var r in b.Runs)
            {
                var s = (r.Href != null ? t.Hyperlink(r.Text, r.Href) : t.Span(r.Text)).FontSize((float)b.Size);
                if (r.Bold) s.Bold();
                if (r.Italic) s.Italic();
                if (r.Underline) s.Underline();
                if (r.Strike) s.Strikethrough();
                if (r.Color != null) s.FontColor(r.Color);
            }
        }
        if (b.Marker == null) item.Text(Body);
        else item.Row(r => { r.ConstantItem(b.Marker == "•" ? 14 : 48).Text(b.Marker); r.RelativeItem().Text(Body); });
    }

    // ---------- Word ----------

    public static byte[] Word(Procedure p, string number, Func<ProcedureFile, string?>? fileUrl = null)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            var body = new Body();
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(body);
            body.Append(Para(WRun(p.Name, 20, true, Purple)));
            body.Append(Para(WRun($"נוהל מספר {number}  |  אחראי נוהל: {p.Manager?.FullName}  |  בתוקף מ־{p.EffectiveDate:dd/MM/yyyy} עד {p.ExpirationDate:dd/MM/yyyy}", 12)));
            foreach (var s in Sections(p))
            {
                body.Append(Para(WRun($"{s.Number}. {s.Title}", 15, true, Purple)));
                foreach (var i in s.Items)
                {
                    body.Append(Para(WRun($"{i.Number} {i.Title}", 12, true)));
                    foreach (var b in HtmlBlocks.Parse(i.Html, i.Number).Where(b => b.Image == null)) body.Append(WordBlock(main, b));
                }
            }
            var files = Attachments(p, fileUrl);
            if (files.Count > 0) body.Append(Para(WRun("4. נספחים", 15, true, Purple)));
            for (var n = 0; n < files.Count; n++)
            {
                var (name, url) = files[n];
                body.Append(Para(WRun($"4.{n + 1} ", 12), url == null ? WRun(name, 12)
                    : new DocumentFormat.OpenXml.Wordprocessing.Hyperlink(WRun(name, 12, color: Purple, underline: true)) { Id = main.AddHyperlinkRelationship(new Uri(url), true).Id }));
            }

            var head = main.AddNewPart<HeaderPart>();
            var logo = head.AddImagePart(ImagePartType.Png);
            logo.FeedData(new MemoryStream(Logo));
            head.Header = new Header(Center(Picture(head.GetIdOfPart(logo), 1, 135, 59)));
            var foot = main.AddNewPart<FooterPart>();
            var icons = foot.AddImagePart(ImagePartType.Png);
            icons.FeedData(new MemoryStream(Icons));
            foot.Footer = new Footer(new OpenXmlElement[] { Center(Picture(foot.GetIdOfPart(icons), 2, 330, 38)) }.Concat(FooterLines.Select(l => (OpenXmlElement)Center(WRun(l, 9)))));

            body.Append(new SectionProperties(
                new HeaderReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(head) },
                new FooterReference { Type = HeaderFooterValues.Default, Id = main.GetIdOfPart(foot) },
                new DocumentFormat.OpenXml.Wordprocessing.PageSize { Width = 11906U, Height = 16838U },
                new PageMargin { Top = 2000, Bottom = 2000, Left = 1000U, Right = 1000U, Header = 500U, Footer = 400U, Gutter = 0U },
                new BiDi()));
        }
        return ms.ToArray();
    }

    private static Paragraph WordBlock(MainDocumentPart main, HtmlBlock b)
    {
        var p = Para();
        p.ParagraphProperties!.Indentation = new Indentation { Left = (240 + b.Indent * 320).ToString() };
        if (b.Marker != null) p.Append(WRun(b.Marker + " ", b.Size));
        foreach (var r in b.Runs)
        {
            var run = WRun(r.Text, b.Size, r.Bold, r.Color, r.Italic, r.Underline, r.Strike);
            if (r.Href == null) p.Append(run);
            else p.Append(new DocumentFormat.OpenXml.Wordprocessing.Hyperlink(run) { Id = main.AddHyperlinkRelationship(new Uri(r.Href), true).Id });
        }
        return p;
    }

    private static Paragraph Para(params OpenXmlElement[] c) { var p = new Paragraph(new ParagraphProperties { BiDi = new BiDi(), SpacingBetweenLines = new SpacingBetweenLines { After = "100" } }); p.Append(c); return p; }
    private static Paragraph Center(OpenXmlElement c) { var p = Para(c); p.ParagraphProperties!.Justification = new Justification { Val = JustificationValues.Center }; return p; }

    private static Run WRun(string text, double size, bool bold = false, string? color = null, bool italic = false, bool underline = false, bool strike = false)
    {
        var half = ((int)(size * 2)).ToString();
        var props = new RunProperties { RunFonts = new RunFonts { Ascii = "Arial", HighAnsi = "Arial", ComplexScript = "Arial" } };
        if (bold) { props.Bold = new Bold(); props.BoldComplexScript = new BoldComplexScript(); }
        if (italic) { props.Italic = new Italic(); props.ItalicComplexScript = new ItalicComplexScript(); }
        if (strike) props.Strike = new Strike();
        props.Color = new DocumentFormat.OpenXml.Wordprocessing.Color { Val = (color ?? Ink).TrimStart('#') };
        props.FontSize = new FontSize { Val = half };
        props.FontSizeComplexScript = new FontSizeComplexScript { Val = half };
        if (underline) props.Underline = new Underline { Val = UnderlineValues.Single };
        props.RightToLeftText = new RightToLeftText();
        return text == "\n" ? new Run(props, new Break()) : new Run(props, new Text(text) { Space = SpaceProcessingModeValues.Preserve });
    }

    private static Run Picture(string relId, uint id, int widthPt, int heightPt)
    {
        long cx = widthPt * 12700L, cy = heightPt * 12700L;
        return new Run(new Drawing(new DW.Inline(
            new DW.Extent { Cx = cx, Cy = cy }, new DW.DocProperties { Id = id, Name = "image" + id },
            new A.Graphic(new A.GraphicData(new PIC.Picture(
                new PIC.NonVisualPictureProperties(new PIC.NonVisualDrawingProperties { Id = id, Name = "image" + id }, new PIC.NonVisualPictureDrawingProperties()),
                new PIC.BlipFill(new A.Blip { Embed = relId }, new A.Stretch(new A.FillRectangle())),
                new PIC.ShapeProperties(new A.Transform2D(new A.Offset { X = 0, Y = 0 }, new A.Extents { Cx = cx, Cy = cy }), new A.PresetGeometry(new A.AdjustValueList()) { Preset = A.ShapeTypeValues.Rectangle })))
            { Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture" }))));
    }

    // ---------- אקסל ----------

    public static string StatusText(AssignmentStatus s) => s switch
    {
        AssignmentStatus.Passed => "עבר", AssignmentStatus.Failed => "לא עבר, לומד מחדש", AssignmentStatus.Superseded => "לא הושלם, הוחלף במחזור חדש", _ => "טרם הושלם"
    };

    public static byte[] TrackingXlsx(List<TrackingRow> rows)
    {
        using var wb = new XLWorkbook();
        var s = wb.AddWorksheet("מעקב");
        s.RightToLeft = true;
        string[] heads = ["עובד", "מייל", "סיווג", "מחזור", "נשלח", "מצב", "תשובות נכונות", "מספר שאלות", "ציון", "ניסיונות", "הושלם", "תזכורות"];
        for (var c = 0; c < heads.Length; c++) s.Cell(1, c + 1).Value = heads[c];
        s.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            XLCellValue[] v = [r.FullName, r.Email, r.Classification, r.Cycle == 0 ? "" : r.Cycle, r.SentAt, StatusText(r.Status), r.CorrectAnswers, r.TotalQuestions,
                r.CorrectAnswers is int k ? Rules.Percent(k, r.TotalQuestions ?? 0) : Blank.Value, r.Attempts, r.CompletedAt, r.ReminderCount];
            for (var c = 0; c < v.Length; c++) s.Cell(i + 2, c + 1).Value = v[c];
        }
        s.Column(5).Style.DateFormat.Format = s.Column(11).Style.DateFormat.Format = "dd/MM/yyyy";
        s.Columns().AdjustToContents(10.0, 40.0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
