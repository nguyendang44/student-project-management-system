using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Endpoints;

public static partial class V08Endpoints
{
    public sealed record NotificationReadInput(Guid[]? Ids);
    private static async Task<IResult> MarkNotificationsRead(NotificationReadInput? input, ClaimsPrincipal user,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var actor = Actor(user);
        if (actor == Guid.Empty) return Results.Unauthorized();
        if (input?.Ids is null || input.Ids.Length is < 1 or > 2000 || input.Ids.Contains(Guid.Empty))
            return Bad("Chọn từ 1 đến 2000 thông báo hợp lệ.");
        var ids = input.Ids.Distinct().ToArray();
        var rows = await db.Notifications.Where(n => ids.Contains(n.Id) && n.RecipientUserId == actor && n.Type.StartsWith("V08:")).ToListAsync(ct);
        // Reject mixed-owner requests before changing any row; do not reveal the foreign recipient.
        if (rows.Count != ids.Length) return Results.NotFound();
        var now = DateTimeOffset.UtcNow;
        foreach (var row in rows.Where(n => !n.IsRead)) { row.IsRead = true; row.UpdatedAt = now; }
        await db.SaveChangesAsync(ct);
        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.RecipientUserId == actor && !n.IsRead && n.Type.StartsWith("V08:"), ct);
        return Results.Ok(new { UnreadCount = unread });
    }
}
