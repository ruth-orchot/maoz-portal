using System.Security.Cryptography;
using System.Text;
using DAL;
using Entity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

namespace BLL;

public class AuthService(MaozDbContext db, Clock clock, MailQueue mail)
{
    private const int MaxFailures = 5;
    private static readonly PasswordHasher<User> Hasher = new();
    private static readonly string DummyHash = Hasher.HashPassword(new User(), "dummy-password");
    private static AppException BadLogin => new("המייל או הסיסמה אינם נכונים.", 401);

    public static string Normalize(string? email) => (email ?? "").Trim().ToLowerInvariant();
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)));

    /// <summary>שלב ראשון: סיסמה. אם היא נכונה נשלח קוד חד פעמי במייל.</summary>
    public async Task LoginAsync(LoginInput i)
    {
        var u = await FindAsync(i.Email);
        if (u?.PasswordHash == null)
        {
            Hasher.VerifyHashedPassword(new User(), DummyHash, i.Password ?? ""); // זמן תגובה דומה גם למייל שלא קיים
            throw BadLogin;
        }
        CheckLock(u);
        if (Hasher.VerifyHashedPassword(u, u.PasswordHash, i.Password ?? "") == PasswordVerificationResult.Failed)
        {
            await FailAsync(u);
            throw BadLogin;
        }
        var code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
        u.LoginCodeHash = Hash(u.Id + ":" + code);
        u.LoginCodeExpiry = clock.Now.AddMinutes(10);
        mail.LoginCode(u, code);
        await db.SaveChangesAsync();
    }

    public async Task<User> VerifyCodeAsync(CodeInput i)
    {
        var u = await FindAsync(i.Email);
        if (u == null) throw new AppException("הקוד שגוי או שפג תוקפו.", 401);
        CheckLock(u);
        var ok = u.LoginCodeHash != null && u.LoginCodeExpiry > clock.Now && CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(u.LoginCodeHash), Encoding.ASCII.GetBytes(Hash(u.Id + ":" + (i.Code ?? "").Trim())));
        if (!ok)
        {
            await FailAsync(u);
            throw new AppException("הקוד שגוי או שפג תוקפו.", 401);
        }
        u.LoginCodeHash = null;
        u.FailedAttempts = 0;
        await db.SaveChangesAsync();
        return u;
    }

    /// <summary>לא מגלה אם המייל קיים במערכת.</summary>
    public async Task RequestPasswordAsync(string email)
    {
        var u = await FindAsync(email);
        if (u == null) return;
        mail.PasswordReset(u, IssueToken(u, TimeSpan.FromHours(1)));
        await db.SaveChangesAsync();
    }

    public void Invite(User u) => mail.Invitation(u, IssueToken(u, TimeSpan.FromDays(7)));

    public async Task SetPasswordAsync(SetPasswordInput i)
    {
        if ((i.Password ?? "").Length < 10) throw new AppException("הסיסמה צריכה להכיל לפחות 10 תווים.");
        var hash = Hash(i.Token ?? "");
        var u = await db.Users.FirstOrDefaultAsync(x => x.PasswordTokenHash == hash && x.IsActive);
        if (u == null || u.PasswordTokenExpiry < clock.Now) throw new AppException("הקישור אינו תקף. אפשר לבקש קישור חדש ממסך הכניסה.");
        u.PasswordHash = Hasher.HashPassword(u, i.Password!);
        u.PasswordTokenHash = null;
        u.LoginCodeHash = null;
        u.FailedAttempts = 0;
        u.LockedUntil = null;
        u.SecurityStamp = Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
    }

    private string IssueToken(User u, TimeSpan life)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        u.PasswordTokenHash = Hash(token);
        u.PasswordTokenExpiry = clock.Now + life;
        return token;
    }

    private Task<User?> FindAsync(string? email)
    {
        var e = Normalize(email);
        return db.Users.FirstOrDefaultAsync(x => x.Email == e && x.IsActive);
    }

    private void CheckLock(User u)
    {
        if (u.LockedUntil > clock.Now) throw new AppException("החשבון ננעל זמנית אחרי כמה ניסיונות שגויים. אפשר לנסות שוב בעוד רבע שעה.", 429);
    }

    private async Task FailAsync(User u)
    {
        if (++u.FailedAttempts >= MaxFailures)
        {
            u.FailedAttempts = 0;
            u.LoginCodeHash = null;
            u.LockedUntil = clock.Now.AddMinutes(15);
        }
        await db.SaveChangesAsync();
    }
}
