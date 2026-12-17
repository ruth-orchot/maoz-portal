using System.Security.Claims;
using BLL;
using DAL;
using Entity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

namespace WebApi.Controllers;

[ApiController]
public abstract class BaseController : ControllerBase
{
    protected const string Xlsx = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet";
    protected CurrentUser Me => new(int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!), Enum.Parse<UserRole>(User.FindFirstValue(ClaimTypes.Role)!));
}

[Route("api/auth"), EnableRateLimiting("auth")]
public class AuthController(AuthService auth, MaozDbContext db) : BaseController
{
    [HttpPost("login"), AllowAnonymous] public Task Login(LoginInput i) => auth.LoginAsync(i);

    [HttpPost("code"), AllowAnonymous]
    public async Task Code(CodeInput i)
    {
        var u = await auth.VerifyCodeAsync(i);
        Claim[] claims = [new(ClaimTypes.NameIdentifier, u.Id.ToString()), new(ClaimTypes.Role, u.Role.ToString()), new("stamp", u.SecurityStamp)];
        await HttpContext.SignInAsync(new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
    }

    [HttpPost("request-password"), AllowAnonymous] public Task RequestPassword(EmailInput i) => auth.RequestPasswordAsync(i.Email);
    [HttpPost("set-password"), AllowAnonymous] public Task SetPassword(SetPasswordInput i) => auth.SetPasswordAsync(i);
    [HttpPost("logout"), AllowAnonymous] public Task Logout() => HttpContext.SignOutAsync();

    [HttpGet("me"), DisableRateLimiting]
    public Task<MeDto> GetMe() => db.Users.Where(u => u.Id == Me.Id).Select(u => new MeDto(u.Id, u.FullName, u.Email, u.Role, u.Classification!.Name)).SingleAsync();
}

[Route("api/users"), Authorize("Admin")]
public class UsersController(UserService users, MaozDbContext db) : BaseController
{
    [HttpGet] public Task<List<UserDto>> List() => users.ListAsync();
    [HttpGet("{id:int}/history")] public Task<List<UserHistoryRow>> History(int id) => users.HistoryAsync(id);
    [HttpPost] public Task<UserSaved> Add(UserInput i) => users.SaveAsync(null, i, Me);
    [HttpPut("{id:int}")] public Task<UserSaved> Update(int id, UserInput i) => users.SaveAsync(id, i, Me);
    [HttpPost("{id:int}/invite")] public Task Invite(int id) => users.InviteAsync(id);
    [HttpPost("import/preview"), RequestSizeLimit(10_000_000)]
    public async Task<List<ImportRow>> Preview(IFormFile file) { await using var s = file.OpenReadStream(); return await users.PreviewAsync(s); }
    [HttpPost("import")] public Task<ImportResult> Import(ImportInput i) => users.ImportAsync(i);
    [HttpGet("import/template")]
    public async Task<IActionResult> Template() => File(UserService.Template(await db.Classifications.Where(c => c.IsActive).Select(c => c.Name).ToListAsync()), Xlsx, "קליטת עובדים.xlsx");
}

[Route("api/lookups"), Authorize("Manage")]
public class LookupsController(LookupService lookups, MaozDbContext db) : BaseController
{
    [HttpGet("managers")]
    public async Task<object> Managers() => await db.Users.Where(u => u.IsActive && u.Role != UserRole.Employee).OrderBy(u => u.FullName).Select(u => new { u.Id, Name = u.FullName }).ToListAsync();

    [HttpGet("classifications")] public Task<List<Classification>> Classifications() => db.Classifications.OrderBy(c => c.Name).ToListAsync();
    [HttpPost("classifications"), Authorize("Admin")] public Task AddClassification(NameInput i) => lookups.SaveClassificationAsync(null, i);
    [HttpPut("classifications/{id:int}"), Authorize("Admin")] public Task UpdateClassification(int id, NameInput i) => lookups.SaveClassificationAsync(id, i);

    [HttpGet("topics")] public Task<List<Topic>> Topics() => db.Topics.OrderBy(t => t.Code).ToListAsync();
    [HttpPost("topics")] public Task AddTopic(TopicInput i) => lookups.SaveTopicAsync(null, i);
    [HttpPut("topics/{id:int}")] public Task UpdateTopic(int id, TopicInput i) => lookups.SaveTopicAsync(id, i);

    [HttpGet("definitions")] public Task<List<Definition>> Definitions() => db.Definitions.OrderBy(d => d.Term).ToListAsync();
    [HttpPost("definitions")] public Task AddDefinition(DefinitionInput i) => lookups.SaveDefinitionAsync(null, i);
    [HttpPut("definitions/{id:int}")] public Task UpdateDefinition(int id, DefinitionInput i) => lookups.SaveDefinitionAsync(id, i);
    [HttpDelete("definitions/{id:int}")] public Task DeleteDefinition(int id) => lookups.DeleteDefinitionAsync(id);
}

[Route("api/procedures"), Authorize("Manage")]
public class ProceduresController(ProcedureService procedures, DispatchService dispatch) : BaseController
{
    [HttpGet] public Task<List<ProcedureRow>> List() => procedures.ListAsync();
    [HttpGet("{id:int}")] public Task<ProcedureDto> Get(int id) => procedures.GetAsync(id, Me);
    [HttpPost] public Task<int> Add(ProcedureInput i) => procedures.SaveAsync(null, i, Me);
    [HttpPut("{id:int}")] public Task<int> Update(int id, ProcedureInput i) => procedures.SaveAsync(id, i, Me);

    [HttpPost("{id:int}/files/{kind}"), RequestSizeLimit(FilesLimit.Bytes)]
    public async Task<FileDto> AddFile(int id, FileKind kind, IFormFile file)
    {
        await using var s = file.OpenReadStream();
        return await procedures.AddFileAsync(id, kind, file.FileName, s, file.Length, Me);
    }
    [HttpDelete("{id:int}/files/{fileId:int}")] public Task DeleteFile(int id, int fileId) => procedures.DeleteFileAsync(id, fileId, Me);

    [HttpPost("{id:int}/send")] public async Task<int> Send(int id) { await procedures.LoadForEditAsync(id, Me); return await dispatch.SendNowAsync(id); }
    [HttpPost("{id:int}/remind")] public async Task<int> Remind(int id) { await procedures.LoadForEditAsync(id, Me); return await dispatch.RemindNowAsync(id); }
    [HttpGet("{id:int}/tracking")] public async Task<List<TrackingRow>> Tracking(int id) { await procedures.LoadForEditAsync(id, Me); return await procedures.TrackingAsync(id); }
    [HttpGet("{id:int}/tracking/xlsx")]
    public async Task<IActionResult> Export(int id)
    {
        var p = await procedures.LoadForEditAsync(id, Me);
        return File(DocumentService.TrackingXlsx(await procedures.TrackingAsync(id)), Xlsx, $"מעקב {p.Name}.xlsx");
    }
}

/// <summary>צפייה בקבצים ובמסמכים, למנהלים ולעובדים שהנוהל נשלח אליהם.</summary>
[Route("api")]
public class DocumentsController(ProcedureService procedures) : BaseController
{
    [HttpGet("files/{id:int}")]
    public async Task<IActionResult> Get(int id)
    {
        var (f, content) = await procedures.OpenFileAsync(id, Me);
        return f.Kind == FileKind.Video ? File(content, f.ContentType, enableRangeProcessing: true) : File(content, f.ContentType, f.FileName);
    }

    [HttpGet("procedures/{id:int}/pdf"), Authorize]
    public async Task<IActionResult> Pdf(int id)
    {
        await procedures.RequireReadAsync(id, Me);
        var p = await procedures.LoadAsync(id);
        return File(DocumentService.Pdf(p, await procedures.NumberAsync(p), procedures.FileUrl), "application/pdf", p.Name + ".pdf");
    }

    [HttpGet("procedures/{id:int}/word"), Authorize]
    public async Task<IActionResult> Word(int id)
    {
        await procedures.RequireReadAsync(id, Me);
        var p = await procedures.LoadAsync(id);
        return File(DocumentService.Word(p, await procedures.NumberAsync(p), procedures.FileUrl), "application/vnd.openxmlformats-officedocument.wordprocessingml.document", p.Name + ".docx");
    }
}

[Route("api/trainings")]
public class TrainingsController(TrainingService trainings) : BaseController
{
    [HttpGet] public Task<List<TrainingRow>> List() => trainings.ListAsync(Me.Id);
    [HttpGet("{id:int}")] public Task<TrainingDto> Get(int id) => trainings.GetAsync(id, Me.Id);
    [HttpPost("{id:int}/video-watched")] public Task VideoWatched(int id) => trainings.VideoWatchedAsync(id, Me.Id);
    [HttpPost("{id:int}/learned")] public Task Learned(int id) => trainings.LearnedAsync(id, Me.Id);
    [HttpGet("{id:int}/quiz")] public Task<List<QuizQuestionDto>> Quiz(int id) => trainings.QuizAsync(id, Me.Id);
    [HttpPost("{id:int}/quiz")] public Task<QuizResult> Submit(int id, List<QuizAnswer> answers) => trainings.SubmitAsync(id, Me.Id, answers);
}
