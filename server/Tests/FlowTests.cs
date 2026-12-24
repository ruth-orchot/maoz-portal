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
    private readonly Topic office = new() { Name = "מטה", Code = "01", Level = 1 }, hospice = new() { Name = "הוספיס", Code = "02", Level = 1 };
    private readonly User admin;
    private CurrentUser Admin => new(admin.Id, true);

    public FlowTests()
    {
        conn.Open();
        db = new(new DbContextOptionsBuilder<MaozDbContext>().UseSqlite(conn).Options);
        db.Database.EnsureCreated();
        var mail = new MailQueue(db, clock, Options.Create(new AppOptions()));
        dispatch = new(db, clock, mail, NullLogger<DispatchService>.Instance);
        training = new(db, clock, dispatch);
        auth = new(db, clock, mail);
        users = new(db, clock, auth, dispatch);
        procedures = new(db, clock, new LocalStorage(Options.Create(new StorageOptions { Folder = folder })));
        admin = new() { FullName = "מנהלת", Email = "a@x.co", Department = office, IsManager = true };
        db.AddRange(admin, hospice, new Topic { Name = "כללי", Code = "07", Level = 1 });
        db.SaveChanges();
    }

    public void Dispose() { conn.Dispose(); if (Directory.Exists(folder)) Directory.Delete(folder, true); }

    private User Employee(string name, Topic department, bool isNew = false)
    {
        var u = new User { FullName = name, Email = name + "@x.co", Department = department, IsNewEmployee = isNew };
        db.Add(u); db.SaveChanges();
        return u;
    }

    private ProcedureInput Input(ProcedureType type = ProcedureType.Policy, int questions = 5, params int[] audience) =>
        new("נוהל", db.Topics.Single(t => t.Code == "07").Id, null, null, new(2026, 1, 1), new(2030, 1, 1), "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>", "<p>א</p>",
            type, [.. audience.Select(d => new AudienceInput(d, null))],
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
    public async Task Procedure_is_sent_only_to_its_department()
    {
        var h = Employee("h", hospice); Employee("o", office);
        var id = await Add(Input(audience: hospice.Id));
        Assert.Equal(1, await dispatch.SendNowAsync(id));
        Assert.Equal(h.Id, (await db.Assignments.SingleAsync()).UserId);
        Assert.Equal(0, await dispatch.SendNowAsync(id));
    }

    [Fact]
    public async Task Department_can_receive_only_selected_employees()
    {
        var h1 = Employee("h1", hospice); var h2 = Employee("h2", hospice); var o = Employee("o", office);
        var i = Input() with { Audience = [new(hospice.Id, [h1.Id]), new(office.Id, null)] };
        var id = await Add(i);
        Assert.Equal(3, await dispatch.SendNowAsync(id)); // h1, o והמנהלת מהמטה
        Assert.DoesNotContain(h2.Id, await db.Assignments.Select(a => a.UserId).ToListAsync());
        Assert.Equal(["הוספיס (1 עובדים)", "מטה"], (await procedures.ListAsync()).Single().Audience);
        Assert.Equal([h1.Id], (await procedures.GetAsync(id)).Data.Audience.Single(a => a.DepartmentId == hospice.Id).UserIds);

        // עובד חדש במחלקה שנבחרו בה עובדים מסוימים אינו מקבל לבד
        var n = await users.SaveAsync(null, new("חדש", "n@x.co", hospice.Id, true, false, true, false), Admin);
        Assert.Equal(0, n.Assigned);

        // עובד ממחלקה אחרת אינו נשמר כבחירה, ובחירה ריקה נדחית
        await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, i with { Audience = [new(hospice.Id, [o.Id])] }, Admin));
        await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, i with { Audience = [new(hospice.Id, [])] }, Admin));

        // מעבר לכל עובדי המחלקה
        await procedures.SaveAsync(id, i with { Audience = [new(hospice.Id, null)] }, Admin);
        Assert.Empty(await db.Procedures.Where(p => p.Id == id).SelectMany(p => p.Recipients).ToListAsync());
        Assert.Equal(2, await dispatch.SendNowAsync(id)); // h2 והעובד החדש, שלא קיבל בקליטה
    }

    [Fact]
    public async Task General_department_means_all_departments()
    {
        var general = new Topic { Name = "כללי", Code = "00", Level = 1, IsGeneral = true };
        db.Add(general); db.SaveChanges();
        Topic a = new() { Name = "א", Code = "01", Level = 2, ParentId = office.Id }, b = new() { Name = "ב", Code = "01", Level = 2, ParentId = hospice.Id };
        db.AddRange(a, b); db.SaveChanges();
        var sub = new Topic { Name = "ג", Code = "01", Level = 3, ParentId = b.Id };
        db.Add(sub); db.SaveChanges();
        Employee("h", hospice); var o = Employee("o", office);

        // תכנים של מחלקות שונות עם אותו מספר לא מייצרים מספר נוהל כפול
        var i = Input() with { Topic1Id = general.Id };
        var first = await Add(i with { Topic2Id = a.Id });
        var second = await Add(i with { Topic2Id = b.Id });
        Assert.Equal("00.01.00.01", (await procedures.GetAsync(first)).Number);
        Assert.Equal("00.01.00.02", (await procedures.GetAsync(second)).Number);
        await Add(i with { Topic2Id = b.Id, Topic3Id = sub.Id });
        Assert.Equal(3, await dispatch.SendNowAsync(first));

        // אפשר לצמצם נוהל כללי למחלקה, או לעובדים מסוימים
        await procedures.SaveAsync(second, i with { Topic2Id = b.Id, Audience = [new(hospice.Id, null)] }, Admin);
        Assert.Equal(1, await dispatch.SendNowAsync(second));
        var some = await Add(i with { Audience = [new(office.Id, [o.Id])] });
        Assert.Equal(1, await dispatch.SendNowAsync(some));
        Assert.Equal(o.Id, (await db.Assignments.SingleAsync(x => x.ProcedureId == some)).UserId);

        // תת תוכן חייב להתאים לתוכן, ובמחלקה רגילה התוכן חייב להיות שלה
        await Assert.ThrowsAsync<AppException>(() => Add(i with { Topic2Id = a.Id, Topic3Id = sub.Id }));
        await Assert.ThrowsAsync<AppException>(() => Add(i with { Topic2Id = sub.Id }));
        await Assert.ThrowsAsync<AppException>(() => Add(i with { Topic1Id = office.Id, Topic2Id = b.Id }));

        // לא משייכים עובדים למחלקת כללי, ואי אפשר להשבית אותה
        await Assert.ThrowsAsync<AppException>(() => users.SaveAsync(null, new("ע", "n@x.co", general.Id, false, false, true, false), Admin));
        await Assert.ThrowsAsync<AppException>(() => new LookupService(db).SaveTopicAsync(general.Id, new("כללי", "00", null, false)));
    }

    [Fact]
    public async Task Policy_without_quiz_is_completed_by_confirming_reading()
    {
        var i = Input(questions: 0) with { Definitions = "<p><br></p>", VideoSummary = " סיכום " };
        var id = await Add(i);
        Assert.Empty((await procedures.GetAsync(id)).Missing);
        await procedures.AddFileAsync(id, FileKind.Video, "v.mp4", new MemoryStream([1]), 1);
        Assert.Equal(1, await dispatch.SendNowAsync(id));
        Assert.Contains("לאשר את הקריאה", (await db.OutgoingMails.SingleAsync()).Body);
        var a = await db.Assignments.SingleAsync();
        Assert.Equal("סיכום", (await training.GetAsync(a.Id, a.UserId)).VideoSummary);
        await Assert.ThrowsAsync<AppException>(() => training.ConfirmReadAsync(a.Id, a.UserId)); // הסרטון עוד לא נצפה
        await dispatch.RemindNowAsync(id);
        Assert.DoesNotContain("השאלון", (await db.OutgoingMails.OrderBy(m => m.Id).LastAsync()).Body);

        // כל עוד יש עובדים שלא השלימו, אי אפשר להפוך ללומדה בלי שאלון
        await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, i with { Type = ProcedureType.Course }, Admin));
        await training.VideoWatchedAsync(a.Id, a.UserId);
        await training.ConfirmReadAsync(a.Id, a.UserId);
        Assert.Equal((AssignmentStatus.Passed, null, clock.Now), (a.Status, a.CorrectAnswers, a.CompletedAt!.Value));
        Assert.NotNull((await training.ListAsync(a.UserId)).Single().RenewalDate);

        // אחרי שנשלח ידנית, גם עובד חדש מקבל אותו בקליטה
        Assert.Equal(1, (await users.SaveAsync(null, new("חדש", "n@x.co", office.Id, true, false, true, false), Admin)).Assigned);
    }

    [Theory]
    [InlineData(ProcedureType.Course), InlineData(ProcedureType.NewEmployee)]
    public async Task Trainings_and_courses_require_a_quiz(ProcedureType type)
    {
        var id = await Add(Input(type, 0));
        Assert.Equal(["שאלון"], (await procedures.GetAsync(id)).Missing);
        await Assert.ThrowsAsync<AppException>(() => dispatch.SendNowAsync(id));
    }

    [Fact]
    public async Task Writer_can_waive_the_quiz_in_trainings_and_courses()
    {
        var waived = Input(ProcedureType.NewEmployee, 0) with { NoQuiz = true };
        var id = await Add(waived);
        Assert.Empty((await procedures.GetAsync(id)).Missing);
        // הסימון חל רק כשאין שאלות, ורק על הדרכה ולומדה
        Assert.False((await procedures.GetAsync(await Add(Input(ProcedureType.Course) with { NoQuiz = true }))).Data.NoQuiz);
        Assert.False((await procedures.GetAsync(await Add(Input(questions: 0) with { NoQuiz = true }))).Data.NoQuiz);

        // נשלחת בקליטה בלי שליחה ידנית, ואישור הקריאה מסיים את תקופת העובד החדש
        var u = (await users.SaveAsync(null, new("חדש", "n@x.co", office.Id, true, false, true, false), Admin)).Id;
        var a = await db.Assignments.SingleAsync(x => x.ProcedureId == id);
        // כל עוד לא השלים, אי אפשר לבטל את הסימון בלי להוסיף שאלון
        await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, waived with { NoQuiz = false }, Admin));
        await training.ConfirmReadAsync(a.Id, u);
        Assert.Equal((AssignmentStatus.Passed, null), (a.Status, a.CorrectAnswers));
        Assert.False((await db.Users.SingleAsync(x => x.Id == u)).IsNewEmployee);

        var course = await Add(Input(ProcedureType.Course, 0) with { NoQuiz = true });
        Assert.True(await dispatch.SendNowAsync(course) > 0);
    }

    [Fact]
    public async Task Reading_cannot_be_confirmed_instead_of_answering_a_quiz()
    {
        await dispatch.SendNowAsync(await Add(Input()));
        var a = await db.Assignments.SingleAsync();
        await Assert.ThrowsAsync<AppException>(() => training.ConfirmReadAsync(a.Id, a.UserId));
        // נכשל בשאלון, והשאלון הוסר: נשאר רק לאשר קריאה
        await Answer(a, 1);
        await procedures.SaveAsync(a.ProcedureId, Input(questions: 0), Admin);
        await training.ConfirmReadAsync(a.Id, a.UserId);
        Assert.Equal((AssignmentStatus.Passed, null), (a.Status, a.CorrectAnswers));
    }

    private async Task<int> On(DateTime day) { clock.Value = day; return await dispatch.RunScheduledAsync(); }

    [Fact]
    public async Task Training_reopens_a_month_before_a_year_since_each_employee_completed_it()
    {
        var b = Employee("b", office);
        var id = await Add(Input());
        Assert.Equal(0, await On(new(2027, 1, 1, 9, 0, 0))); // לפני השליחה הראשונה שום דבר לא יוצא לבד
        Assert.Equal(2, await dispatch.SendNowAsync(id));
        clock.Value = new(2027, 3, 10, 9, 0, 0);
        await Answer(await db.Assignments.SingleAsync(a => a.UserId == admin.Id), 5);
        clock.Value = new(2027, 5, 20, 9, 0, 0);
        await Answer(await db.Assignments.SingleAsync(a => a.UserId == b.Id), 5);
        Assert.Equal(0, await dispatch.SendNowAsync(id));

        Assert.Equal(0, await On(new(2028, 2, 9, 9, 0, 0)));
        Assert.Equal(1, await On(new(2028, 2, 10, 9, 0, 0)));
        Assert.Equal(0, await On(new(2028, 2, 10, 10, 0, 0)));
        Assert.Contains("10/03/2028", (await db.OutgoingMails.OrderBy(m => m.Id).LastAsync()).Body);
        Assert.Equal(1, await On(new(2028, 4, 20, 9, 0, 0)));
        Assert.Equal([1, 2], await db.Assignments.Where(a => a.UserId == admin.Id).OrderBy(a => a.Cycle).Select(a => a.Cycle).ToListAsync());

        // השלים באיחור: השנה הבאה נספרת מההשלמה בפועל, והדרכה פתוחה לא נפתחת פעמיים
        Assert.Equal(0, await On(new(2029, 6, 1, 9, 0, 0)));
        await Answer(await db.Assignments.SingleAsync(a => a.UserId == admin.Id && a.Cycle == 2), 5);
        Assert.Equal(0, await On(new(2029, 6, 2, 9, 0, 0)));
        Assert.Equal(new DateOnly(2030, 5, 1), (await training.ListAsync(admin.Id)).Single(r => r.RenewalDate != null).RenewalDate);
        var row = (await users.ListAsync()).Single(u => u.Id == admin.Id);
        Assert.Equal((1, 1), (row.Completed, row.Total));
    }

    [Fact]
    public async Task Employee_added_later_gets_published_trainings_automatically()
    {
        await dispatch.SendNowAsync(await Add(Input()));
        await Add(Input()); // טרם נשלח
        await users.SaveAsync(null, new("ותיק", "old@x.co", office.Id, false, false, true, false), Admin);
        Assert.Equal(1, await dispatch.RunScheduledAsync());
        Assert.Equal(0, await dispatch.RunScheduledAsync());
    }

    [Fact]
    public async Task Employee_stops_being_new_after_passing_all_new_employee_trainings()
    {
        await Add(Input(ProcedureType.NewEmployee)); await Add(Input(ProcedureType.NewEmployee)); await Add(Input());
        var id = (await users.SaveAsync(null, new("חדש", "n@x.co", office.Id, true, false, true, false), Admin)).Id;
        var mine = await db.Assignments.Where(a => a.UserId == id && a.Procedure!.Type == ProcedureType.NewEmployee).ToListAsync();
        Assert.Equal(2, mine.Count);
        await Answer(mine[0], 5);
        Assert.Equal(0, await dispatch.FinishOnboardingAsync());
        Assert.False((await Answer(mine[1], 2)).Passed);
        Assert.True((await db.Users.SingleAsync(u => u.Id == id)).IsNewEmployee);
        await Answer(mine[1], 5);
        Assert.False((await db.Users.SingleAsync(u => u.Id == id)).IsNewEmployee);
        // הדרכה לעובד חדש אינה חוזרת
        Assert.Equal(0, await On(new(2028, 6, 1, 9, 0, 0)));
    }

    [Fact]
    public async Task Library_is_open_to_everyone_and_holds_only_procedures_in_force()
    {
        var e = new CurrentUser(Employee("e", office).Id, false);
        var policy = await Add(Input(ProcedureType.Policy, 5, hospice.Id));
        var protocol = await Add(Input(ProcedureType.Protocol, 0));
        var course = await Add(Input(ProcedureType.Course));
        var expired = await Add(Input() with { ExpirationDate = new(2026, 2, 1) });
        // נוהל שחסר בו טקסט לא נשמר
        Assert.Contains("תהליך העבודה", (await Assert.ThrowsAsync<AppException>(() => Add(Input() with { Process = "<p><br></p>" }))).Message);
        Assert.Contains("כללי", (await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(policy, Input() with { General = "" }, Admin))).Message);
        Assert.Equal([policy, protocol], (await procedures.LibraryAsync()).Select(r => r.Id).Order());
        await procedures.RequireReadAsync(policy, e);
        foreach (var id in new[] { course, expired })
        {
            await Assert.ThrowsAsync<AppException>(() => procedures.RequireReadAsync(id, e));
            await Assert.ThrowsAsync<AppException>(() => procedures.LibraryItemAsync(id));
        }
        Assert.DoesNotContain("שאלה", System.Text.Json.JsonSerializer.Serialize(await procedures.LibraryItemAsync(policy), new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [Fact]
    public async Task New_employee_gets_matching_trainings_once()
    {
        await Add(Input(audience: hospice.Id));
        await Add(Input(audience: office.Id));
        await Add(Input(ProcedureType.NewEmployee));
        await Add(Input(ProcedureType.Course));
        await Add(Input(questions: 0)); // לא מוכן, לא נשלח
        var r = await users.SaveAsync(null, new("חדש", "New@X.co", hospice.Id, true, false, true, true), Admin);
        Assert.Equal(3, r.Assigned);
        Assert.Equal(0, (await users.SaveAsync(r.Id, new("חדש", "new@x.co", hospice.Id, true, false, true, false), Admin)).Assigned);
        Assert.Equal(0, (await users.SaveAsync(null, new("ותיק", "old@x.co", hospice.Id, false, false, true, false), Admin)).Assigned);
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
        var id = await Add(Input(ProcedureType.Course));
        await procedures.AddFileAsync(id, FileKind.Video, "v.mp4", new MemoryStream([1, 2]), 2);
        await dispatch.SendNowAsync(id);
        var a = await db.Assignments.SingleAsync();
        await Assert.ThrowsAsync<AppException>(() => training.LearnedAsync(a.Id, a.UserId));
        await training.VideoWatchedAsync(a.Id, a.UserId);
        await training.LearnedAsync(a.Id, a.UserId);
        var other = Employee("z", office);
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => training.GetAsync(a.Id, other.Id))).Status);
        var file = await db.ProcedureFiles.SingleAsync();
        Assert.Equal(404, (await Assert.ThrowsAsync<AppException>(() => procedures.OpenFileAsync(file.Id, new(other.Id, false)))).Status);
        await Assert.ThrowsAsync<AppException>(() => procedures.AddFileAsync(id, FileKind.Attachment, "x.html", new MemoryStream(), 0));
    }

    [Fact]
    public async Task Reminders_start_a_month_after_receiving_and_then_weekly_until_passed()
    {
        clock.Value = new(2027, 2, 10, 9, 0, 0);
        await dispatch.SendNowAsync(await Add(Input()));
        async Task<int> Remind(int month, int day, int hour = 9) { clock.Value = new(2027, month, day, hour, 0, 0); return await dispatch.RunRemindersAsync(); }
        Assert.Equal(0, await Remind(2, 17));
        Assert.Equal(0, await Remind(3, 9));
        Assert.Equal(1, await Remind(3, 10, 8));
        Assert.Equal(0, await Remind(3, 10));
        Assert.Equal(0, await Remind(3, 16));
        Assert.Equal(1, await Remind(3, 17));
        await Answer(await db.Assignments.SingleAsync(), 5);
        Assert.Equal(0, await Remind(3, 24));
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
    public async Task Owner_is_the_manager_who_added_the_procedure_and_type_can_be_corrected()
    {
        var id = await Add(Input());
        await dispatch.SendNowAsync(id);
        var m = Employee("m", office);
        await procedures.SaveAsync(id, Input(ProcedureType.Protocol), new(m.Id, true));
        var p = await procedures.GetAsync(id);
        Assert.Equal((admin.FullName, ProcedureType.Protocol), (p.Manager, p.Data.Type));
        await Assert.ThrowsAsync<AppException>(() => procedures.SaveAsync(id, Input(ProcedureType.NewEmployee), Admin));
    }

    [Fact]
    public async Task Saving_unchanged_quiz_keeps_question_ids()
    {
        var id = await Add(Input());
        var before = await db.Questions.Select(q => q.Id).ToListAsync();
        await procedures.SaveAsync(id, Input() with { Name = "שם אחר" }, Admin);
        Assert.Equal(before, await db.Questions.Select(q => q.Id).ToListAsync());
        Assert.Equal("07.00.00.01", (await procedures.GetAsync(id)).Number);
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
        const string png = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        const string webp = "UklGRhoAAABXRUJQVlA4TA0AAAAvAAAAEAcQERGIiP4HAA==";
        var id = await Add(Input() with { Process = html + $"<p><img src=\"data:image/png;base64,{png}\"></p><p><img src=\"data:image/webp;base64,{webp}\"></p>" });
        await procedures.AddFileAsync(id, FileKind.Attachment, "טופס דיווח.pdf", new MemoryStream([1]), 1);
        await procedures.AddFileAsync(id, FileKind.Video, "הדרכה.mp4", new MemoryStream([1]), 1);
        var p = await procedures.LoadAsync(id);
        // כל שורה ממוספרת לפי הסעיף, בלי מספרי הרשימה עצמה; שורה מוזחת מקבלת תת־מספר
        Assert.Equal(["6.1", "6.2", "6.3", "6.3.1", "6.4", "6.5"], ProcedureExportHelper.SplitToNumberedLines(html, "6").Select(l => l.Number));
        Assert.Equal(["3.1", "3.2", "3.2.1", "3.3"], ProcedureExportHelper.SplitToNumberedLines("<p>א<br>ב</p><p><br></p><p class=\"ql-indent-2\">ג</p><p>ד</p>", "3").Select(l => l.Number));
        Assert.Empty(ProcedureExportHelper.SplitToNumberedLines("<p><br></p><p>  </p>", "3"));
        Assert.Equal("https://x.co/a.pdf", ProcedureExportHelper.GetAppendixUrl("https://x.co/a.pdf"));
        Assert.Equal("https://x.co/c/%D7%98%D7%95%D7%A4%D7%A1%20%D7%90.pdf", ProcedureExportHelper.GetAppendixUrl("טופס א.pdf", "https://x.co/c/"));
        Assert.Null(ProcedureExportHelper.GetAppendixUrl(""));
        var dir = Environment.GetEnvironmentVariable("MAOZ_DOCS") ?? folder;
        Directory.CreateDirectory(dir);
        await File.WriteAllBytesAsync(Path.Combine(dir, "t.pdf"), DocumentService.Pdf(p, "07.00.00.01", f => "https://files.test/" + f.StorageKey));
        var word = DocumentService.Word(p, "07.00.00.01", f => "https://files.test/" + f.StorageKey);
        await File.WriteAllBytesAsync(Path.Combine(dir, "t.docx"), word);
        using var doc = DocumentFormat.OpenXml.Packaging.WordprocessingDocument.Open(new MemoryStream(word), false);
        Assert.Empty(new DocumentFormat.OpenXml.Validation.OpenXmlValidator().Validate(doc).Select(e => e.Path?.XPath + " " + e.Description));
        Assert.Contains("אחראי נוהל: " + admin.FullName, doc.MainDocumentPart!.Document.InnerText);
        // התמונות שהודבקו נכנסות (WebP כ־PNG), והגופן Rubik מוטמע
        Assert.Equal(2, doc.MainDocumentPart!.ImageParts.Count());
        Assert.All(doc.MainDocumentPart.ImageParts, i => Assert.Equal("image/png", i.ContentType));
        Assert.Equal(4, doc.MainDocumentPart.FontTablePart!.FontParts.Count());
        Assert.Equal((1, 1), DocumentService.PixelSize(Convert.FromBase64String(webp)));
        // גם הסרטון וגם הקובץ המצורף מופיעים כקישורים בסעיף הנספחים, והסרטון ראשון
        foreach (var f in p.Files) Assert.Contains(doc.MainDocumentPart!.HyperlinkRelationships, h => h.Uri.AbsoluteUri == "https://files.test/" + f.StorageKey);
        var text = doc.MainDocumentPart!.Document.InnerText;
        Assert.True(text.IndexOf("סרטון הדרכה: הדרכה.mp4") < text.IndexOf("טופס דיווח.pdf"));
        await dispatch.SendNowAsync(id);
        using var xlsx = new XLWorkbook(new MemoryStream(DocumentService.TrackingXlsx(await procedures.TrackingAsync(id))));
        var heads = xlsx.Worksheet(1).Row(1).CellsUsed().Select(c => c.GetString()).ToList();
        Assert.Contains("סבב", heads);
        Assert.Contains("ייפתח לחידוש", heads);
        Assert.Contains("תזכורת אחרונה", heads);
        Assert.Contains("המייל לא נמסר", heads);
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
