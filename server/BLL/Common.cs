using Entity;

namespace BLL;

/// <summary>שגיאה שמוצגת למשתמש כמו שהיא.</summary>
public class AppException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
    public static AppException NotFound(string what) => new(what + " לא נמצא.", 404);
    public static AppException Forbidden() => new("אין הרשאה לביצוע הפעולה.", 403);
}

/// <summary>שעון ישראל, בלי תלות באזור הזמן של השרת.</summary>
public class Clock
{
    private static readonly TimeZoneInfo Israel = TimeZoneInfo.FindSystemTimeZoneById("Asia/Jerusalem");
    public virtual DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Israel);
    public DateOnly Today => DateOnly.FromDateTime(Now);
}

public class AppOptions
{
    public string BaseUrl { get; set; } = "http://localhost:4200";
    public string? FirstAdminEmail { get; set; }
    public string FirstAdminName { get; set; } = "מנהל מערכת";
}

public class MailOptions
{
    /// <summary>Azure, Smtp, או Folder לסביבת פיתוח: המיילים נשמרים כקבצים ולא נשלחים.</summary>
    public string Mode { get; set; } = "Folder";
    public string Folder { get; set; } = "App_Data/mails";
    public string ConnectionString { get; set; } = "";
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string From { get; set; } = "";
    public string FromName { get; set; } = "פורטל הנהלים של מעוז";
}

public class StorageOptions
{
    /// <summary>Local או Azure.</summary>
    public string Mode { get; set; } = "Local";
    public string Folder { get; set; } = "App_Data/files";
    public string ConnectionString { get; set; } = "";
    public string Container { get; set; } = "maoz-procedures";
}

public record CurrentUser(int Id, UserRole Role)
{
    public bool IsAdmin => Role == UserRole.Admin;
    public bool CanManage => Role != UserRole.Employee;
}

public static class Rules
{
    public const int PassPercent = 80;
    public const int ReminderDays = 7;

    public static bool Passed(int correct, int total) => total > 0 && correct * 100 >= PassPercent * total;
    public static int Percent(int correct, int total) => total == 0 ? 0 : (int)Math.Round(correct * 100.0 / total);

    public static bool InForce(Procedure p, DateOnly today) => p.EffectiveDate <= today && p.ExpirationDate >= today;

    /// <summary>מה חסר כדי שאפשר יהיה לשלוח את הנוהל. דורש ש־Questions נטענו.</summary>
    public static List<string> Missing(Procedure p)
    {
        var m = new List<string>();
        void Need(string html, string name) { if (IsEmptyHtml(html)) m.Add(name); }
        Need(p.General, "כללי");
        Need(p.Purpose, "מטרות הנוהל");
        Need(p.Definitions, "הגדרות");
        Need(p.Responsibility, "אחריות וסמכות");
        Need(p.AppliesTo, "הנוהל חל על");
        Need(p.Process, "תהליך העבודה");
        if (p.Questions.Count == 0) m.Add("שאלון");
        return m;
    }

    public static bool IsEmptyHtml(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return true;
        if (html.Contains("<img", StringComparison.OrdinalIgnoreCase)) return false;
        var doc = new HtmlAgilityPack.HtmlDocument();
        doc.LoadHtml(html);
        return string.IsNullOrWhiteSpace(HtmlAgilityPack.HtmlEntity.DeEntitize(doc.DocumentNode.InnerText));
    }

    public static string Number(Procedure p, IReadOnlyDictionary<int, Topic> topics)
    {
        string Code(int? id) => id is int i && topics.TryGetValue(i, out var t) ? t.Code : "00";
        return $"{Code(p.Topic1Id)}.{Code(p.Topic2Id)}.{Code(p.Topic3Id)}.{p.SerialNumber:00}";
    }
}
