using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace StudentProjects.Api.Services;

// Mutable lecturer commentary and original Word provenance are separate from the
// immutable, server-verified comparison score, original text and Git citations.
public sealed class WordComparisonAnnotation
{
    public Guid ComparisonId { get; set; }
    public string SourceKind { get; set; } = "unknown";
    public string Text { get; set; } = "";
    public Guid? ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public DateTimeOffset? UpdatedAt { get; set; }
    public Guid Version { get; set; } = Guid.NewGuid();
    public static void Map(ModelBuilder model)
    {
        model.Entity<WordComparisonAnnotation>(e => {
            e.ToTable("WordComparisonAnnotations"); e.HasKey(x => x.ComparisonId);
            e.Property(x => x.SourceKind).HasMaxLength(16);
            e.Property(x => x.Text).HasMaxLength(4000);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.Version).IsConcurrencyToken();
            e.HasOne<WordComparisonHistory>().WithOne().HasForeignKey<WordComparisonAnnotation>(x => x.ComparisonId).OnDelete(DeleteBehavior.Cascade);
        });
    }
    public static async Task<bool> CaptureSourceAsync(WeeklyReportsDbContext db, IEnumerable<Guid> comparisons,
        string source, CancellationToken ct)
    {
        var ids = comparisons.ToArray();
        try
        {
            if (!await AvailableAsync(db, ct)) return false;
            var saved = await db.Annotations.Where(a => ids.Contains(a.ComparisonId)).ToDictionaryAsync(a => a.ComparisonId, ct);
            foreach (var id in ids)
                if (!saved.TryGetValue(id, out var row)) db.Annotations.Add(new() { ComparisonId = id, SourceKind = source });
                else if (row.SourceKind == "unknown") row.SourceKind = source;
            return true;
        }
        catch (DbException) { return false; } // Old installations can still save/read their original snapshots.
    }
    public static async Task<bool> AvailableAsync(WeeklyReportsDbContext db, CancellationToken ct) =>
        !db.Database.IsSqlServer() || await db.Database.SqlQuery<int>($"SELECT CASE WHEN OBJECT_ID(N'dbo.WordComparisonAnnotations', N'U') IS NULL THEN 0 ELSE 1 END AS [Value]").SingleAsync(ct) == 1;
}
