using System.Globalization;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;

namespace StudentProjects.Api.Services;

public sealed class WeeklyReport
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid StudentUserId { get; set; }
    public Guid? GitProgressRunId { get; set; }
    public string Title { get; set; } = "";
    public DateOnly WeekStart { get; set; }
    public DateOnly WeekEnd { get; set; }
    public string Summary { get; set; } = "";
    public string FileName { get; set; } = "";
    public int FileSize { get; set; }
    public byte[] FileContent { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

// Keep the additive upload schema separate from the application's existing
// milestone and AI mappings. The same configured SQL Server database is used.
public sealed class WeeklyReportsDbContext(DbContextOptions<WeeklyReportsDbContext> options) : DbContext(options)
{
    public DbSet<WeeklyReport> Reports => Set<WeeklyReport>();
    public DbSet<WordComparisonHistory> Comparisons => Set<WordComparisonHistory>();
    public DbSet<WordComparisonAnnotation> Annotations => Set<WordComparisonAnnotation>();
    protected override void OnModelCreating(ModelBuilder model)
    {
        WordComparisonHistory.Map(model);
        WordComparisonAnnotation.Map(model);
        model.Entity<WeeklyReport>(e =>
        {
            e.ToTable("WeeklyReports"); e.HasKey(x => x.Id);
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Summary).HasMaxLength(4000).IsRequired();
            e.Property(x => x.FileName).HasMaxLength(180).IsRequired();
            e.Property(x => x.WeekStart).HasColumnType("date");
            e.Property(x => x.WeekEnd).HasColumnType("date");
            e.Property(x => x.FileContent).HasColumnType("varbinary(max)").IsRequired();
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });
    }
}

public static class WeeklyReportRules
{
    public const int MaxFileBytes = 10 * 1024 * 1024;
    public const string ContentType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    public static Guid Actor(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) ? actor : Guid.Empty;
    public static bool CanRead(Project project, ClaimsPrincipal user) => Actor(user) != Guid.Empty &&
        (user.IsInRole("Admin") || user.IsInRole("Student") && project.StudentUserId == Actor(user) ||
         user.IsInRole("Lecturer") && project.LecturerUserId == Actor(user));
    public static bool CanSubmit(Project project, ClaimsPrincipal user) =>
        Actor(user) != Guid.Empty && user.IsInRole("Student") && project.StudentUserId == Actor(user);
    public static (DateOnly Start, DateOnly End) Dates(string start, string end)
    {
        if (!DateOnly.TryParseExact(start, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var first) ||
            !DateOnly.TryParseExact(end, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var last) ||
            last < first || last.DayNumber - first.DayNumber > 6)
            throw new InvalidDataException("Chọn ngày bắt đầu và kết thúc trong cùng một khoảng tối đa 7 ngày.");
        return (first, last);
    }
    public static string FileName(string name)
    {
        var value = Path.GetFileName(name.Replace('\\', '/'));
        if (value.Length is 0 or > 180 || value.Any(char.IsControl) ||
            !Path.GetExtension(value).Equals(".docx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Chọn file Word .docx có tên không quá 180 ký tự.");
        return value;
    }
    public static async Task<byte[]> ReadWordAsync(IFormFile file, CancellationToken ct, int maxBytes = MaxFileBytes)
    {
        if(maxBytes<1024*1024||maxBytes>MaxFileBytes)throw new ArgumentOutOfRangeException(nameof(maxBytes));
        _ = FileName(file.FileName);
        if (file.Length <= 0 || file.Length > maxBytes)
            throw new InvalidDataException($"File Word phải có nội dung và không vượt quá {maxBytes/1024/1024} MB.");
        await using var source = file.OpenReadStream();
        using var content = new MemoryStream();
        var buffer = new byte[64 * 1024];
        int read;
        while ((read = await source.ReadAsync(buffer, ct)) != 0)
        {
            if (content.Length + read > maxBytes) throw new InvalidDataException($"File Word tối đa {maxBytes/1024/1024} MB.");
            await content.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        if (content.Length != file.Length) throw new InvalidDataException("File được tải chưa đầy đủ. Hãy chọn lại file.");
        content.Position = 0;
        _ = GitProgressWordComparison.ReadDocument(content);
        return content.ToArray();
    }
}
