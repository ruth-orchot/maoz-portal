using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace BLL;

/// <summary>כל מה שקשור לשליחת הדרכות ותזכורות. כל הפעולות בטוחות להרצה חוזרת.</summary>
public class DispatchService(MaozDbContext db, Clock clock, MailQueue mail, ILogger<DispatchService> log)
{
    private IQueryable<Procedure> Full => db.Procedures.Include(p => p.Audience).Include(p => p.Questions).AsSplitQuery();

    public static DateOnly? AnnualDate(Procedure p, int year) =>
        p.Type == ProcedureType.Annual && p.AnnualMonth is int m && p.AnnualDay is int d ? new DateOnly(year, m, d) : null;

    public static DateOnly? NextAnnualDate(Procedure p, DateOnly today) =>
        AnnualDate(p, today.Year) is DateOnly d ? (d > today ? d : AnnualDate(p, today.Year + 1)) : null;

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

    /// <summary>נוהל שנתי אוטומטי נשלח כשהגיע מועדו. אם השרת היה כבוי באותו יום, הוא יישלח בהפעלה הבאה.</summary>
    public async Task<int> RunScheduledAsync()
    {
        var today = clock.Today;
        var list = await Full.Where(p => p.Type == ProcedureType.Annual && p.AutoSend && p.EffectiveDate <= today && p.ExpirationDate >= today
            && (p.LastAutoYear == null || p.LastAutoYear < today.Year)).ToListAsync();
        var total = 0;
        foreach (var p in list)
        {
            var due = AnnualDate(p, today.Year);
            if (due == null || due > today || due < p.ScheduleSetOn) continue;
            if (Rules.Missing(p).Count > 0)
            {
                log.LogWarning("נוהל {Id} הגיע למועד השליחה אך אינו מלא, ולכן לא נשלח", p.Id);
                continue;
            }
            total += await AssignAsync(p, await AudienceAsync(p));
            p.LastAutoYear = today.Year;
            p.LastSentAt = clock.Now;
            await db.SaveChangesAsync();
        }
        return total;
    }

    /// <summary>עובד חדש מקבל בקליטה את השנתיים שמתאימים לו, את ההדרכות לעובד חדש, ואת החד פעמיים שסומנו לעובדים עתידיים.</summary>
    public async Task<int> AssignNewEmployeeAsync(User u)
    {
        if (!u.IsActive || !u.IsNewEmployee) return 0;
        var today = clock.Today;
        var list = await Full.Where(p => p.EffectiveDate <= today && p.ExpirationDate >= today
            && (p.Type != ProcedureType.OneTime || (p.SendToFutureEmployees && p.LastSentAt != null))
            && (!p.Audience.Any() || p.Audience.Any(c => c.Id == u.ClassificationId))).ToListAsync();
        var n = 0;
        foreach (var p in list.Where(p => Rules.Missing(p).Count == 0))
            n += await AssignAsync(p, [u]);
        await db.SaveChangesAsync();
        return n;
    }

    /// <summary>תזכורת שבועית לנהלים שנתיים, עד שהעובד עובר.</summary>
    public async Task<int> RunRemindersAsync()
    {
        var today = clock.Today;
        var before = clock.Now.Date.AddDays(1 - Rules.ReminderDays);
        var list = await OpenAssignments().Where(a => a.Procedure!.Type == ProcedureType.Annual
            && a.Procedure.EffectiveDate <= today && a.Procedure.ExpirationDate >= today
            && (a.LastReminderAt ?? a.SentAt) < before).ToListAsync();
        return await RemindAsync(list);
    }

    public async Task<int> RemindNowAsync(int procedureId) =>
        await RemindAsync(await OpenAssignments().Where(a => a.ProcedureId == procedureId).ToListAsync());

    private IQueryable<Assignment> OpenAssignments() => db.Assignments.Include(a => a.User).Include(a => a.Procedure)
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

    private Task<List<User>> AudienceAsync(Procedure p)
    {
        var ids = p.Audience.Select(c => c.Id).ToList();
        return db.Users.Where(u => u.IsActive && (ids.Count == 0 || ids.Contains(u.ClassificationId))
            && (p.Type != ProcedureType.NewEmployee || u.IsNewEmployee)).ToListAsync();
    }

    private async Task<int> AssignAsync(Procedure p, List<User> users)
    {
        var cycle = p.Type == ProcedureType.Annual ? clock.Today.Year : 0;
        var existing = await db.Assignments.Where(a => a.ProcedureId == p.Id).ToListAsync();
        var have = existing.Where(a => a.Cycle == cycle).Select(a => a.UserId).ToHashSet();
        var created = new List<(Assignment A, User U)>();
        foreach (var u in users.Where(u => !have.Contains(u.Id)))
        {
            // מחזור חדש מחליף את הקודם, כדי שלא יישארו לעובד שתי הדרכות פתוחות על אותו נוהל
            foreach (var old in existing.Where(a => a.UserId == u.Id && a.Cycle < cycle && (a.Status is AssignmentStatus.Open or AssignmentStatus.Failed)))
                old.Status = AssignmentStatus.Superseded;
            created.Add((new Assignment { ProcedureId = p.Id, UserId = u.Id, Cycle = cycle, SentAt = clock.Now }, u));
        }
        if (created.Count == 0) return 0;
        // טרנזקציה: או שגם ההדרכה וגם המייל נרשמים, או ששניהם לא
        await using var tx = db.Database.CurrentTransaction == null ? await db.Database.BeginTransactionAsync() : null;
        db.Assignments.AddRange(created.Select(c => c.A));
        await db.SaveChangesAsync();
        foreach (var (a, u) in created) mail.Training(a, u, p);
        await db.SaveChangesAsync();
        if (tx != null) await tx.CommitAsync();
        return created.Count;
    }
}
