using BLL;
using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace WebApi;

public static class FilesLimit { public const long Bytes = 1L << 30; } // 1GB

/// <summary>ההרשאה היחידה במערכת: מנהל או לא.</summary>
public static class Roles
{
    public const string Manager = "Manager";
    public static string Of(User u) => u.IsManager ? Manager : "Employee";
}

public static class Startup
{
    /// <summary>מעדכן את מבנה מסד הנתונים, ובהרצה הראשונה יוצר את מנהל המערכת.</summary>
    public static async Task PrepareAsync(WebApplication app)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<MaozDbContext>();
        var opt = scope.ServiceProvider.GetRequiredService<IOptions<AppOptions>>().Value;
        await db.Database.MigrateAsync();
        if (await db.Users.AnyAsync()) return;
        if (string.IsNullOrWhiteSpace(opt.FirstAdminEmail))
        {
            app.Logger.LogWarning("אין משתמשים במערכת. יש להגדיר App:FirstAdminEmail ולהפעיל מחדש.");
            return;
        }
        // הסיווגים שהוזכרו בהתכתבות; את השאר מוסיפים במסך העובדים
        var office = new Classification { Name = "מטה" };
        db.Classifications.AddRange(office, new Classification { Name = "הוספיס" });
        var admin = new User
        {
            FullName = opt.FirstAdminName, Email = AuthService.Normalize(opt.FirstAdminEmail), Classification = office,
            IsManager = true, CreatedAt = app.Services.GetRequiredService<Clock>().Now
        };
        db.Users.Add(admin);
        scope.ServiceProvider.GetRequiredService<AuthService>().Invite(admin);
        await db.SaveChangesAsync();
    }
}

public class MailWorker(IServiceScopeFactory scopes, ILogger<MailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        while (await timer.WaitForNextTickAsync(ct))
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MailSender>().SendPendingAsync(ct);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "שגיאה בתור המיילים"); }
    }
}

/// <summary>בודק כל רבע שעה, בשעות היום, אם הגיע מועד של חידוש שנתי או של תזכורת.</summary>
public class ScheduleWorker(IServiceScopeFactory scopes, Clock clock, ILogger<ScheduleWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(15));
        do
            try
            {
                if (clock.Now.Hour is < 8 or >= 19) continue;
                using var scope = scopes.CreateScope();
                var d = scope.ServiceProvider.GetRequiredService<DispatchService>();
                await d.FinishOnboardingAsync();
                var sent = await d.RunScheduledAsync();
                var reminded = await d.RunRemindersAsync();
                if (sent + reminded > 0) log.LogInformation("נשלחו {Sent} הדרכות ו־{Reminded} תזכורות", sent, reminded);
            }
            catch (Exception ex) when (!ct.IsCancellationRequested) { log.LogError(ex, "שגיאה בשליחה המתוזמנת"); }
        while (await timer.WaitForNextTickAsync(ct));
    }
}
