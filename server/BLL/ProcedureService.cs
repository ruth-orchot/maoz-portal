using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;

namespace BLL;

public class ProcedureService(MaozDbContext db, Clock clock, IFileStorage storage)
{
    private static readonly string[] VideoTypes = [".mp4", ".webm"];
    private static readonly string[] AttachmentTypes = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp"];

    private IQueryable<Procedure> Full => db.Procedures.Include(p => p.Manager).Include(p => p.Departments).Include(p => p.Recipients).Include(p => p.Files)
        .Include(p => p.Questions).ThenInclude(q => q.Options).AsSplitQuery();

    public async Task<List<ProcedureRow>> ListAsync()
    {
        var today = clock.Today;
        var topics = await db.Topics.AsNoTracking().ToDictionaryAsync(t => t.Id);
        return (await Full.AsNoTracking().ToListAsync()).Select(p => new ProcedureRow(p.Id, Rules.Number(p, topics), p.Name, topics[p.Topic1Id].Name,
            p.Manager!.FullName, p.Type, Rules.AudienceNames(p, topics), p.Departments.Select(d => d.DepartmentId).ToList(),
            p.LastSentAt, p.Files.Any(f => f.Kind == FileKind.Video), p.Questions.Count, p.EffectiveDate, p.ExpirationDate, Rules.InForce(p, today), Rules.Missing(p)))
            .OrderBy(r => r.Number).ToList();
    }

    public async Task<Procedure> LoadAsync(int id) => await Full.FirstOrDefaultAsync(p => p.Id == id) ?? throw AppException.NotFound("הנוהל");

    public async Task<string> NumberAsync(Procedure p) => Rules.Number(p, await db.Topics.AsNoTracking().ToDictionaryAsync(t => t.Id));

    public async Task<ProcedureDto> GetAsync(int id)
    {
        var p = await LoadAsync(id);
        var data = new ProcedureInput(p.Name, p.Topic1Id, p.Topic2Id, p.Topic3Id, p.EffectiveDate, p.ExpirationDate, p.General, p.Purpose,
            p.Definitions, p.Responsibility, p.AppliesTo, p.Process, p.Type,
            AudienceOf(p), ToDto(p.Questions), p.VideoSummary, p.NoQuiz);
        return new(p.Id, await NumberAsync(p), data, p.Manager!.FullName,
            p.Files.Select(f => new FileDto(f.Id, f.Kind, f.FileName, f.Size)).ToList(), p.LastSentAt, Rules.Missing(p));
    }

    /// <summary>במחלקה שלא כולה נבחרה מוחזרים רק העובדים שעדיין שייכים אליה.</summary>
    private static List<AudienceInput> AudienceOf(Procedure p) => p.Departments.Select(d => new AudienceInput(d.DepartmentId,
        d.AllEmployees ? null : p.Recipients.Where(u => u.DepartmentId == d.DepartmentId).Select(u => u.Id).Order().ToList())).ToList();

    public Task<List<EmployeeOption>> EmployeesAsync() => db.Users.Where(u => u.DepartmentId != null).OrderBy(u => u.FullName)
        .Select(u => new EmployeeOption(u.Id, u.FullName, u.DepartmentId, u.IsActive)).ToListAsync();

    // ---------- ספרייה: קריאה בלבד, לכל העובדים ----------

    public async Task<List<LibraryRow>> LibraryAsync()
    {
        var today = clock.Today;
        var topics = await db.Topics.AsNoTracking().ToDictionaryAsync(t => t.Id);
        var list = await db.Procedures.AsNoTracking().Include(p => p.Manager).Include(p => p.Departments).Include(p => p.Recipients).AsSplitQuery()
            .Where(p => (p.Type == ProcedureType.Policy || p.Type == ProcedureType.Protocol) && p.EffectiveDate <= today && p.ExpirationDate >= today).ToListAsync();
        return list.Where(p => Rules.InLibrary(p, today)).Select(p => new LibraryRow(p.Id, Rules.Number(p, topics), p.Name, p.Type, topics[p.Topic1Id].Name,
            Rules.AudienceNames(p, topics), p.Manager!.FullName, p.ExpirationDate)).OrderBy(r => r.Number).ToList();
    }

    public async Task<LibraryDto> LibraryItemAsync(int id)
    {
        var p = await db.Procedures.AsNoTracking().Include(x => x.Manager).Include(x => x.Files).FirstOrDefaultAsync(x => x.Id == id);
        if (p == null || !Rules.InLibrary(p, clock.Today)) throw AppException.NotFound("הנוהל");
        return new(p.Id, await NumberAsync(p), p.Name, p.Type, p.Manager!.FullName, p.EffectiveDate, p.ExpirationDate, p.General, p.Purpose, p.Definitions,
            p.Responsibility, p.AppliesTo, p.Process, p.Files.Select(f => new FileDto(f.Id, f.Kind, f.FileName, f.Size)).ToList());
    }

    public async Task<int> SaveAsync(int? id, ProcedureInput i, CurrentUser me)
    {
        var p = id == null ? new Procedure { ManagerId = me.Id } : await LoadAsync(id.Value);
        await ValidateAsync(i, p);
        var general = await db.Topics.AnyAsync(t => t.Id == i.Topic1Id && t.IsGeneral);

        var topicsChanged = id == null || p.Topic1Id != i.Topic1Id || p.Topic2Id != i.Topic2Id || p.Topic3Id != i.Topic3Id;
        if (topicsChanged) p.SerialNumber = await NextSerialAsync(p.Id, i, general);
        (p.Topic1Id, p.Topic2Id, p.Topic3Id) = (i.Topic1Id, i.Topic2Id, i.Topic3Id);

        if (id != null && Rules.IsAnnual(p.Type) != Rules.IsAnnual(i.Type) && await db.Assignments.AnyAsync(a => a.ProcedureId == p.Id))
            throw new AppException("התוכן כבר נשלח לעובדים, ולכן אי אפשר להחליף בין הדרכה לעובד חדש לבין תוכן שנתי.");

        p.Type = i.Type;
        p.Name = i.Name.Trim();
        (p.EffectiveDate, p.ExpirationDate) = (i.EffectiveDate, i.ExpirationDate);
        (p.General, p.Purpose, p.Definitions) = (RichText.Clean(i.General), RichText.Clean(i.Purpose), RichText.Clean(i.Definitions));
        (p.Responsibility, p.AppliesTo, p.Process) = (RichText.Clean(i.Responsibility), RichText.Clean(i.AppliesTo), RichText.Clean(i.Process));

        p.VideoSummary = (i.VideoSummary ?? "").Trim();
        p.NoQuiz = i.NoQuiz && i.Questions.Count == 0 && Rules.RequiresQuiz(i.Type, false);

        await SetAudienceAsync(p, i.Audience ?? []);

        // שאלון שלא השתנה נשאר עם אותם מזהים, כדי לא לפסול עובד שנמצא באמצע מענה
        if (!Same(ToDto(p.Questions), i.Questions))
        {
            p.Questions.Clear();
            p.Questions.AddRange(i.Questions.Select((q, n) => new Question
            {
                Order = n, Text = q.Text.Trim(),
                Options = q.Options.Select((o, k) => new QuestionOption { Order = k, Text = o.Text.Trim(), IsCorrect = o.IsCorrect }).ToList()
            }));
        }
        if (id == null) db.Procedures.Add(p);
        await db.SaveChangesAsync();
        return p.Id;
    }

    /// <summary>המספר הסידורי הבא. בנוהל כללי משווים לפי המספרים המובילים, כי לתכנים של מחלקות שונות יכול להיות אותו מספר.</summary>
    private async Task<int> NextSerialAsync(int id, ProcedureInput i, bool general)
    {
        var others = db.Procedures.Where(x => x.Id != id && x.Topic1Id == i.Topic1Id);
        if (!general)
            return 1 + (await others.Where(x => x.Topic2Id == i.Topic2Id && x.Topic3Id == i.Topic3Id).MaxAsync(x => (int?)x.SerialNumber) ?? 0);
        var codes = await db.Topics.AsNoTracking().ToDictionaryAsync(t => t.Id, t => t.Code);
        string Code(int? topic) => topic is int t ? codes[t] : "00";
        return 1 + (await others.Select(x => new { x.Topic2Id, x.Topic3Id, x.SerialNumber }).ToListAsync())
            .Where(x => Code(x.Topic2Id) == Code(i.Topic2Id) && Code(x.Topic3Id) == Code(i.Topic3Id)).Select(x => x.SerialNumber).DefaultIfEmpty(0).Max();
    }

    private async Task ValidateAsync(ProcedureInput i, Procedure p)
    {
        if (string.IsNullOrWhiteSpace(i.Name) || i.Name.Trim().Length > 100) throw new AppException("יש להזין שם נוהל, עד 100 תווים.");
        if (i.ExpirationDate < i.EffectiveDate) throw new AppException("תאריך התפוגה מוקדם מתחילת התוקף.");
        if (!Enum.IsDefined(i.Type)) throw new AppException("יש לבחור סוג.");
        // כל שדות הטקסט הם חובה, חוץ מהגדרות. בודקים אחרי הניקוי, כדי שתוכן שיוסר בשמירה לא ייחשב כמילוי
        var empty = Rules.EmptyTextFields(RichText.Clean(i.General), RichText.Clean(i.Purpose),
            RichText.Clean(i.Responsibility), RichText.Clean(i.AppliesTo), RichText.Clean(i.Process));
        if (empty.Count > 0) throw new AppException("יש למלא את כל שדות החובה של הנוהל. חסר: " + string.Join(", ", empty) + ".");

        if (i.VideoSummary?.Trim().Length > 1000) throw new AppException("הסיכום שמעל הסרטון ארוך מ־1,000 תווים.");

        async Task Topic(int? id, int? parent, int? current, string what)
        {
            if (id == null) return;
            var t = await db.Topics.FindAsync(id.Value);
            // תחת מחלקת כללי אפשר לבחור תוכן של כל מחלקה
            var fits = t != null && (t.ParentId == parent || t.Level == 2 && parent != null && await db.Topics.AnyAsync(x => x.Id == parent && x.IsGeneral));
            if (t == null || !fits) throw new AppException(what + " אינו שייך לרמה שמעליו.");
            if (!t.IsActive && id != current) throw new AppException(what + " אינו פעיל.");
        }
        if (i.Topic3Id != null && i.Topic2Id == null) throw new AppException("אי אפשר לבחור תת תוכן בלי תוכן.");
        await Topic(i.Topic1Id, null, p.Topic1Id, "נושא המחלקה");
        await Topic(i.Topic2Id, i.Topic1Id, p.Topic2Id, "התוכן שנבחר");
        await Topic(i.Topic3Id, i.Topic2Id, p.Topic3Id, "תת התוכן שנבחר");

        for (var n = 0; n < i.Questions.Count; n++)
        {
            var q = i.Questions[n];
            if (string.IsNullOrWhiteSpace(q.Text) || q.Text.Length > 500) throw new AppException($"שאלה {n + 1}: חסר נוסח, או שהוא ארוך מ־500 תווים.");
            if (q.Options.Count < 2 || q.Options.Any(o => string.IsNullOrWhiteSpace(o.Text) || o.Text.Length > 500)) throw new AppException($"שאלה {n + 1}: צריך לפחות שתי תשובות, ואף תשובה לא יכולה להיות ריקה.");
            if (q.Options.Count(o => o.IsCorrect) != 1) throw new AppException($"שאלה {n + 1}: צריך לסמן תשובה נכונה אחת.");
        }
        if (i.Questions.Count == 0 && Rules.RequiresQuiz(i.Type, i.NoQuiz) && p.Id != 0 && await db.Assignments.AnyAsync(a => a.ProcedureId == p.Id && (a.Status == AssignmentStatus.Open || a.Status == AssignmentStatus.Failed)))
            throw new AppException("יש עובדים שעדיין לא השלימו את הנוהל, ובהדרכה ובלומדה צריך שאלון, או סימון שאין בו צורך.");
    }

    /// <summary>מחלקה חייבת להיות נושא ברמה 1, פעיל או כזה שכבר נבחר. במחלקה שלא כולה נבחרה צריך לפחות עובד אחד ממנה.</summary>
    private async Task SetAudienceAsync(Procedure p, List<AudienceInput> audience)
    {
        if (audience.GroupBy(a => a.DepartmentId).Any(g => g.Count() > 1)) throw new AppException("מחלקה נבחרה פעמיים בקהל היעד.");
        var ids = audience.Select(a => a.DepartmentId).ToList();
        var current = p.Departments.Select(d => d.DepartmentId).ToHashSet();
        var departments = await db.Topics.Where(t => ids.Contains(t.Id) && t.ParentId == null).ToDictionaryAsync(t => t.Id);
        var picked = audience.SelectMany(a => a.UserIds ?? []).Distinct().ToList();
        var users = await db.Users.Where(u => picked.Contains(u.Id)).ToListAsync();
        var oldRecipients = p.Recipients.Select(u => u.Id).ToHashSet();

        var rows = new List<ProcedureDepartment>();
        var recipients = new List<User>();
        foreach (var a in audience)
        {
            if (!departments.TryGetValue(a.DepartmentId, out var t)) throw new AppException("אחת המחלקות שנבחרו אינה קיימת.");
            if (!t.IsActive && !current.Contains(t.Id)) throw new AppException($"המחלקה {t.Name} אינה פעילה.");
            if (t.IsGeneral && !current.Contains(t.Id)) throw new AppException($"כדי לשלוח לכל המחלקות בוחרים \"כל העובדים\" בקהל היעד.");
            if (a.UserIds != null)
            {
                // עובד שעבר מחלקה או הושבת אינו נשמר, אלא אם כבר היה בחירה קיימת ועדיין שייך למחלקה
                var chosen = users.Where(u => a.UserIds.Contains(u.Id) && u.DepartmentId == t.Id && (u.IsActive || oldRecipients.Contains(u.Id))).ToList();
                if (chosen.Count == 0) throw new AppException($"במחלקה {t.Name} צריך לבחור לפחות עובד אחד, או לשלוח לכל עובדי המחלקה.");
                recipients.AddRange(chosen);
            }
            rows.Add(new ProcedureDepartment { DepartmentId = t.Id, AllEmployees = a.UserIds == null });
        }
        p.Departments.RemoveAll(d => !rows.Any(x => x.DepartmentId == d.DepartmentId));
        foreach (var x in rows)
        {
            var d = p.Departments.FirstOrDefault(d => d.DepartmentId == x.DepartmentId);
            if (d == null) p.Departments.Add(x); else d.AllEmployees = x.AllEmployees;
        }
        p.Recipients.RemoveAll(u => !recipients.Any(x => x.Id == u.Id));
        p.Recipients.AddRange(recipients.Where(x => !p.Recipients.Any(u => u.Id == x.Id)));
    }

    private static List<QuestionDto> ToDto(IEnumerable<Question> qs) => qs.OrderBy(q => q.Order)
        .Select(q => new QuestionDto(q.Text, q.Options.OrderBy(o => o.Order).Select(o => new OptionDto(o.Text, o.IsCorrect)).ToList())).ToList();

    private static bool Same(List<QuestionDto> a, List<QuestionDto> b) => a.Count == b.Count &&
        a.Zip(b).All(x => x.First.Text == x.Second.Text.Trim() && x.First.Options.SequenceEqual(x.Second.Options.Select(o => o with { Text = o.Text.Trim() })));

    // ---------- קבצים ----------

    public async Task<FileDto> AddFileAsync(int id, FileKind kind, string fileName, Stream content, long size)
    {
        var p = await LoadAsync(id);
        fileName = Path.GetFileName(fileName);
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (!(kind == FileKind.Video ? VideoTypes : AttachmentTypes).Contains(ext))
            throw new AppException(kind == FileKind.Video ? "אפשר להעלות סרטון MP4 או WebM." : "סוג הקובץ אינו נתמך.");
        if (fileName.Length > 255) throw new AppException("שם הקובץ ארוך מדי.");
        new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider().TryGetContentType(fileName, out var type);
        type ??= "application/octet-stream";

        var key = $"{Guid.NewGuid():N}{ext}";
        await storage.SaveAsync(key, content, type, fileName);
        var replaced = kind == FileKind.Video ? p.Files.Where(f => f.Kind == FileKind.Video).ToList() : [];
        replaced.ForEach(f => p.Files.Remove(f));
        var file = new ProcedureFile { Kind = kind, FileName = fileName, ContentType = type, StorageKey = key, Size = size };
        p.Files.Add(file);
        await db.SaveChangesAsync();
        foreach (var f in replaced) await storage.DeleteAsync(f.StorageKey);
        return new(file.Id, file.Kind, file.FileName, file.Size);
    }

    public async Task DeleteFileAsync(int id, int fileId)
    {
        var p = await LoadAsync(id);
        var f = p.Files.FirstOrDefault(x => x.Id == fileId) ?? throw AppException.NotFound("הקובץ");
        p.Files.Remove(f);
        await db.SaveChangesAsync();
        await storage.DeleteAsync(f.StorageKey);
    }

    /// <summary>עובד רואה קבצים של נהלים שבספרייה ושל הדרכות שנשלחו אליו.</summary>
    public async Task<(ProcedureFile File, Stream Content)> OpenFileAsync(int fileId, CurrentUser me)
    {
        var f = await db.ProcedureFiles.AsNoTracking().FirstOrDefaultAsync(x => x.Id == fileId) ?? throw AppException.NotFound("הקובץ");
        await RequireReadAsync(f.ProcedureId, me);
        return (f, await storage.OpenAsync(f.StorageKey));
    }

    public string? FileUrl(ProcedureFile f) => storage.UrlOf(f.StorageKey);

    public async Task RequireReadAsync(int procedureId, CurrentUser me)
    {
        if (me.IsManager || await db.Assignments.AnyAsync(a => a.ProcedureId == procedureId && a.UserId == me.Id)) return;
        var p = await db.Procedures.AsNoTracking().FirstOrDefaultAsync(x => x.Id == procedureId);
        if (p == null || !Rules.InLibrary(p, clock.Today)) throw AppException.NotFound("הנוהל");
    }

    // ---------- מעקב ----------

    public async Task<List<TrackingRow>> TrackingAsync(int id)
    {
        var rows = await db.Assignments.AsNoTracking().Include(a => a.User!.Department).Include(a => a.Procedure).Where(a => a.ProcedureId == id).ToListAsync();
        var ids = rows.Select(r => r.Id).ToList();
        var failed = (await db.OutgoingMails.Where(m => m.AssignmentId != null && m.Failed && ids.Contains(m.AssignmentId.Value)).Select(m => m.AssignmentId!.Value).ToListAsync()).ToHashSet();
        return rows.OrderByDescending(a => a.Cycle).ThenBy(a => a.Status == AssignmentStatus.Passed).ThenBy(a => a.User!.FullName)
            .Select(a => new TrackingRow(a.Id, a.User!.FullName, a.User.Email, a.User.Department?.Name, a.Cycle, a.SentAt, a.Status, a.CorrectAnswers,
                a.TotalQuestions, a.Attempts, a.CompletedAt, a.ReminderCount, a.LastReminderAt, failed.Contains(a.Id), Rules.RenewalDate(a.Procedure!.Type, a.CompletedAt))).ToList();
    }
}
