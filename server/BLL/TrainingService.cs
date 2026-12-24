using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;

namespace BLL;

/// <summary>הצד של העובד: לימוד ואז שאלון, או אישור קריאה כשאין שאלון. כישלון מחזיר ללימוד.</summary>
public class TrainingService(MaozDbContext db, Clock clock, DispatchService dispatch)
{
    public async Task<List<TrainingRow>> ListAsync(int userId)
    {
        var rows = await db.Assignments.AsNoTracking()
            .Where(a => a.UserId == userId && a.Status != AssignmentStatus.Superseded)
            .OrderByDescending(a => a.SentAt)
            .Select(a => new
            {
                a.Id, a.Procedure!.Name, a.Procedure.Type, HasVideo = a.Procedure.Files.Any(f => f.Kind == FileKind.Video), Questions = a.Procedure.Questions.Count,
                a.SentAt, a.Status, a.CorrectAnswers, a.TotalQuestions, a.CompletedAt,
                IsLast = !db.Assignments.Any(b => b.ProcedureId == a.ProcedureId && b.UserId == userId && b.Cycle > a.Cycle)
            }).ToListAsync();
        return rows.Select(a => new TrainingRow(a.Id, a.Name, a.Type, a.HasVideo, a.Questions, a.SentAt, a.Status, a.CorrectAnswers, a.TotalQuestions,
            a.CompletedAt, a.IsLast ? Rules.RenewalDate(a.Type, a.CompletedAt) : null)).ToList();
    }

    public async Task<TrainingDto> GetAsync(int id, int userId)
    {
        var a = await LoadAsync(id, userId);
        var p = a.Procedure!;
        var topics = await db.Topics.ToDictionaryAsync(t => t.Id);
        var n = p.Questions.Count;
        return new(a.Id, p.Id, p.Name, Rules.Number(p, topics), a.Status, a.VideoWatchedAt != null, a.LearnedAt != null, n,
            (int)Math.Ceiling(n * Rules.PassPercent / 100.0), p.VideoSummary, p.General, p.Purpose, p.Definitions, p.Responsibility, p.AppliesTo, p.Process,
            p.Files.Select(f => new FileDto(f.Id, f.Kind, f.FileName, f.Size)).ToList());
    }

    public async Task VideoWatchedAsync(int id, int userId)
    {
        var a = await LoadOpenAsync(id, userId);
        a.VideoWatchedAt ??= clock.Now;
        await db.SaveChangesAsync();
    }

    public async Task LearnedAsync(int id, int userId)
    {
        var a = await LoadOpenAsync(id, userId);
        RequireWatched(a);
        a.LearnedAt ??= clock.Now;
        await db.SaveChangesAsync();
    }

    /// <summary>תוכן בלי שאלון: אישור הקריאה משלים אותו.</summary>
    public async Task ConfirmReadAsync(int id, int userId)
    {
        var a = await LoadOpenAsync(id, userId);
        if (a.Procedure!.Questions.Count > 0 || Rules.RequiresQuiz(a.Procedure.Type, a.Procedure.NoQuiz)) throw new AppException("כדי להשלים צריך לענות על שאלון. יש לפתוח את העמוד מחדש.", 409);
        RequireWatched(a);
        a.LearnedAt ??= clock.Now;
        a.CompletedAt = clock.Now;
        a.Status = AssignmentStatus.Passed;
        // אם נכשל בשאלון שנמחק מאז, התוצאה הישנה אינה רלוונטית
        (a.CorrectAnswers, a.TotalQuestions) = (null, null);
        await db.SaveChangesAsync();
        if (a.Procedure.Type == ProcedureType.NewEmployee) await dispatch.FinishOnboardingAsync(userId);
    }

    /// <summary>השאלות נשלחות בלי סימון התשובה הנכונה, ובסדר תשובות אקראי.</summary>
    public async Task<List<QuizQuestionDto>> QuizAsync(int id, int userId)
    {
        var a = await LoadOpenAsync(id, userId);
        RequireLearned(a);
        return a.Procedure!.Questions.OrderBy(q => q.Order).Select(q => new QuizQuestionDto(q.Id, q.Text,
            q.Options.OrderBy(_ => Random.Shared.Next()).Select(o => new QuizOptionDto(o.Id, o.Text)).ToList())).ToList();
    }

    public async Task<QuizResult> SubmitAsync(int id, int userId, List<QuizAnswer> answers)
    {
        var a = await LoadOpenAsync(id, userId);
        RequireLearned(a);
        var qs = a.Procedure!.Questions;
        var given = answers.GroupBy(x => x.QuestionId).ToDictionary(g => g.Key, g => g.Last().OptionId);
        if (qs.Count == 0 || given.Count != qs.Count || qs.Any(q => !given.TryGetValue(q.Id, out var o) || q.Options.All(x => x.Id != o)))
            throw new AppException("יש לענות על כל השאלות. אם השאלון עודכן בינתיים, צריך לפתוח אותו מחדש.", 409);

        var correct = qs.Count(q => q.Options.Single(o => o.Id == given[q.Id]).IsCorrect);
        var passed = Rules.Passed(correct, qs.Count);
        a.Attempts++;
        a.CorrectAnswers = correct;
        a.TotalQuestions = qs.Count;
        a.Status = passed ? AssignmentStatus.Passed : AssignmentStatus.Failed;
        if (passed) a.CompletedAt = clock.Now;
        else { a.LearnedAt = null; a.VideoWatchedAt = null; }
        await db.SaveChangesAsync();
        if (passed && a.Procedure.Type == ProcedureType.NewEmployee) await dispatch.FinishOnboardingAsync(userId);
        return new(correct, qs.Count, Rules.Percent(correct, qs.Count), passed);
    }

    private static void RequireWatched(Assignment a)
    {
        if (a.VideoWatchedAt == null && a.Procedure!.Files.Any(f => f.Kind == FileKind.Video)) throw new AppException("צריך לצפות בסרטון עד סופו לפני שממשיכים.");
    }

    private static void RequireLearned(Assignment a)
    {
        if (a.LearnedAt == null) throw new AppException("השאלון נפתח רק אחרי לימוד הנוהל.");
    }

    private async Task<Assignment> LoadOpenAsync(int id, int userId)
    {
        var a = await LoadAsync(id, userId);
        if (a.Status is AssignmentStatus.Passed or AssignmentStatus.Superseded) throw new AppException("ההדרכה הזו כבר סגורה.", 409);
        return a;
    }

    private async Task<Assignment> LoadAsync(int id, int userId) =>
        await db.Assignments.Include(a => a.Procedure!.Files).Include(a => a.Procedure!.Questions).ThenInclude(q => q.Options).AsSplitQuery()
            .FirstOrDefaultAsync(a => a.Id == id && a.UserId == userId) ?? throw AppException.NotFound("ההדרכה");
}
