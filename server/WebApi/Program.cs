using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using BLL;
using DAL;
using Entity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using WebApi;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration;
var s = builder.Services;

s.AddDbContext<MaozDbContext>(o => o.UseSqlServer(cfg.GetConnectionString("Maoz")
    ?? throw new InvalidOperationException("חסרה מחרוזת החיבור ConnectionStrings:Maoz")));
s.Configure<AppOptions>(cfg.GetSection("App"));
s.Configure<MailOptions>(cfg.GetSection("Mail"));
s.Configure<StorageOptions>(cfg.GetSection("Storage"));

s.AddSingleton<Clock>();
if (cfg["Storage:Mode"] == "Azure") s.AddSingleton<IFileStorage, AzureStorage>(); else s.AddSingleton<IFileStorage, LocalStorage>();
_ = cfg["Mail:Mode"] switch
{
    "Azure" => s.AddSingleton<IMailTransport, AzureMailTransport>(),
    "Smtp" => s.AddSingleton<IMailTransport, SmtpTransport>(),
    _ => s.AddSingleton<IMailTransport, FolderTransport>()
};
s.AddSingleton<MailPause>();
s.AddScoped<MailQueue>().AddScoped<MailSender>().AddScoped<AuthService>().AddScoped<DispatchService>()
 .AddScoped<TrainingService>().AddScoped<ProcedureService>().AddScoped<UserService>().AddScoped<LookupService>();
s.AddHostedService<MailWorker>().AddHostedService<ScheduleWorker>();

s.AddControllers().AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
s.Configure<FormOptions>(o => o.MultipartBodyLengthLimit = FilesLimit.Bytes);

// עוגייה שאינה נגישה ל־JavaScript ואינה נשלחת מאתרים אחרים
s.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "maoz.auth";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(10);
    o.SlidingExpiration = true;
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
    // השבתת עובד, שינוי הרשאה או החלפת סיסמה נכנסים לתוקף מיד
    o.Events.OnValidatePrincipal = async c =>
    {
        var db = c.HttpContext.RequestServices.GetRequiredService<MaozDbContext>();
        var id = int.Parse(c.Principal!.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var u = await db.Users.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id);
        if (u is not { IsActive: true } || u.SecurityStamp != c.Principal!.FindFirstValue("stamp") || u.Role.ToString() != c.Principal!.FindFirstValue(ClaimTypes.Role))
        {
            c.RejectPrincipal();
            await c.HttpContext.SignOutAsync();
        }
    };
});
s.AddAuthorization(o =>
{
    o.FallbackPolicy = o.DefaultPolicy; // כל נתיב דורש כניסה, אלא אם סומן אחרת במפורש
    o.AddPolicy("Manage", p => p.RequireRole(nameof(UserRole.Admin), nameof(UserRole.ProcedureManager)));
    o.AddPolicy("Admin", p => p.RequireRole(nameof(UserRole.Admin)));
});
s.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("auth", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.Use(async (c, next) =>
{
    c.Response.Headers.XContentTypeOptions = "nosniff";
    c.Response.Headers.XFrameOptions = "DENY";
    c.Response.Headers["Referrer-Policy"] = "no-referrer";
    try { await next(); }
    catch (AppException ex) when (!c.Response.HasStarted)
    {
        c.Response.StatusCode = ex.Status;
        await c.Response.WriteAsJsonAsync(new { message = ex.Message });
    }
});
if (!app.Environment.IsDevelopment()) { app.UseHsts(); app.UseHttpsRedirection(); }
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapFallback("/api/{**path}", () => Results.NotFound()).AllowAnonymous();
app.MapFallbackToFile("index.html").AllowAnonymous();

await Startup.PrepareAsync(app);
app.Run();
