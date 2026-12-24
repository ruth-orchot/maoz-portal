using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BLL;

/// <summary>כל מה שקשור לשליחת הדרכות ותזכורות. כל הפעולות בטוחות להרצה חוזרת.</summary>
public class DispatchService(MaozDbContext db, Clock clock, MailQueue mail, ILogger<DispatchService> log)
{
    private IQueryable<Procedure> Full => db.Procedures.Include(p => p.Departments).Include(p => p.Recipients).Include(p => p.Questions).AsSplitQuery();

    /// <summary>השליחה הראשונה של הנוהל, ידנית. מכאן והלאה RunScheduledAsync ממשיך לבד.</summary>
    public async Task<int> SendNowAsync(int procedureId)
    {
        var p = await Full.FirstOrDefaultAsync(x => x.Id == procedureId) ?? throw AppException.NotFound("הנוהל");
        if (!Rules.InForce(p, clock.Today)) throw new AppException("הנוהל אינו בתוקף היום, ולכן אי אפשר לשלוח אותו.");
        var missing = Rules.Missing(p);
        if (missing.Count > 0) throw new AppException("לפני השליחה צריך להשלים: " + string.Join(", ", missing) + ".");
        var n = await AssignAsync(p, await AudienceAsync(p));
        p.LastSentAt = clock.Now;
        await db.SaveChangesAsync();
        return n;
    }

    /// <summary>לכל נוהל שכבר נשלח פעם: שולח לעובדים שטרם קיבלו אותו, ולמי שהגיע המועד האישי שלו לחידוש.</summary>
    public async Task<int> RunScheduledAsync()
    {
        var today = clock.Today;
        var list = await Full.Where(p => p.LastSentAt != null && p.EffectiveDate <= today && p.ExpirationDate >= today).ToListAsync();
        var total = 0;
        foreach (var p in list)
        {
            if (Rules.Missing(p).Count > 0)
            {
                log.LogWarning("נוהל {Id} אינו מלא, ולכן לא נשלח", p.Id);
                continue;
            }
            var n = await AssignAsync(p, await AudienceAsync(p));
            if (n == 0) continue;
            total += n;
            p.LastSentAt = clock.Now;
            await db.SaveChangesAsync();
        }
        return total;
    }

    /// <summary>עובד חדש מקבל בקליטה את ההדרכות לעובד חדש ואת כל התכנים השנתיים שמיועדים לו.</summary>
    public async Task<int> AssignNewEmployeeAsync(User u)
    {
        if (!u.IsActive || !u.IsNewEmployee) return 0;
        var today = clock.Today;
        var list = await Full.Where(p => p.EffectiveDate <= today && p.ExpirationDate >= today
            && (!p.Departments.Any() || p.Departments.Any(d => d.DepartmentId == u.DepartmentId))).ToListAsync();
        var n = 0;
        // נוהל בלי שאלון יכול להיות טיוטה שהשאלון שלה עוד לא נכתב, ולכן הוא מגיע לעובד חדש רק אחרי שנשלח פעם ידנית.
        // בהדרכה ובלומדה הכותב סימן במפורש שאין צורך בשאלון, ולכן אין מה להמתין
        foreach (var p in list.Where(p => Rules.Reaches(p, u) && Rules.Missing(p).Count == 0 && (p.Questions.Count > 0 || p.NoQuiz || p.LastSentAt != null)))
            n += await AssignAsync(p, [u]);
        await db.SaveChangesAsync();
        return n;
    }

    /// <summary>עובד שעבר את כל ההדרכות לעובד חדש שנשלחו אליו כבר אינו עובד חדש. בלי userId נבדקים כולם.</summary>
    public async Task<int> FinishOnboardingAsync(int? userId = null)
    {
        var today = clock.Today;
        var done = await db.Users.Where(u => u.IsActive && u.IsNewEmployee && (userId == null || u.Id == userId)
            && db.Assignments.Any(a => a.UserId == u.Id && a.Procedure!.Type == ProcedureType.NewEmployee && a.Status == AssignmentStatus.Passed)
            && !db.Assignments.Any(a => a.UserId == u.Id && a.Procedure!.Type == ProcedureType.NewEmployee && (a.Status == AssignmentStatus.Open || a.Status == AssignmentStatus.Failed)
                && a.Procedure.EffectiveDate <= today && a.Procedure.ExpirationDate >= today)).ToListAsync();
        done.ForEach(u => u.IsNewEmployee = false);
        await db.SaveChangesAsync();
        return done.Count;
    }

    /// <summary>תזכורת שבועית לתכנים השנתיים, רק אחרי שעבר חודש מהקבלה ועד שהעובד עובר.</summary>
    public async Task<int> RunRemindersAsync()
    {
        var today = clock.Today;
        var before = clock.Now.Date.AddDays(1 - Rules.ReminderDays);
        var receivedBefore = clock.Now.Date.AddMonths(-1).AddDays(1);
        var list = await OpenAssignments().Where(a => a.Procedure!.Type != ProcedureType.NewEmployee
            && a.Procedure.EffectiveDate <= today && a.Procedure.ExpirationDate >= today
            && a.SentAt < receivedBefore && (a.LastReminderAt == null || a.LastReminderAt < before)).ToListAsync();
        return await RemindAsync(list);
    }

    public async Task<int> RemindNowAsync(int procedureId) =>
        await RemindAsync(await OpenAssignments().Where(a => a.ProcedureId == procedureId).ToListAsync());

    private IQueryable<Assignment> OpenAssignments() => db.Assignments.Include(a => a.User).Include(a => a.Procedure!.Questions)
        .Where(a => (a.Status == AssignmentStatus.Open || a.Status == AssignmentStatus.Failed) && a.User!.IsActive);

    private async Task<int> RemindAsync(List<Assignment> list)
    {
        foreach (var a in list)
        {
            mail.Reminder(a, a.User!, a.Procedure!);
            a.LastReminderAt = clock.Now;
            a.ReminderCount++;
        }
        await db.SaveChangesAsync();
        return list.Count;
    }

    private async Task<List<User>> AudienceAsync(Procedure p)
    {
        var departments = p.Departments.Select(d => (int?)d.DepartmentId).ToList();
        var users = await db.Users.Where(u => u.IsActive && (departments.Count == 0 || departments.Contains(u.DepartmentId))
            && (p.Type != ProcedureType.NewEmployee || u.IsNewEmployee)).ToListAsync();
        return users.Where(u => Rules.Reaches(p, u)).ToList();
    }

    /// <summary>פותח הדרכה למי שטרם קיבל, ולמי שהגיע מועד החידוש שלו. הדרכה שעדיין פתוחה נשארת כמו שהיא.</summary>
    private async Task<int> AssignAsync(Procedure p, List<User> users)
    {
        var last = (await db.Assignments.Where(a => a.ProcedureId == p.Id).Select(a => new { a.UserId, a.Cycle, a.Status, a.CompletedAt }).ToListAsync())
            .GroupBy(a => a.UserId).ToDictionary(g => g.Key, g => g.MaxBy(a => a.Cycle)!);
        var created = new List<(Assignment A, User U, DateTime? Previous)>();
        foreach (var u in users)
        {
            var prev = last.GetValueOrDefault(u.Id);
            if (prev != null && (prev.Status != AssignmentStatus.Passed || !(Rules.RenewalDate(p.Type, prev.CompletedAt) <= clock.Today))) continue;
            created.Add((new Assignment { ProcedureId = p.Id, UserId = u.Id, Cycle = (prev?.Cycle ?? 0) + 1, SentAt = clock.Now }, u, prev?.CompletedAt));
        }
        if (created.Count == 0) return 0;
        // טרנזקציה: או שגם ההדרכה וגם המייל נרשמים, או ששניהם לא
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        db.Assignments.AddRange(created.Select(c => c.A));
        await db.SaveChangesAsync();
        foreach (var (a, u, previous) in created) mail.Training(a, u, p, previous);
        await db.SaveChangesAsync();
        if (tx != null) await tx.CommitAsync();
        return created.Count;
    }
}
