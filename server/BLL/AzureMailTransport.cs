using Azure;
using Azure.Communication.Email;
using Entity;
using Microsoft.Extensions.Options;

namespace BLL;

/// <summary>המכסה של ספק הדואר נגמרה לרגע. זו לא תקלה במייל עצמו, והוא נשאר בתור.</summary>
public class MailThrottledException(TimeSpan wait) : Exception("המכסה של שירות המיילים נוצלה")
{
    public TimeSpan Wait { get; } = wait;
}

/// <summary>שליחה דרך Azure Communication Services Email. השם שמוצג לנמען נקבע בפורטל של Azure, לצד כתובת השולח.</summary>
public class AzureMailTransport(IOptions<MailOptions> o) : IMailTransport
{
    // בלי ניסיונות חוזרים של הספרייה: התור שלנו מנהל אותם, והמתנה כאן הייתה תוקעת את כל המיילים
    private readonly EmailClient client = new(o.Value.ConnectionString, new EmailClientOptions { Retry = { MaxRetries = 0 } });

    public async Task SendAsync(OutgoingMail mail, CancellationToken ct)
    {
        var message = new EmailMessage(o.Value.From, mail.To, new EmailContent(mail.Subject) { Html = mail.Body })
        {
            UserEngagementTrackingDisabled = true // מעקב היה מחליף את קישורי הכניסה האישיים בקישורים של Azure
        };
        try { await client.SendAsync(WaitUntil.Started, message, ct); }
        catch (RequestFailedException ex) when (ex.Status == 429)
        {
            var header = ex.GetRawResponse()?.Headers.TryGetValue("Retry-After", out var v) == true ? v : null;
            throw new MailThrottledException(TimeSpan.FromSeconds(int.TryParse(header, out var s) ? Math.Clamp(s, 1, 3600) : 60));
        }
    }
}
