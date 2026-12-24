using Entity;

namespace BLL;

public record LoginInput(string Email, string Password);
public record CodeInput(string Email, string Code);
public record EmailInput(string Email);
public record SetPasswordInput(string Token, string Password);
public record MeDto(int Id, string FullName, string Email, bool IsManager, string? Department);

public record UserDto(int Id, string FullName, string Email, int? DepartmentId, string? Department, bool IsNewEmployee,
    bool IsManager, bool IsActive, bool HasPassword, int Completed, int Total);
public record UserInput(string FullName, string Email, int DepartmentId, bool IsNewEmployee, bool IsManager, bool IsActive, bool SendInvitation);
public record UserSaved(int Id, int Assigned);
public record UserHistoryRow(string Procedure, int Cycle, DateTime SentAt, AssignmentStatus Status, int? CorrectAnswers, int? TotalQuestions, DateTime? CompletedAt);
public record ImportRow(int Row, string FullName, string Email, string Department, string IsNew, string? Error);
public record ImportInput(List<ImportRow> Rows, bool SendInvitation);
public record ImportResult(int Added, int Assigned, List<ImportRow> Rejected);

public record TopicInput(string Name, string Code, int? ParentId, bool IsActive);
public record DefinitionInput(string Term, string Text);

public record OptionDto(string Text, bool IsCorrect);
public record QuestionDto(string Text, List<OptionDto> Options);
public record FileDto(int Id, FileKind Kind, string FileName, long Size);

/// <summary>מחלקה בקהל היעד. UserIds ריק (null) פירושו כל עובדי המחלקה.</summary>
public record AudienceInput(int DepartmentId, List<int>? UserIds);
/// <summary>עובד לבחירה בקהל היעד.</summary>
public record EmployeeOption(int Id, string FullName, int? DepartmentId, bool IsActive);

public record ProcedureInput(string Name, int Topic1Id, int? Topic2Id, int? Topic3Id, DateOnly EffectiveDate, DateOnly ExpirationDate,
    string General, string Purpose, string Definitions, string Responsibility, string AppliesTo, string Process,
    ProcedureType Type, List<AudienceInput> Audience, List<QuestionDto> Questions, string? VideoSummary = null, bool NoQuiz = false);

public record ProcedureRow(int Id, string Number, string Name, string Department, string Manager, ProcedureType Type, List<string> Audience, List<int> AudienceIds,
    DateTime? LastSentAt, bool HasVideo, int QuestionCount,
    DateOnly EffectiveDate, DateOnly ExpirationDate, bool InForce, List<string> Missing);

public record ProcedureDto(int Id, string Number, ProcedureInput Data, string Manager, List<FileDto> Files,
    DateTime? LastSentAt, List<string> Missing);

public record LibraryRow(int Id, string Number, string Name, ProcedureType Type, string Department, List<string> Audience, string Manager, DateOnly ExpirationDate);
/// <summary>נוהל לקריאה בלבד. השאלון אינו נכלל בכוונה.</summary>
public record LibraryDto(int Id, string Number, string Name, ProcedureType Type, string Manager, DateOnly EffectiveDate, DateOnly ExpirationDate,
    string General, string Purpose, string Definitions, string Responsibility, string AppliesTo, string Process, List<FileDto> Files);

public record TrackingRow(int AssignmentId, string FullName, string Email, string? Department, int Cycle, DateTime SentAt, AssignmentStatus Status,
    int? CorrectAnswers, int? TotalQuestions, int Attempts, DateTime? CompletedAt, int ReminderCount, DateTime? LastReminderAt, bool MailFailed, DateOnly? RenewalDate);

public record TrainingRow(int Id, string Name, ProcedureType Type, bool HasVideo, int QuestionCount, DateTime SentAt, AssignmentStatus Status,
    int? CorrectAnswers, int? TotalQuestions, DateTime? CompletedAt, DateOnly? RenewalDate);
public record TrainingDto(int Id, int ProcedureId, string Name, string Number, AssignmentStatus Status, bool VideoWatched, bool Learned, int QuestionCount, int RequiredCorrect, string VideoSummary,
    string General, string Purpose, string Definitions, string Responsibility, string AppliesTo, string Process, List<FileDto> Files);
public record QuizOptionDto(int Id, string Text);
public record QuizQuestionDto(int Id, string Text, List<QuizOptionDto> Options);
public record QuizAnswer(int QuestionId, int OptionId);
public record QuizResult(int Correct, int Total, int Percent, bool Passed);
