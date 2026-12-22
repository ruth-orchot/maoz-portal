using ClosedXML.Excel;
using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;
using System.Net.Mail;

namespace BLL;

public class UserService(MaozDbContext db, Clock clock, AuthService auth, DispatchService dispatch)
{
    private const int MaxRows = 5000;

    public Task<List<UserDto>> ListAsync() => db.Users.OrderBy(u => u.FullName).Select(u => new UserDto(u.Id, u.FullName, u.Email, u.DepartmentId,
        u.Department!.Name, u.IsNewEmployee, u.IsManager, u.IsActive, u.PasswordHash != null,
        // רק הסבב האחרון של כל נוהל
        db.Assignments.Count(a => a.UserId == u.Id && a.Status == AssignmentStatus.Passed && !db.Assignments.Any(b => b.UserId == u.Id && b.ProcedureId == a.ProcedureId && b.Cycle > a.Cycle)),
        db.Assignments.Count(a => a.UserId == u.Id && !db.Assignments.Any(b => b.UserId == u.Id && b.ProcedureId == a.ProcedureId && b.Cycle > a.Cycle)))).ToListAsync();

    public Task<List<UserHistoryRow>> HistoryAsync(int id) => db.Assignments.Where(a => a.UserId == id).OrderByDescending(a => a.SentAt)
        .Select(a => new UserHistoryRow(a.Procedure!.Name, a.Cycle, a.SentAt, a.Status, a.CorrectAnswers, a.TotalQuestions, a.CompletedAt)).ToListAsync();

    public async Task<UserSaved> SaveAsync(int? id, UserInput i, CurrentUser me)
    {
        var email = AuthService.Normalize(i.Email);
        if (string.IsNullOrWhiteSpace(i.FullName) || i.FullName.Trim().Length > 100) throw new AppException("יש להזין שם מלא, עד 100 תווים.");
        if (!ValidEmail(email)) throw new AppException("כתובת המייל אינה תקינה.");
        if (await db.Users.AnyAsync(u => u.Email == email && u.Id != id)) throw new AppException("כבר קיים עובד עם המייל הזה.");
        var u = id == null ? new User { CreatedAt = clock.Now } : await db.Users.FindAsync(id.Value) ?? throw AppException.NotFound("העובד");
        if (!await db.Topics.AnyAsync(t => t.Id == i.DepartmentId && t.ParentId == null && (t.IsActive && !t.IsGeneral || t.Id == u.DepartmentId))) throw new AppException("יש לבחור מחלקה פעילה.");
        if (id == me.Id && (!i.IsManager || !i.IsActive)) throw new AppException("אי אפשר להסיר מעצמך את הרשאת הניהול או להשבית את עצמך.");

        var assignNow = i.IsNewEmployee && i.IsActive && (id == null || !u.IsNewEmployee || !u.IsActive || u.DepartmentId != i.DepartmentId);
        (u.FullName, u.Email, u.DepartmentId, u.IsNewEmployee, u.IsManager, u.IsActive) = (i.FullName.Trim(), email, i.DepartmentId, i.IsNewEmployee, i.IsManager, i.IsActive);
        if (id == null) db.Users.Add(u);
        if (i.SendInvitation && u.IsActive) auth.Invite(u);
        await db.SaveChangesAsync();
        return new(u.Id, assignNow ? await dispatch.AssignNewEmployeeAsync(u) : 0);
    }

    public async Task InviteAsync(int id)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.IsActive) ?? throw AppException.NotFound("העובד");
        auth.Invite(u);
        await db.SaveChangesAsync();
    }

    // ---------- ייבוא מאקסל ----------

    public static byte[] Template(IEnumerable<string> departments)
    {
        using var wb = new XLWorkbook();
        var s = wb.AddWorksheet("עובדים");
        s.RightToLeft = true;
        string[] heads = ["שם", "מייל", "מחלקה", "עובד חדש"];
        for (var c = 0; c < heads.Length; c++) s.Cell(1, c + 1).Value = heads[c];
        s.Row(1).Style.Font.Bold = true;
        s.Columns(1, 4).Width = 26;
        s.Range("D2:D2000").CreateDataValidation().List("\"כן,לא\"", true);
        var list = wb.AddWorksheet("מחלקות");
        list.RightToLeft = true;
        var r = 1;
        foreach (var name in departments) list.Cell(r++, 1).Value = name;
        if (r > 1) s.Range("C2:C2000").CreateDataValidation().List(list.Range(1, 1, r - 1, 1), true);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    public async Task<List<ImportRow>> PreviewAsync(Stream xlsx)
    {
        XLWorkbook wb;
        try { wb = new XLWorkbook(xlsx); }
        catch (Exception) { throw new AppException("לא הצלחנו לקרוא את הקובץ. צריך קובץ אקסל מסוג xlsx."); }
        using (wb)
        {
            var used = wb.Worksheets.First().RangeUsed() ?? throw new AppException("הקובץ ריק.");
            var heads = used.FirstRow().Cells().ToDictionary(c => c.Address.ColumnNumber, c => c.GetString().Trim());
            int Col(params string[] names) => heads.FirstOrDefault(h => names.Contains(h.Value)).Key is var k and > 0 ? k
                : throw new AppException($"חסרה בקובץ העמודה \"{names[0]}\".");
            int name = Col("שם", "שם מלא", "שם עובד"), mail = Col("מייל", "כתובת מייל", "אימייל"), department = Col("מחלקה", "סיווג"), isNew = Col("עובד חדש", "חדש");
            var rows = used.RowsUsed().Skip(1).Select(r => r.WorksheetRow()).Select(r => new ImportRow(r.RowNumber(), r.Cell(name).GetString().Trim(),
                    AuthService.Normalize(r.Cell(mail).GetString()), r.Cell(department).GetString().Trim(), r.Cell(isNew).GetString().Trim(), null))
                .Where(r => r.FullName + r.Email + r.Department != "").ToList();
            if (rows.Count > MaxRows) throw new AppException($"אפשר לייבא עד {MaxRows} עובדים בקובץ אחד.");
            return await ValidateAsync(rows);
        }
    }

    public async Task<ImportResult> ImportAsync(ImportInput i)
    {
        if (i.Rows.Count > MaxRows) throw new AppException($"אפשר לייבא עד {MaxRows} עובדים בבת אחת.");
        var rows = await ValidateAsync(i.Rows);
        var departments = await ActiveDepartmentsAsync();
        var users = rows.Where(r => r.Error == null).Select(r => new User
        {
            FullName = r.FullName, Email = r.Email, DepartmentId = departments[r.Department], IsNewEmployee = r.IsNew == "כן", CreatedAt = clock.Now
        }).ToList();
        db.Users.AddRange(users);
        if (i.SendInvitation) users.ForEach(auth.Invite);
        await db.SaveChangesAsync();
        var assigned = 0;
        foreach (var u in users) assigned += await dispatch.AssignNewEmployeeAsync(u);
        return new(users.Count, assigned, rows.Where(r => r.Error != null).ToList());
    }

    private async Task<List<ImportRow>> ValidateAsync(List<ImportRow> rows)
    {
        var known = (await db.Users.Select(u => u.Email).ToListAsync()).ToHashSet();
        var departments = await ActiveDepartmentsAsync();
        var seen = new HashSet<string>();
        return rows.Select(r =>
        {
            r = r with { Email = AuthService.Normalize(r.Email), FullName = (r.FullName ?? "").Trim() };
            var error = r.FullName == "" || r.FullName.Length > 100 ? "חסר שם, או שהוא ארוך מדי"
                : !ValidEmail(r.Email) ? "כתובת מייל לא תקינה"
                : known.Contains(r.Email) ? "העובד כבר קיים במערכת"
                : !seen.Add(r.Email) ? "המייל מופיע פעמיים בקובץ"
                : !departments.ContainsKey(r.Department ?? "") ? "מחלקה לא מוכרת"
                : r.IsNew is not ("כן" or "לא") ? "בעמודת עובד חדש יש לכתוב כן או לא" : null;
            return r with { Error = error };
        }).ToList();
    }

    /// <summary>מחלקות פעילות לפי שם, בלי מחלקת כללי שאין בה עובדים. אם שתי מחלקות באותו שם, נבחרת הראשונה.</summary>
    private async Task<Dictionary<string, int>> ActiveDepartmentsAsync() =>
        (await db.Topics.Where(t => t.ParentId == null && t.IsActive && !t.IsGeneral).OrderBy(t => t.Id).ToListAsync())
            .GroupBy(t => t.Name.Trim()).ToDictionary(g => g.Key, g => g.First().Id);

    private static bool ValidEmail(string e) => e.Length is > 0 and <= 200 && MailAddress.TryCreate(e, out var a) && a.Address == e && a.Host.Contains('.');
}
