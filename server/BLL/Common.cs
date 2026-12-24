using Entity;

namespace BLL;

/// <summary>שגיאה שמוצגת למשתמש כמו שהיא.</summary>
public class AppException(string message, int status = 400) : Exception(message)
{
    public int Status { get; } = status;
    public static AppException NotFound(string what) => new(what + " לא נמצא.", 404);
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

public record CurrentUser(int Id, bool IsManager);

public static class Rules
{
    public const int PassPercent = 80;
    public const int ReminderDays = 7;

    public static bool Passed(int correct, int total) => total > 0 && correct * 100 >= PassPercent * total;
    public static int Percent(int correct, int total) => total == 0 ? 0 : (int)Math.Round(correct * 100.0 / total);

    public static bool IsAnnual(ProcedureType t) => t != ProcedureType.NewEmployee;

    /// <summary>מתי ההדרכה נפתחת שוב: חודש לפני שעוברת שנה מאז שהעובד השלים אותה.</summary>
    public static DateOnly? RenewalDate(ProcedureType type, DateTime? completedAt) =>
        IsAnnual(type) && completedAt is DateTime d ? DateOnly.FromDateTime(d.AddYears(1).AddMonths(-1)) : null;

    /// <summary>נהלים ופרוטוקולים בתוקף שהטקסט שלהם הושלם פתוחים לקריאה לכל העובדים.</summary>
    public static bool InLibrary(Procedure p, DateOnly today) =>
        p.Type is ProcedureType.Policy or ProcedureType.Protocol && InForce(p, today) && MissingText(p).Count == 0;

    /// <summary>האם הנוהל מיועד לעובד: אין מחלקות (כל העובדים), או שמחלקת העובד נבחרה כולה, או שהעובד נבחר בה. דורש ש־Departments ו־Recipients נטענו.</summary>
    public static bool Reaches(Procedure p, User u) => p.Departments.Count == 0
        || p.Departments.Any(d => d.DepartmentId == u.DepartmentId && (d.AllEmployees || p.Recipients.Any(r => r.Id == u.Id)));

    /// <summary>קהל היעד לתצוגה: שמות המחלקות, ולצד מחלקה שלא כולה נבחרה מספר העובדים שנבחרו בה.</summary>
    public static List<string> AudienceNames(Procedure p, IReadOnlyDictionary<int, Topic> topics) => p.Departments
        .Select(d => (Name: topics.TryGetValue(d.DepartmentId, out var t) ? t.Name : "", d))
        .OrderBy(x => x.Name)
        .Select(x => x.d.AllEmployees ? x.Name : $"{x.Name} ({p.Recipients.Count(r => r.DepartmentId == x.d.DepartmentId)} עובדים)").ToList();

    public static bool InForce(Procedure p, DateOnly today) => p.EffectiveDate <= today && p.ExpirationDate >= today;

    /// <summary>הדרכה לעובד חדש ולומדה מחייבות שאלון, אלא אם הכותב סימן שאין בו צורך. בלי שאלון, העובד רק מאשר קריאה.</summary>
    public static bool RequiresQuiz(ProcedureType t, bool noQuiz) => !noQuiz && t is (ProcedureType.NewEmployee or ProcedureType.Course);

    /// <summary>מה חסר כדי שאפשר יהיה לשלוח את הנוהל. דורש ש־Questions נטענו.</summary>
    public static List<string> Missing(Procedure p)
    {
        var m = MissingText(p);
        if (p.Questions.Count == 0 && RequiresQuiz(p.Type, p.NoQuiz)) m.Add("שאלון");
        return m;
    }

    private static List<string> MissingText(Procedure p) =>
        EmptyTextFields(p.General, p.Purpose, p.Responsibility, p.AppliesTo, p.Process);

    /// <summary>שדות הטקסט של הנוהל שלא מולאו. כולם שדות חובה, חוץ מהגדרות.</summary>
    public static List<string> EmptyTextFields(string? general, string? purpose, string? responsibility, string? appliesTo, string? process) =>
        new[] { ("כללי", general), ("מטרות הנוהל", purpose), ("אחריות וסמכות", responsibility), ("הנוהל חל על", appliesTo), ("תהליך העבודה", process) }
            .Where(f => IsEmptyHtml(f.Item2)).Select(f => f.Item1).ToList();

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
