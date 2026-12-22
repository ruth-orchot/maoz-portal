using System.Net;
using DAL;
using Entity;
using MailKit.Net.Smtp;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace BLL;

/// <summary>מנסח מיילים ומכניס אותם לתור. השמירה נעשית יחד עם הפעולה שיצרה אותם.</summary>
public class MailQueue(MaozDbContext db, Clock clock, IOptions<AppOptions> app)
{
    private string Url(string path) => app.Value.BaseUrl.TrimEnd('/') + path;
    private static string H(string s) => WebUtility.HtmlEncode(s);

    /// <param name="previous">מתי העובד השלים את הסבב הקודם. ריק בפעם הראשונה.</param>
    public void Training(Assignment a, User u, Procedure p, DateTime? previous) => Add(u.Email, (previous == null ? "הדרכה חדשה: " : "חידוש שנתי: ") + p.Name, $"שלום {H(u.FullName)},",
        (previous is DateTime d ? $"ההדרכה \"{H(p.Name)}\", שהשלמת בתאריך {d:dd/MM/yyyy}, נפתחה לך לחידוש שנתי. יש להשלים אותה עד {d.AddYears(1):dd/MM/yyyy}." : $"נשלחה אליך ההדרכה \"{H(p.Name)}\".") +
        (p.Questions.Count == 0 ? " יש לקרוא את הנוהל ולאשר את הקריאה." : $" יש ללמוד את הנוהל ולענות על {p.Questions.Count} שאלות. ציון עובר: {Rules.PassPercent}."),
        "כניסה להדרכה", "/training/" + a.Id, a.Id);

    /// <summary>דורש שהשאלות של הנוהל נטענו.</summary>
    public void Reminder(Assignment a, User u, Procedure p) => Add(u.Email, $"תזכורת: ההדרכה \"{p.Name}\" עדיין מחכה לך", $"שלום {H(u.FullName)},",
        $"ההדרכה \"{H(p.Name)}\", שנשלחה אליך בתאריך {a.SentAt:dd/MM/yyyy}, טרם הושלמה. " +
        (p.Questions.Count == 0 ? "יש לקרוא את הנוהל ולאשר את הקריאה." : $"יש ללמוד את הנוהל ולענות על השאלון. ציון עובר: {Rules.PassPercent}."),
        "כניסה להדרכה", "/training/" + a.Id, a.Id);

    public void Invitation(User u, string token) => Add(u.Email, "הזמנה לפורטל הנהלים של מעוז", $"שלום {H(u.FullName)},",
        "נפתח לך חשבון בפורטל הנהלים וההדרכות של מעוז. כדי להיכנס צריך לקבוע סיסמה. הקישור תקף ל־7 ימים, ואחר כך אפשר לבקש קישור חדש ממסך הכניסה.",
        "קביעת סיסמה", "/set-password#" + token);

    public void PasswordReset(User u, string token) => Add(u.Email, "קביעת סיסמה לפורטל הנהלים", $"שלום {H(u.FullName)},",
        "התקבלה בקשה לקביעת סיסמה. הקישור תקף לשעה אחת. אם לא ביקשת זאת, אפשר להתעלם מההודעה.", "קביעת סיסמה", "/set-password#" + token);

    public void LoginCode(User u, string code) => Add(u.Email, "קוד כניסה לפורטל הנהלים", $"שלום {H(u.FullName)},",
        $"קוד הכניסה שלך: <b style=\"font-size:24px;letter-spacing:3px\">{code}</b><br>הקוד תקף ל־10 דקות.", null, null);

    private void Add(string to, string subject, string greeting, string text, string? button, string? path, int? assignmentId = null)
    {
        var link = button == null ? "" :
            $"<p style=\"margin:24px 0\"><a href=\"{Url(path!)}\" style=\"background:#8c2db5;color:#fff;text-decoration:none;padding:12px 24px;border-radius:8px;display:inline-block\">{button}</a></p>";
        var body = $"""
            <div dir="rtl" style="font-family:Arial,sans-serif;font-size:16px;line-height:1.6;color:#2a1833;max-width:600px;margin:auto">
              <div style="text-align:center;padding:16px 0;border-bottom:3px solid #21bfd8"><img src="{Url("/assets/logo.png")}" width="190" alt="מעוז, רפואה מקצועית בגישה אנושית"></div>
              <p>{greeting}</p><p>{text}</p>{link}
              <p style="border-top:1px solid #e6dbec;padding-top:12px;color:#6b5a75;font-size:13px">המייל נשלח אוטומטית, אין להשיב אליו.<br>שירותי מעוז מוגשים בפריסה ארצית · זאב ז'בוטינסקי 61, פ"ת · 03-3788888</p>
            </div>
            """;
        db.OutgoingMails.Add(new OutgoingMail { To = to, Subject = subject, Body = body, AssignmentId = assignmentId, CreatedAt = clock.Now, NextAttemptAt = clock.Now });
    }
}

public interface IMailTransport { Task SendAsync(OutgoingMail mail, CancellationToken ct); }

public class SmtpTransport(IOptions<MailOptions> o) : IMailTransport
{
    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        var msg = new MimeMessage { Subject = mail.Subject, Body = new TextPart("html") { Text = mail.Body } };
        msg.From.Add(new MailboxAddress(o.Value.FromName, o.Value.From));
        msg.To.Add(MailboxAddress.Parse(mail.To));
        using var c = new SmtpClient();
        await c.ConnectAsync(o.Value.Host, o.Value.Port, MailKit.Security.SecureSocketOptions.StartTls, ct);
        if (o.Value.UserName != "") await c.AuthenticateAsync(o.Value.UserName, o.Value.Password, ct);
        await c.SendAsync(msg, ct);
        await c.DisconnectAsync(true, ct);
    }
}

public class FolderTransport(IOptions<MailOptions> o) : IMailTransport
{
    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        Directory.CreateDirectory(o.Value.Folder);
        await File.WriteAllTextAsync(Path.Combine(o.Value.Folder, $"{mail.CreatedAt:yyyyMMdd-HHmmss}-{mail.Id}.html"),
            $"<meta charset=\"utf-8\"><p dir=\"rtl\">אל: {WebUtility.HtmlEncode(mail.To)} | נושא: {WebUtility.HtmlEncode(mail.Subject)}</p><hr>{mail.Body}", ct);
    }
}

/// <summary>כמה זמן להמתין אחרי שהספק הודיע שהמכסה נוצלה. משותף לכל הסבבים.</summary>
public class MailPause { public DateTime Until { get; set; } }

public class MailSender(MaozDbContext db, Clock clock, IMailTransport transport, MailPause pause, ILogger<MailSender> log)
{
    private const int MaxAttempts = 6;

    public async Task<int> SendPendingAsync(CancellationToken ct = default)
    {
        var now = clock.Now;
        if (now < pause.Until) return 0;
        // קודי כניסה וקישורי סיסמה לפני הדרכות ותזכורות: הקוד תקף לזמן קצר
        var batch = await db.OutgoingMails.Where(m => m.SentAt == null && !m.Failed && m.NextAttemptAt <= now)
            .OrderBy(m => m.AssignmentId != null).ThenBy(m => m.Id).Take(10).ToListAsync(ct);
        foreach (var m in batch)
        {
            m.Attempts++;
            try
            {
                await transport.SendAsync(m, ct);
                m.SentAt = clock.Now;
                m.LastError = null;
            }
            catch (MailThrottledException ex)
            {
                m.Attempts--;
                pause.Until = clock.Now + ex.Wait;
                log.LogWarning("מכסת המיילים נוצלה. ממתינים {Seconds} שניות, והמיילים נשארים בתור", ex.Wait.TotalSeconds);
                break;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                log.LogWarning(ex, "שליחת מייל {Id} נכשלה (ניסיון {Attempt})", m.Id, m.Attempts);
                m.LastError = ex.Message[..Math.Min(500, ex.Message.Length)];
                m.Failed = m.Attempts >= MaxAttempts;
                m.NextAttemptAt = clock.Now.AddMinutes(Math.Pow(3, m.Attempts - 1));
            }
            // התוכן עשוי לכלול קוד או קישור כניסה, ולכן לא נשמר אחרי הטיפול
            if (m.SentAt != null || m.Failed) m.Body = "";
            await db.SaveChangesAsync(ct);
        }
        return batch.Count;
    }
}
