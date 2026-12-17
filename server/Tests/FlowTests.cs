using BLL;
using ClosedXML.Excel;
using DAL;
using Entity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Tests;

public class FakeClock : Clock { public DateTime Value = new(2026, 12, 16, 9, 0, 0); public override DateTime Now => Value; }

public class FlowTests : IDisposable
{
    private readonly SqliteConnection conn = new("DataSource=:memory:");
    private readonly MaozDbContext db;
    private readonly FakeClock clock = new();
    private readonly DispatchService dispatch;
    private readonly TrainingService training;
    private readonly ProcedureService procedures;
    private readonly UserService users;
    private readonly AuthService auth;
    private readonly string folder = Path.Combine(Path.GetTempPath(), "maoz-" + Guid.NewGuid().ToString("N"));
    private readonly Classification office = new() { Name = "מטה" }, hospice = new() { Name = "הוספיס" };
    private readonly User admin;
    private CurrentUser Admin => new(admin.Id, UserRole.Admin);

    public FlowTests()
    {
        conn.Open();
        db = new(new DbContextOptionsBuilder<MaozDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var mail = new MailQueue(db, clock, Options.Create(new AppOptions()));
        dispatch = new(db, clock, mail, NullLogger<DispatchService>.Instance);
        training = new(db, clock);
        auth = new(db, clock, mail);
        users = new(db, clock, auth, dispatch);
        procedures = new(db, clock, new LocalStorage(Options.Create(new StorageOptions { Folder = folder })));
        admin = new() { FullName = "מנהלת", Email = "a@x.co", Classification = office, Role = UserRole.Admin };
        db.AddRange(admin, hospice, new Topic { Name = "כללי", Code = "07", Level = 1 });
        db.SaveChanges();
    }

    public void Dispose() { conn.Dispose(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private User Employee(string name, Classification c, bool isNew = false)
    {
        var u = new User { FullName = name, Email = name + "@x.co", Classification = c, IsNewEmployee = isNew };
        db.Add(u); db.SaveChanges();
        return u;
    }

    private ProcedureInput Input(ProcedureType type = ProcedureType.Annual, int questions = 5, int month = 2, bool auto = true, bool future = false, params int[] audience) =>
        new("נוהל", db.Topics.First().Id, null, null, admin.Id, new(2026, 1, 1), new(2030, 1, 1), "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>",
            type, month, 1, auto, future, [.. audience],
            [.. Enumerable.Range(1, questions).Select(n => new QuestionDto("שאלה " + n, [new("נכון", true), new("לא", false)]))]);

    private Task<int> Add(ProcedureInput i) => procedures.SaveAsync(null, i, Admin);

    private async Task<QuizResult> Answer(Assignment a, int correct)
    {
        await training.LearnedAsync(a.Id, a.UserId);
        var qs = await db.Questions.Include(q => q.Options).Where(q => q.ProcedureId == a.ProcedureId).OrderBy(q => q.Order).ToListAsync();
        return await training.SubmitAsync(a.Id, a.UserId, qs.Select((q, n) => new QuizAnswer(q.Id, q.Options.First(o => o.IsCorrect == n < correct).Id)).ToList());
    }

    [Theory]
    [InlineData(4, 5, true), InlineData(3, 5, false), InlineData(3, 4, false), InlineData(8, 10, true), InlineData(7, 9, false), InlineData(0, 0, false)]
    public void Passing_grade_is_80(int correct, int total, bool passed) => Assert.Equal(passed, Rules.Passed(correct, total));

    [Fact]
    public async Task Procedure_is_sent_only_to_its_classification()
    {
        var h = Employee("h", hospice); Employee("o", office);
        var id = await Add(Input(audience: hospice.Id));
        Assert.Equal(1, await dispatch.SendNowAsync(id));
        Assert.Equal(h.Id, (await db.Assignments.SingleAsync()).UserId);
        Assert.Equal(0, await dispatch.SendNowAsync(id));
    }

    [Fact]
    public async Task Annual_procedure_is_sent_again_next_year_and_replaces_open_one()
    {
        await Add(Input());
        Assert.Equal(0, await dispatch.RunScheduledAsync()); // המועד ל־2026 עבר לפני שהנוהל הוגדר
        clock.Value = new(2027, 1, 31, 9, 0, 0);
        Assert.Equal(0, await dispatch.RunScheduledAsync());
        clock.Value = new(2027, 2, 3, 9, 0, 0); // השרת היה כבוי ב־1 בפברואר
        Assert.Equal(1, await dispatch.RunScheduledAsync());
        Assert.Equal(0, await dispatch.RunScheduledAsync());
        clock.Value = new(2028, 2, 1, 9, 0, 0);
        Assert.Equal(1, await dispatch.RunScheduledAsync());
        Assert.Equal([AssignmentStatus.Superseded, AssignmentStatus.Open], await db.Assignments.OrderBy(a => a.Cycle).Select(a => a.Status).ToListAsync());
        Assert.Single(await training.ListAsync(admin.Id));
    }

    [Fact]
    public async Task Manual_annual_procedure_is_not_sent_automatically()
    {
        await Add(Input(auto: false));
        clock.Value = new(2027, 2, 2, 9, 0, 0);
        Assert.Equal(0, await dispatch.RunScheduledAsync());
    }

    [Fact]
    public async Task New_employee_gets_matching_trainings_once()
    {
        await Add(Input(audience: hospice.Id));
        await Add(Input(audience: office.Id));
        await Add(Input(ProcedureType.NewEmployee));
        await dispatch.SendNowAsync(await Add(Input(ProcedureType.OneTime, future: true)));
        await dispatch.SendNowAsync(await Add(Input(ProcedureType.OneTime)));
        await Add(Input(questions: 0)); // לא מוכן, לא נשלח
        var r = await users.SaveAsync(null, new("חדש", "New@X.co", hospice.Id, true, UserRole.Employee, true, true), Admin);
        Assert.Equal(3, r.Assigned);
        Assert.Equal(0, (await users.SaveAsync(r.Id, new("חדש", "new@x.co", hospice.Id, true, UserRole.Employee, true, false), Admin)).Assigned);
        Assert.Equal(0, (await users.SaveAsync(null, new("ותיק", "old@x.co", hospice.Id, false, UserRole.Employee, true, false), Admin)).Assigned);
    }

    [Fact]
    public async Task Failing_requires_learning_again()
    {
        await dispatch.SendNowAsync(await Add(Input()));
        var a = await db.Assignments.SingleAsync();
        await Assert.ThrowsAsync<AppException>(() => training.QuizAsync(a.Id, a.UserId));
        Assert.False((await Answer(a, 3)).Passed);
        await Assert.ThrowsAsync<AppException>(() => training.QuizAsync(a.Id, a.UserId));
        Assert.True((await Answer(a, 4)).Passed);
        Assert.Equal((AssignmentStatus.Passed, 2, 4), (a.Status, a.Attempts, a.CorrectAnswers!.Value));
        await Assert.ThrowsAsync<AppException>(() => training.LearnedAsync(a.Id, a.UserId));
    }

    [Fact]
    public async Task Video_must_be_watched_and_other_employees_cannot_open_training()
    {
        var id = await Add(Input());
        await procedures.AddFileAsync(id, FileKind.Video, "v.mp4", new MemoryStream([1, 2]), 2, Admin);
        await dispatch.SendNowAsync(id);
        var a = await db.Assignments.SingleAsync();
        await Assert.ThrowsAsync<AppException>(() => training.LearnedAsync(a.Id, a.UserId));
        await training.VideoWatchedAsync(a.Id, a.UserId);
        await training.LearnedAsync(a.Id, a.UserId);
        var other = Employee("z", office);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => training.GetAsync(a.Id, other.Id))).Status);
        var file = await db.ProcedureFiles.SingleAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => procedures.OpenFileAsync(file.Id, new(other.Id, UserRole.Employee)))).Status);
        await Assert.ThrowsAsync<AppException>(() => procedures.AddFileAsync(id, FileKind.Attachment, "x.html", new MemoryStream(), 0, Admin));
    }

    [Fact]
    public async Task Reminders_are_weekly_for_annual_until_passed()
    {
        await dispatch.SendNowAsync(await Add(Input()));
        await dispatch.SendNowAsync(await Add(Input(ProcedureType.OneTime)));
        clock.Value = clock.Value.AddDays(6);
        Assert.Equal(0, await dispatch.RunRemindersAsync());
        clock.Value = clock.Value.AddDays(1).AddHours(-1);
        Assert.Equal(1, await dispatch.RunRemindersAsync());
        Assert.Equal(0, await dispatch.RunRemindersAsync());
        clock.Value = clock.Value.AddDays(7);
        Assert.Equal(1, await dispatch.RunRemindersAsync());
        await Answer(await db.Assignments.SingleAsync(a => a.Procedure!.Type == ProcedureType.Annual), 5);
        clock.Value = clock.Value.AddDays(7);
        Assert.Equal(0, await dispatch.RunRemindersAsync());
    }

    [Fact]
    public async Task Import_takes_valid_rows_and_explains_the_rest()
    {
        using var wb = new XLWorkbook(new MemoryStream(UserService.Template(["מטה", "הוספיס"])));
        string[][] rows = [["דנה", "dana@x.co", "הוספיס", "כן"], ["רון", "ron@x", "מטה", "לא"], ["כפול", "DANA@x.co", "מטה", "לא"], ["קיים", "a@x.co", "מטה", "לא"], ["ים", "yam@x.co", "אחר", "לא"], ["גל", "gal@x.co", "מטה", ""]];
        for (var r = 0; r < rows.Length; r++) for (var c = 0; c < 4; c++) wb.Worksheet(1).Cell(r + 2, c + 1).Value = rows[r][c];
        var ms = new MemoryStream(); wb.SaveAs(ms); ms.Position = 0;
        await Add(Input(ProcedureType.NewEmployee));
        var preview = await users.PreviewAsync(ms);
        Assert.Equal([true, false, false, false, false, false], preview.Select(r => r.Error == null));
        var res = await users.ImportAsync(new(preview, false));
        Assert.Equal((1, 1, 5), (res.Added, res.Assigned, res.Rejected.Count));
    }

    [Fact]
    public async Task Only_owner_or_admin_can_edit()
    {
        var id = await Add(Input());
        var m = Employee("m", office);
        var me = new CurrentUser(m.Id, UserRole.ProcedureManager);
        Assert.Equal(403, (await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, Input(), me))).Status);
    }

    [Fact]
    public async Task Saving_unchanged_quiz_keeps_question_ids()
    {
        var id = await Add(Input());
        var before = await db.Questions.Select(q => q.Id).ToListAsync();
        await procedures.SaveAsync(id, Input() with { Name = "שם אחר" }, Admin);
        Assert.Equal(before, await db.Questions.Select(q => q.Id).ToListAsync());
        Assert.Equal("07.00.00.01", (await procedures.GetAsync(id, Admin)).Number);
    }

    [Fact]
    public async Task Login_needs_password_and_code_and_locks_after_failures()
    {
        auth.Invite(admin); await db.SaveChangesAsync();
        var token = System.Text.RegularExpressions.Regex.Match((await db.OutgoingMails.SingleAsync()).Body, "#([0-9A-F]+)\"").Groups[1].Value;
        await Assert.ThrowsAsync<AppException>(() => auth.SetPasswordAsync(new(token, "short")));
        await auth.SetPasswordAsync(new(token, "long-enough-1"));
        await Assert.ThrowsAsync<AppException>(() => auth.SetPasswordAsync(new(token, "long-enough-2")));
        await auth.LoginAsync(new("A@x.co", "long-enough-1"));
        var code = System.Text.RegularExpressions.Regex.Match((await db.OutgoingMails.OrderBy(m => m.Id).LastAsync()).Body, @">(\d{6})<").Groups[1].Value;
        Assert.Equal(admin.Id, (await auth.VerifyCodeAsync(new("a@x.co", code))).Id);
        await Assert.ThrowsAsync<AppException>(() => auth.VerifyCodeAsync(new("a@x.co", code)));
        for (var i = 0; i < 4; i++) await Assert.ThrowsAsync<AppException>(() => auth.LoginAsync(new("a@x.co", "wrong")));
        Assert.Equal(429, (await Assert.ThrowsAsync<AppException>(() => auth.LoginAsync(new("a@x.co", "long-enough-1")))).Status);
    }

    private class BrokenTransport : IMailTransport { public Task SendAsync(OutgoingMail m, CancellationToken ct) => throw new IOException("אין חיבור"); }

    [Fact]
    public async Task Failed_mail_is_retried_then_marked()
    {
        var id = await Add(Input()); await dispatch.SendNowAsync(id);
        var sender = new MailSender(db, clock, new BrokenTransport(), new(), NullLogger<MailSender>.Instance);
        for (var i = 0; i < 6; i++) { Assert.Equal(1, await sender.SendPendingAsync()); clock.Value = clock.Value.AddDays(1); }
        Assert.Equal(0, await sender.SendPendingAsync());
        Assert.True((await procedures.TrackingAsync(id)).Single().MailFailed);
    }

    private class LimitedTransport : IMailTransport
    {
        public int Quota; public List<string> Sent = [];
        public Task SendAsync(OutgoingMail m, CancellationToken ct)
        {
            if (Quota-- <= 0) throw new MailThrottledException(TimeSpan.FromMinutes(30));
            Sent.Add(m.Subject);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Quota_pauses_the_queue_without_losing_mail_and_login_mail_goes_first()
    {
        Employee("b", office); Employee("c", office);
        await dispatch.SendNowAsync(await Add(Input()));
        auth.Invite(admin); await db.SaveChangesAsync();
        var transport = new LimitedTransport { Quota = 2 };
        var sender = new MailSender(db, clock, transport, new(), NullLogger<MailSender>.Instance);
        await sender.SendPendingAsync();
        Assert.Equal(2, transport.Sent.Count);
        Assert.StartsWith("הזמנה", transport.Sent[0]);
        transport.Quota = 100;
        Assert.Equal(0, await sender.SendPendingAsync());
        clock.Value = clock.Value.AddMinutes(31);
        await sender.SendPendingAsync();
        Assert.Equal(4, transport.Sent.Count);
        Assert.False(await db.OutgoingMails.AnyAsync(m => m.Failed || m.SentAt == null || m.Attempts != 1));
    }

    /// <summary>שרת מקומי שמתחזה לשירות של Azure: בודק את הבקשה שנשלחת ואת הטיפול במכסה.</summary>
    [Fact]
    public async Task Azure_transport_sends_message_and_reports_quota()
    {
        var port = new Random().Next(20000, 60000);
        using var server = new System.Net.HttpListener();
        server.Prefixes.Add($"http://localhost:{port}/"); server.Start();
        var key = Convert.ToBase64String(new byte[32]);
        var t = new AzureMailTransport(Options.Create(new MailOptions { From = "donotreply@x.co", ConnectionString = $"endpoint=http://localhost:{port}/;accesskey={key}" }));
        async Task<string> Reply(int status)
        {
            var c = await server.GetContextAsync();
            var body = await new StreamReader(c.Request.InputStream).ReadToEndAsync();
            c.Response.StatusCode = status;
            c.Response.ContentType = "application/json";
            if (status == 429) c.Response.Headers["Retry-After"] = "120"; else c.Response.Headers["Operation-Location"] = $"http://localhost:{port}/emails/operations/1?api-version=1";
            var json = System.Text.Encoding.UTF8.GetBytes(status == 429 ? "{\"error\":{\"code\":\"TooManyRequests\",\"message\":\"x\"}}" : "{\"id\":\"1\",\"status\":\"Running\"}");
            await c.Response.OutputStream.WriteAsync(json); c.Response.Close();
            return body;
        }
        var mail = new OutgoingMail { To = "a@x.co", Subject = "נושא", Body = "<p>גוף</p>" };
        var ok = Reply(202);
        await t.SendAsync(mail, default);
        using var sent = System.Text.Json.JsonDocument.Parse(await ok);
        Assert.Equal("donotreply@x.co", sent.RootElement.GetProperty("senderAddress").GetString());
        Assert.Equal("<p>גוף</p>", sent.RootElement.GetProperty("content").GetProperty("html").GetString());
        Assert.True(sent.RootElement.GetProperty("userEngagementTrackingDisabled").GetBoolean());
        var limited = Reply(429);
        Assert.Equal(120, (await Assert.ThrowsAsync<MailThrottledException>(() => t.SendAsync(mail, default))).Wait.TotalSeconds);
        await limited;
    }

    [Fact]
    public async Task Documents_are_generated()
    {
        var html = "<h2>כותרת</h2><p><strong>מודגש</strong> <span style=\"color: rgb(230, 0, 0);\">אדום</span></p><ol><li>אחד</li><li class=\"ql-indent-1\">תת</li><li>שניים</li></ol><ul><li>נקודה</li></ul>";
        var id = await Add(Input() with { Process = html });
        await procedures.AddFileAsync(id, FileKind.Attachment, "טופס דיווח.pdf", new MemoryStream([1]), 1, Admin);
        var p = await procedures.LoadAsync(id);
        Assert.Equal(["3.1.1", "3.1.1.1", "3.1.2"], HtmlBlocks.Parse(html, "3.1").Where(b => b.Marker is not (null or "•")).Select(b => b.Marker!));
        var dir = Environment.GetEnvironmentVariable("MAOZ_DOCS") ?? folder;
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, "t.pdf"), DocumentService.Pdf(p, "07.00.00.01", f => "https://files.test/" + f.StorageKey));
        var word = DocumentService.Word(p, "07.00.00.01", f => "https://files.test/" + f.StorageKey);
        await File.WriteAllBytesAsync(Path.Combine(dir, "t.docx"), word);
        using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(word), false);
        Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(doc).Select(e => e.Path?.XPath + " " + e.Description));
        Assert.Contains(doc.MainDocumentPart!.HyperlinkRelationships, h => h.Uri.AbsoluteUri == "https://files.test/" + p.Files.Single().StorageKey);
        await dispatch.SendNowAsync(id);
        Assert.NotEmpty(DocumentService.TrackingXlsx(await procedures.TrackingAsync(id)));
    }

    [Fact]
    public void Saved_text_keeps_formatting_and_drops_scripts()
    {
        const string ok = "<p class=\"ql-indent-1\"><strong>א</strong> <a href=\"https://x.co/\">ב</a></p><img src=\"data:image/png;base64,AAAA\">";
        Assert.Equal(ok, RichText.Clean(ok));
        var dirty = RichText.Clean("<script>a()</script><img src=x onerror=a()><img src=\"https://x.co/t.png\"><a href=\"javascript:a()\">א</a><a href=\"data:text/html,a\">ב</a><svg onload=a()></svg>");
        Assert.DoesNotMatch("script|onerror|onload|data:|x.co|svg", dirty);
        Assert.DoesNotContain("position", RichText.Clean("<span style=\"color: rgb(230, 0, 0); position: fixed\">א</span>"));
        Assert.Equal("#E60000", HtmlBlocks.Parse(RichText.Clean("<p><span style=\"color: rgb(230, 0, 0);\">א</span></p>")).Single().Runs.Single().Color);
    }
}
