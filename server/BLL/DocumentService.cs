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

    /// <summary>שבעה סעיפים קבועים, תמיד באותו סדר ובאותו מספור. סעיפים 1 עד 6 מופיעים גם כשהם ריקים; 7 (נספחים) רק כשיש.</summary>
    private static (string Number, string Title, string Html)[] Sections(Procedure p) =>
    [
        ("1", "כללי", p.General),
        ("2", "מטרות", p.Purpose),
        ("3", "הגדרות", p.Definitions),
        ("4", "אחריות וסמכות", p.Responsibility),
        ("5", "הנוהל חל על", p.AppliesTo),
        ("6", "שיטה", p.Process)
    ];
    private const string AttachmentsNumber = "7", AttachmentsTitle = "נספחים", LinkBlue = "#1565C0";

    /// <summary>סעיף הנספחים: סרטון ההדרכה (אם יש) ראשון, ואחריו הקבצים המצורפים לפי סדר ההעלאה.</summary>
    private static List<(string Name, string? Url)> Attachments(Procedure p, Func<ProcedureFile, string?>? url) =>
        p.Files.Where(f => f.Kind is FileKind.Video or FileKind.Attachment).OrderBy(f => f.Kind == FileKind.Video ? 0 : 1).ThenBy(f => f.Id)
            .Select(f => (f.Kind == FileKind.Video ? "סרטון הדרכה: " + f.FileName : f.FileName, ProcedureExportHelper.GetAppendixUrl(url?.Invoke(f)))).ToList();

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
                foreach (var (num, title, html) in Sections(p))
                {
                    var lines = ProcedureExportHelper.SplitToNumberedLines(html, num);
                    var widths = ProcedureExportHelper.NumberWidthsByLevel(lines);
                    void Line(ColumnDescriptor to, ProcedureExportHelper.NumberedLine line) =>
                        PdfNumberedRow(to, line.Number + ".", line.Level, widths[line.Level],
                            cell => cell.Column(c => { foreach (var block in HtmlBlocks.Parse(line.Html)) PdfBlock(c.Item(), block); }));
                    // הכותרת והשורה הראשונה יחד, כדי שהכותרת לא תישאר לבד בתחתית העמוד
                    col.Item().ShowEntire().Column(head => { head.Spacing(6); PdfSectionHeader(head, num, title); foreach (var line in lines.Take(1)) Line(head, line); });
                    foreach (var line in lines.Skip(1)) Line(col, line);
                }
                var files = Attachments(p, fileUrl);
                if (files.Count == 0) return;
                var width = ProcedureExportHelper.NumberWidth($"{AttachmentsNumber}.{files.Count}.");
                void File(ColumnDescriptor to, int n)
                {
                    var (name, url) = files[n];
                    PdfNumberedRow(to, $"{AttachmentsNumber}.{n + 1}.", 0, width, cell => cell.Text(t =>
                    {
                        if (url == null) t.Span(name); else t.Hyperlink(name, url).FontColor(LinkBlue).Underline();
                    }));
                }
                col.Item().ShowEntire().Column(head => { head.Spacing(6); PdfSectionHeader(head, AttachmentsNumber, AttachmentsTitle); File(head, 0); });
                for (var n = 1; n < files.Count; n++) File(col, n);
            });
            page.Footer().PaddingTop(14).Column(f =>
            {
                f.Item().AlignCenter().Width(330).Image(Icons);
                foreach (var l in FooterLines) f.Item().AlignCenter().Text(l).FontSize(9);
                f.Item().AlignCenter().Text(t => { t.DefaultTextStyle(x => x.FontSize(9)); t.Span("עמוד "); t.CurrentPageNumber(); t.Span(" מתוך "); t.TotalPages(); });
            });
        })).GeneratePdf();
    }

    /// <summary>כותרת סעיף: המספר בעמודה הימנית (בעמוד RTL העמודה הראשונה היא הימנית), והכותרת לידו.</summary>
    private static void PdfSectionHeader(ColumnDescriptor col, string number, string title) =>
        col.Item().PaddingTop(10).Table(t =>
        {
            t.ColumnsDefinition(c => { c.ConstantColumn(SectionNumberWidth); c.RelativeColumn(); });
            t.Cell().Text(number + ".").FontSize(15).Bold().FontColor(Purple);
            t.Cell().Text(title).FontSize(15).Bold().FontColor(Purple);
        });

    private const float SectionNumberWidth = 50;

    /// <summary>
    /// שורה ממוספרת: מספר וטקסט בשתי עמודות נפרדות, כדי שהנקודה של המספר לא תתערבב בטקסט העברי,
    /// ושורה שנשברת תמשיך מתחת לטקסט ולא מתחת למספר. כל רמה מוזחת פנימה.
    /// </summary>
    private static void PdfNumberedRow(ColumnDescriptor col, string number, int level, float numberWidth, Action<IContainer> content) =>
        col.Item().PaddingRight(ProcedureExportHelper.IndentFor(level)).Table(t =>
        {
            t.ColumnsDefinition(c => { c.ConstantColumn(numberWidth); c.RelativeColumn(); });
            t.Cell().Text(number).FontSize(12);
            content(t.Cell());
        });

    /// <summary>שורה אחת מהעורך, עם העיצוב שלה. המספור וההזחה נקבעים בשורה הממוספרת שמכילה אותה.</summary>
    private static void PdfBlock(IContainer item, HtmlBlock b)
    {
        if (b.Image != null)
        {
            try { item.MaxWidth(380).MaxHeight(380).Image(QuestPDF.Infrastructure.Image.FromBinaryData(b.Image)).FitArea(); }
            catch (Exception) { /* תמונה פגומה לא מונעת את הפקת המסמך */ }
            return;
        }
        item.Text(t =>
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
        });
    }

    // ---------- Word ----------

    public static byte[] Word(Procedure p, string number, Func<ProcedureFile, string?>? fileUrl = null)
    {
        using var ms = new MemoryStream();
        using (var doc = WordprocessingDocument.Create(ms, WordprocessingDocumentType.Document))
        {
            var main = doc.AddMainDocumentPart();
            EmbedRubik(main);
            var body = new Body();
            uint pictures = 10; // מזהי ציור ייחודיים; 1 ו־2 שמורים ללוגו ולסמלים
            main.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(body);
            body.Append(Para(WRun(p.Name, 20, true, Purple)));
            body.Append(Para(WRun($"נוהל מספר {number}  |  אחראי נוהל: {p.Manager?.FullName}  |  בתוקף מ־{p.EffectiveDate:dd/MM/yyyy} עד {p.ExpirationDate:dd/MM/yyyy}", 12)));
            foreach (var (num, title, html) in Sections(p))
            {
                body.Append(WordSectionHeader(num, title));
                var lines = ProcedureExportHelper.SplitToNumberedLines(html, num);
                var widths = ProcedureExportHelper.NumberWidthsByLevel(lines);
                foreach (var line in lines)
                {
                    var paragraphs = HtmlBlocks.Parse(line.Html)
                        .Select(b => b.Image != null ? WordImage(main, b, ++pictures) : WordBlock(main, b))
                        .OfType<Paragraph>().ToList();
                    WordNumbered(body, line.Number + ".", line.Level, widths[line.Level], paragraphs);
                }
                body.Append(Para()); // רווח אחרי הסעיף
            }
            var files = Attachments(p, fileUrl);
            if (files.Count > 0)
            {
                body.Append(WordSectionHeader(AttachmentsNumber, AttachmentsTitle));
                var width = ProcedureExportHelper.NumberWidth($"{AttachmentsNumber}.{files.Count}.");
                for (var n = 0; n < files.Count; n++)
                {
                    var (name, url) = files[n];
                    OpenXmlElement link = url == null ? WRun(name, 12)
                        : new DocumentFormat.OpenXml.Wordprocessing.Hyperlink(WRun(name, 12, color: LinkBlue, underline: true)) { Id = main.AddHyperlinkRelationship(new Uri(url), true).Id };
                    WordNumbered(body, $"{AttachmentsNumber}.{n + 1}.", 0, width, [Para(link)]);
                }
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

    /// <summary>כותרת סעיף: המספר, טאב והכותרת, בהזחה תלויה כדי שהכותרות יתחילו באותו קו.</summary>
    private static Paragraph WordSectionHeader(string number, string title)
    {
        var width = (int)(SectionNumberWidth * 20); // נקודות ל־twips. בפסקת RTL, Left של Word הוא צד ההתחלה (הימני)
        var p = Para(WRun(number + ".", 15, true, Purple), new Run(new TabChar()), WRun(title, 15, true, Purple));
        p.ParagraphProperties!.SpacingBetweenLines = new SpacingBetweenLines { Before = "200", After = "100" };
        p.ParagraphProperties.Indentation = new Indentation { Left = width.ToString(), Hanging = width.ToString() };
        p.ParagraphProperties.KeepNext = new KeepNext(); // כותרת לא נשארת לבד בתחתית העמוד
        return p;
    }

    /// <summary>
    /// שורה ממוספרת: פסקה RTL שמתחילה במספר ואחריו טאב, עם הזחה תלויה, כך ששורה שנשברת ממשיכה מתחת לטקסט.
    /// אם בשורה כמה פסקאות (למשל טקסט ותמונה), רק הראשונה מקבלת מספר, והשאר באותה הזחה.
    /// </summary>
    private static void WordNumbered(Body body, string number, int level, float numberWidth, List<Paragraph> paragraphs)
    {
        if (paragraphs.Count == 0) paragraphs.Add(Para());
        var hanging = (int)(numberWidth * 20);
        var start = (int)(ProcedureExportHelper.IndentFor(level) * 20) + hanging;
        for (var i = 0; i < paragraphs.Count; i++)
        {
            var p = paragraphs[i];
            p.ParagraphProperties!.Indentation = i == 0
                ? new Indentation { Left = start.ToString(), Hanging = hanging.ToString() }
                : new Indentation { Left = start.ToString() };
            if (i == 0)
            {
                p.InsertAfter(new Run(new TabChar()), p.ParagraphProperties);
                p.InsertAfter(WRun(number, 12), p.ParagraphProperties); // המספר לפני הטאב
            }
            body.Append(p);
        }
    }

    private static Paragraph WordBlock(MainDocumentPart main, HtmlBlock b)
    {
        var p = Para();
        foreach (var r in b.Runs)
        {
            var run = WRun(r.Text, b.Size, r.Bold, r.Color, r.Italic, r.Underline, r.Strike);
            if (r.Href == null) p.Append(run);
            else p.Append(new DocumentFormat.OpenXml.Wordprocessing.Hyperlink(run) { Id = main.AddHyperlinkRelationship(new Uri(r.Href), true).Id });
        }
        return p;
    }

    /// <summary>תמונה שהודבקה בעורך. WebP הופך ל־PNG כי Word לא מציג אותו; תמונה פגומה מושמטת ולא מונעת את הפקת המסמך.</summary>
    private static Paragraph? WordImage(MainDocumentPart main, HtmlBlock b, uint id)
    {
        try
        {
            var data = b.Image!;
            var (w, h) = PixelSize(data) ?? throw new InvalidDataException();
            var type = data[0] switch { 0x89 => ImagePartType.Png, 0xFF => ImagePartType.Jpeg, (byte)'G' => ImagePartType.Gif, (byte)'B' => ImagePartType.Bmp, _ => ImagePartType.Png };
            if (data[0] == (byte)'R') data = ToPng(data, w, h);
            // כמו ב־PDF: עד 380 נקודות לכל כיוון, בלי לעוות
            double pt = 0.75, scale = Math.Min(1, 380 / Math.Max(w * pt, h * pt));
            var part = main.AddImagePart(type);
            part.FeedData(new MemoryStream(data));
            return Para(Picture(main.GetIdOfPart(part), id, Math.Max(1, (int)(w * pt * scale)), Math.Max(1, (int)(h * pt * scale))));
        }
        catch (Exception) { return null; }
    }

    private static byte[] ToPng(byte[] data, int w, int h) =>
        QuestPDF.Fluent.Document.Create(c => c.Page(p => { p.Size(w, h, Unit.Point); p.Margin(0); p.Content().Image(data).FitArea(); }))
            .GenerateImages(new ImageGenerationSettings { ImageFormat = ImageFormat.Png, RasterDpi = 72 }).First();

    /// <summary>רוחב וגובה בפיקסלים מתוך כותרת הקובץ: PNG, JPEG, GIF, BMP ו־WebP.</summary>
    public static (int W, int H)? PixelSize(byte[] d)
    {
        int Be16(int i) => d[i] << 8 | d[i + 1];
        int Le16(int i) => d[i] | d[i + 1] << 8;
        int Le24(int i) => d[i] | d[i + 1] << 8 | d[i + 2] << 16;
        if (d.Length < 30) return null;
        if (d[0] == 0x89 && d[1] == 'P') return (Be16(16) << 16 | Be16(18), Be16(20) << 16 | Be16(22));
        if (d[0] == 'G' && d[1] == 'I') return (Le16(6), Le16(8));
        if (d[0] == 'B' && d[1] == 'M') return (BitConverter.ToInt32(d, 18), Math.Abs(BitConverter.ToInt32(d, 22)));
        if (d[0] == 'R' && d[8] == 'W')
            return (char)d[15] switch
            {
                ' ' => (Le16(26) & 0x3FFF, Le16(28) & 0x3FFF),
                'L' => (1 + ((d[22] & 0x3F) << 8 | d[21]), 1 + ((d[24] & 0xF) << 10 | d[23] << 2 | (d[22] & 0xC0) >> 6)),
                'X' => (1 + Le24(24), 1 + Le24(27)),
                _ => null
            };
        if (d[0] == 0xFF && d[1] == 0xD8)
            for (var i = 2; i + 9 < d.Length;)
            {
                if (d[i] != 0xFF) { i++; continue; }
                var m = d[i + 1];
                if (m is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC) return (Be16(i + 7), Be16(i + 5));
                if (m is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7) or 0xFF) { i += m == 0xFF ? 1 : 2; continue; }
                i += 2 + Be16(i + 2);
            }
        return null;
    }

    /// <summary>
    /// מטמיע את Rubik בקובץ (הרישיון OFL מתיר זאת), כדי שהמסמך ייראה כמו ה־PDF גם במחשב שאין בו את הגופן.
    /// לפי התקן, 32 הבתים הראשונים של כל גופן מוצפנים ב־XOR עם מפתח ה־GUID שלו.
    /// </summary>
    private static void EmbedRubik(MainDocumentPart main)
    {
        var table = main.AddNewPart<FontTablePart>();
        string Embed(string style)
        {
            var key = Guid.NewGuid().ToString("N").ToUpperInvariant();
            var k = Convert.FromHexString(key);
            var font = Asset($"Rubik-{style}.ttf");
            for (var i = 0; i < 32; i++) font[i] ^= k[15 - i % 16];
            var part = table.AddFontPart(FontPartType.FontOdttf);
            part.FeedData(new MemoryStream(font));
            return table.GetIdOfPart(part) + "|" + Guid.ParseExact(key, "N").ToString("B").ToUpperInvariant();
        }
        string[] r = Embed("Regular").Split('|'), b = Embed("Bold").Split('|'), i = Embed("Italic").Split('|'), bi = Embed("BoldItalic").Split('|');
        table.Fonts = new DocumentFormat.OpenXml.Wordprocessing.Fonts(new DocumentFormat.OpenXml.Wordprocessing.Font(
            new FontCharSet { Val = "00" }, new FontFamily { Val = FontFamilyValues.Auto }, new Pitch { Val = FontPitchValues.Variable },
            new EmbedRegularFont { Id = r[0], FontKey = r[1] }, new EmbedBoldFont { Id = b[0], FontKey = b[1] },
            new EmbedItalicFont { Id = i[0], FontKey = i[1] }, new EmbedBoldItalicFont { Id = bi[0], FontKey = bi[1] })
        { Name = "Rubik" });
        main.AddNewPart<DocumentSettingsPart>().Settings = new Settings(new EmbedTrueTypeFonts(), new SaveSubsetFonts());
        main.AddNewPart<StyleDefinitionsPart>().Styles = new Styles(new DocDefaults(new RunPropertiesDefault(new RunPropertiesBaseStyle(
            new RunFonts { Ascii = "Rubik", HighAnsi = "Rubik", ComplexScript = "Rubik" }))));
    }

    private static Paragraph Para(params OpenXmlElement[] c) { var p = new Paragraph(new ParagraphProperties { BiDi = new BiDi(), SpacingBetweenLines = new SpacingBetweenLines { After = "100" } }); p.Append(c); return p; }
    private static Paragraph Center(OpenXmlElement c) { var p = Para(c); p.ParagraphProperties!.Justification = new Justification { Val = JustificationValues.Center }; return p; }

    private static Run WRun(string text, double size, bool bold = false, string? color = null, bool italic = false, bool underline = false, bool strike = false)
    {
        var half = ((int)(size * 2)).ToString();
        var props = new RunProperties { RunFonts = new RunFonts { Ascii = "Rubik", HighAnsi = "Rubik", ComplexScript = "Rubik" } };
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
        string[] heads = ["עובד", "מייל", "מחלקה", "סבב", "נשלח", "מצב", "תשובות נכונות", "מספר שאלות", "ציון", "ניסיונות", "הושלם", "ייפתח לחידוש", "תזכורות", "תזכורת אחרונה", "המייל לא נמסר"];
        for (var c = 0; c < heads.Length; c++) s.Cell(1, c + 1).Value = heads[c];
        s.Row(1).Style.Font.Bold = true;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = rows[i];
            XLCellValue[] v = [r.FullName, r.Email, r.Department, r.Cycle == 0 ? "" : r.Cycle, r.SentAt, r.Status == AssignmentStatus.Passed && r.CorrectAnswers == null ? "הקריאה אושרה" : StatusText(r.Status), r.CorrectAnswers, r.TotalQuestions,
                r.CorrectAnswers is int k ? Rules.Percent(k, r.TotalQuestions ?? 0) : Blank.Value, r.Attempts, r.CompletedAt,
                r.RenewalDate is { } d ? d.ToDateTime(TimeOnly.MinValue) : Blank.Value, r.ReminderCount, r.LastReminderAt, r.MailFailed ? "כן" : ""];
            for (var c = 0; c < v.Length; c++) s.Cell(i + 2, c + 1).Value = v[c];
        }
        foreach (var c in new[] { 5, 11, 12, 14 }) s.Column(c).Style.DateFormat.Format = "dd/MM/yyyy";
        s.Columns().AdjustToContents(10.0, 40.0);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }
}
