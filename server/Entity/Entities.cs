namespace Entity;

/// <summary>הדרכה לעובד חדש, לומדה, נוהל ופרוטוקול. שלושת האחרונים חוזרים אחת לשנה.</summary>
public enum ProcedureType { NewEmployee, Course, Policy, Protocol }
public enum AssignmentStatus { Open, Failed, Passed, Superseded }
public enum FileKind { Attachment, Video }

public class User
{
    public int Id { get; set; }
    public string FullName { get; set; } = "";
    /// <summary>נשמר תמיד באותיות קטנות; משמש גם כשם משתמש.</summary>
    public string Email { get; set; } = "";
    /// <summary>נושא ברמה 1 בטבלת הנושאים. ריק רק למנהל הראשון שנוצר בהקמת המערכת.</summary>
    public int? DepartmentId { get; set; }
    public Topic? Department { get; set; }
    /// <summary>יורד לבד כשהעובד עובר את כל ההדרכות לעובד חדש.</summary>
    public bool IsNewEmployee { get; set; }
    public bool IsManager { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }

    public string? PasswordHash { get; set; }
    public string? PasswordTokenHash { get; set; }
    public DateTime? PasswordTokenExpiry { get; set; }
    public string? LoginCodeHash { get; set; }
    public DateTime? LoginCodeExpiry { get; set; }
    public int FailedAttempts { get; set; }
    public DateTime? LockedUntil { get; set; }
    /// <summary>מתחלף בכל שינוי סיסמה, וכך מנתק כניסות קודמות.</summary>
    public string SecurityStamp { get; set; } = Guid.NewGuid().ToString("N");
}

/// <summary>שלוש רמות בטבלה אחת: מחלקה, תוכן, תת תוכן.</summary>
public class Topic
{
    public int Id { get; set; }
    public int? ParentId { get; set; }
    public int Level { get; set; }
    public string Name { get; set; } = "";
    public string Code { get; set; } = "";
    public bool IsActive { get; set; } = true;
    /// <summary>מחלקת "כללי": נוהל שלה מיועד כברירת מחדל לכל המחלקות, ואפשר לבחור בו תוכן של כל מחלקה. נוצרת במיגרציה, ואין בה עובדים.</summary>
    public bool IsGeneral { get; set; }
}

public class Definition
{
    public int Id { get; set; }
    public string Term { get; set; } = "";
    public string Text { get; set; } = "";
}

public class Procedure
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Topic1Id { get; set; }
    public int? Topic2Id { get; set; }
    public int? Topic3Id { get; set; }
    public int SerialNumber { get; set; }
    /// <summary>אחראי הנוהל: המנהל שהוסיף אותו. לתצוגה בלבד, אינו קובע הרשאה.</summary>
    public int ManagerId { get; set; }
    public User? Manager { get; set; }
    public DateOnly EffectiveDate { get; set; }
    public DateOnly ExpirationDate { get; set; }

    public string General { get; set; } = "";
    public string Purpose { get; set; } = "";
    public string Definitions { get; set; } = "";
    public string Responsibility { get; set; } = "";
    public string AppliesTo { get; set; } = "";
    public string Process { get; set; } = "";
    /// <summary>סיכום קצר, טקסט פשוט, שמוצג לעובד מעל הסרטון. לא חובה.</summary>
    public string VideoSummary { get; set; } = "";
    /// <summary>כותב ההדרכה או הלומדה סימן שאין צורך בשאלון, והעובד רק מאשר קריאה. תמיד false כשיש שאלות, ובנוהל ובפרוטוקול.</summary>
    public bool NoQuiz { get; set; }

    public ProcedureType Type { get; set; }
    /// <summary>ריק עד השליחה הראשונה. אחריה המערכת שולחת לבד לכל עובד במועד שלו.</summary>
    public DateTime? LastSentAt { get; set; }

    /// <summary>המחלקות שמקבלות את הנוהל. ריק פירושו כל העובדים.</summary>
    public List<ProcedureDepartment> Departments { get; set; } = new();
    /// <summary>העובדים שנבחרו במחלקות שבהן לא כל העובדים מקבלים.</summary>
    public List<User> Recipients { get; set; } = new();
    public List<Question> Questions { get; set; } = new();
    public List<ProcedureFile> Files { get; set; } = new();
}

/// <summary>מחלקה בקהל היעד של נוהל: כל עובדיה, או רק העובדים שנבחרו ממנה (Procedure.Recipients).</summary>
public class ProcedureDepartment
{
    public int ProcedureId { get; set; }
    public int DepartmentId { get; set; }
    public Topic? Department { get; set; }
    public bool AllEmployees { get; set; } = true;
}

public class Question
{
    public int Id { get; set; }
    public int ProcedureId { get; set; }
    public int Order { get; set; }
    public string Text { get; set; } = "";
    public List<QuestionOption> Options { get; set; } = new();
}

public class QuestionOption
{
    public int Id { get; set; }
    public int QuestionId { get; set; }
    public int Order { get; set; }
    public string Text { get; set; } = "";
    public bool IsCorrect { get; set; }
}

public class ProcedureFile
{
    public int Id { get; set; }
    public int ProcedureId { get; set; }
    public FileKind Kind { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public string StorageKey { get; set; } = "";
    public long Size { get; set; }
}

/// <summary>הדרכה שנשלחה לעובד. בכל חידוש שנתי נוספת רשומה, ו־Cycle הוא מספר הסבב של העובד בנוהל הזה (1, 2, ...).</summary>
public class Assignment
{
    public int Id { get; set; }
    public int ProcedureId { get; set; }
    public Procedure? Procedure { get; set; }
    public int UserId { get; set; }
    public User? User { get; set; }
    public int Cycle { get; set; }
    public DateTime SentAt { get; set; }
    public AssignmentStatus Status { get; set; }
    public DateTime? VideoWatchedAt { get; set; }
    public DateTime? LearnedAt { get; set; }
    public int Attempts { get; set; }
    public int? CorrectAnswers { get; set; }
    public int? TotalQuestions { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? LastReminderAt { get; set; }
    public int ReminderCount { get; set; }
}

/// <summary>תור מיילים. מייל שנכשל נשאר כאן ונשלח שוב, במקום להיעלם.</summary>
public class OutgoingMail
{
    public int Id { get; set; }
    public int? AssignmentId { get; set; }
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateTime NextAttemptAt { get; set; }
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public bool Failed { get; set; }
    public string? LastError { get; set; }
}
