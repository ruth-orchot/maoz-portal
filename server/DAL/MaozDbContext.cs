using Entity;
using Microsoft.EntityFrameworkCore;

namespace DAL;

public class MaozDbContext(DbContextOptions<MaozDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<Definition> Definitions => Set<Definition>();
    public DbSet<Procedure> Procedures => Set<Procedure>();
    public DbSet<Question> Questions => Set<Question>();
    public DbSet<ProcedureFile> ProcedureFiles => Set<ProcedureFile>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<OutgoingMail> OutgoingMails => Set<OutgoingMail>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<ProcedureType>().HaveConversion<string>().HaveMaxLength(20);
        b.Properties<AssignmentStatus>().HaveConversion<string>().HaveMaxLength(20);
        b.Properties<FileKind>().HaveConversion<string>().HaveMaxLength(20);
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<User>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(100);
            e.Property(x => x.Email).HasMaxLength(200);
            e.HasIndex(x => x.Email).IsUnique();
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Topic>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(30);
            e.Property(x => x.Code).HasMaxLength(2);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Definition>(e => { e.Property(x => x.Term).HasMaxLength(70); e.Property(x => x.Text).HasMaxLength(512); });
        b.Entity<Procedure>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.VideoSummary).HasMaxLength(1000);
            e.HasOne(x => x.Manager).WithMany().HasForeignKey(x => x.ManagerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.Topic1Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.Topic2Id).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.Topic3Id).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Departments).WithOne().HasForeignKey(x => x.ProcedureId);
            e.HasMany(x => x.Recipients).WithMany().UsingEntity(j => j.ToTable("ProcedureRecipients"));
            e.HasMany(x => x.Questions).WithOne().HasForeignKey(x => x.ProcedureId);
            e.HasMany(x => x.Files).WithOne().HasForeignKey(x => x.ProcedureId);
        });
        b.Entity<ProcedureDepartment>(e =>
        {
            e.ToTable("ProcedureDepartments");
            e.HasKey(x => new { x.ProcedureId, x.DepartmentId });
            e.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<Question>(e => { e.Property(x => x.Text).HasMaxLength(500); e.HasMany(x => x.Options).WithOne().HasForeignKey(x => x.QuestionId); });
        b.Entity<QuestionOption>().Property(x => x.Text).HasMaxLength(500);
        b.Entity<ProcedureFile>(e =>
        {
            e.Property(x => x.FileName).HasMaxLength(255);
            e.Property(x => x.ContentType).HasMaxLength(150);
            e.Property(x => x.StorageKey).HasMaxLength(120);
        });
        b.Entity<Assignment>(e =>
        {
            e.HasIndex(x => new { x.ProcedureId, x.UserId, x.Cycle }).IsUnique();
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.Procedure).WithMany().HasForeignKey(x => x.ProcedureId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<OutgoingMail>(e =>
        {
            e.Property(x => x.To).HasMaxLength(200);
            e.Property(x => x.Subject).HasMaxLength(300);
            e.Property(x => x.LastError).HasMaxLength(500);
            e.HasIndex(x => new { x.SentAt, x.Failed, x.NextAttemptAt });
            e.HasIndex(x => x.AssignmentId);
        });
    }
}
