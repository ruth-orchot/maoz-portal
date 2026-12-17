using DAL;
using Entity;
using Microsoft.EntityFrameworkCore;

namespace BLL;

/// <summary>סיווגים, נושאים ומילון הגדרות.</summary>
public class LookupService(MaozDbContext db)
{
    public async Task SaveClassificationAsync(int? id, NameInput i)
    {
        var name = (i.Name ?? "").Trim();
        if (name.Length is 0 or > 60) throw new AppException("יש להזין שם סיווג, עד 60 תווים.");
        if (await db.Classifications.AnyAsync(c => c.Name == name && c.Id != id)) throw new AppException("כבר קיים סיווג בשם הזה.");
        var c = id == null ? db.Classifications.Add(new()).Entity : await db.Classifications.FindAsync(id.Value) ?? throw AppException.NotFound("הסיווג");
        (c.Name, c.IsActive) = (name, i.IsActive);
        await db.SaveChangesAsync();
    }

    public async Task SaveTopicAsync(int? id, TopicInput i)
    {
        var name = (i.Name ?? "").Trim();
        var code = (i.Code ?? "").Trim();
        if (name.Length is 0 or > 30) throw new AppException("יש להזין שם, עד 30 תווים.");
        if (code.Length != 2 || !code.All(char.IsAsciiDigit)) throw new AppException("המספר המוביל צריך להיות שתי ספרות.");
        var t = id == null ? new Topic { ParentId = i.ParentId } : await db.Topics.FindAsync(id.Value) ?? throw AppException.NotFound("הנושא");
        if (await db.Topics.AnyAsync(x => x.ParentId == t.ParentId && x.Code == code && x.Id != t.Id)) throw new AppException("המספר המוביל כבר תפוס ברמה הזו.");
        var parent = t.ParentId == null ? null : await db.Topics.FindAsync(t.ParentId.Value) ?? throw AppException.NotFound("נושא האב");
        if (parent?.Level == 3) throw new AppException("אפשר להגדיר עד שלוש רמות.");
        if (i.IsActive && parent is { IsActive: false }) throw new AppException("אי אפשר להפעיל נושא כשהנושא שמעליו אינו פעיל.");
        (t.Name, t.Code, t.IsActive, t.Level) = (name, code, i.IsActive, (parent?.Level ?? 0) + 1);
        if (id == null) db.Topics.Add(t);
        else if (!i.IsActive)
        {
            var kids = await db.Topics.Where(x => x.ParentId == t.Id || db.Topics.Any(m => m.Id == x.ParentId && m.ParentId == t.Id)).ToListAsync();
            kids.ForEach(k => k.IsActive = false);
        }
        await db.SaveChangesAsync();
    }

    public async Task SaveDefinitionAsync(int? id, DefinitionInput i)
    {
        if (string.IsNullOrWhiteSpace(i.Term) || i.Term.Length > 70) throw new AppException("יש להזין מונח, עד 70 תווים.");
        if (string.IsNullOrWhiteSpace(i.Text) || i.Text.Length > 512) throw new AppException("יש להזין הגדרה, עד 512 תווים.");
        var d = id == null ? db.Definitions.Add(new()).Entity : await db.Definitions.FindAsync(id.Value) ?? throw AppException.NotFound("ההגדרה");
        (d.Term, d.Text) = (i.Term.Trim(), i.Text.Trim());
        await db.SaveChangesAsync();
    }

    public Task DeleteDefinitionAsync(int id) => db.Definitions.Where(d => d.Id == id).ExecuteDeleteAsync();
}
