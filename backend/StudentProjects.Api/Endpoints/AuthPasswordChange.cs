using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static partial class AuthEndpoints
{
    public sealed record ChangePasswordInput(string? CurrentPassword, string? NewPassword, string? ConfirmPassword);

    private static async Task<IResult> ChangePassword(ChangePasswordInput? input, ClaimsPrincipal principal,
        StudentProjectsDbContext db, IPasswordHasher<User> hasher, CancellationToken ct)
    {
        if (!TryGetUserId(principal, out var id) || !int.TryParse(principal.FindFirstValue("token_version"),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)) return Results.Unauthorized();
        if (input is null || string.IsNullOrEmpty(input.CurrentPassword) || input.CurrentPassword.Length > 1024 ||
            string.IsNullOrWhiteSpace(input.NewPassword) || input.NewPassword.Length is < 12 or > 128 ||
            string.IsNullOrEmpty(input.ConfirmPassword) || input.ConfirmPassword.Length > 128)
            return Results.BadRequest(new { code = "INVALID_PASSWORD", message = "Nhập mật khẩu hiện tại và mật khẩu mới từ 12 đến 128 ký tự." });
        if (!string.Equals(input.NewPassword, input.ConfirmPassword, StringComparison.Ordinal))
            return Results.BadRequest(new { code = "PASSWORD_CONFIRMATION_MISMATCH", message = "Xác nhận mật khẩu mới chưa khớp." });

        // Lock this account through verification and SaveChanges on SQL Server.
        // Concurrent changes using the same old session cannot both succeed.
        await using var tx = db.Database.IsSqlServer()
            ? await db.Database.BeginTransactionAsync(ct) : null;
        var user = db.Database.IsSqlServer()
            ? await db.Users.FromSqlInterpolated($"SELECT * FROM dbo.Users WITH (UPDLOCK,HOLDLOCK) WHERE Id = {id}").SingleOrDefaultAsync(ct)
            : await db.Users.SingleOrDefaultAsync(u => u.Id == id, ct);
        if (user is null || !user.IsActive || user.TokenVersion != version) return Results.Unauthorized();
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, input.CurrentPassword) == PasswordVerificationResult.Failed)
            return Results.BadRequest(new { code = "CURRENT_PASSWORD_INCORRECT", message = "Mật khẩu hiện tại không đúng." });
        if (hasher.VerifyHashedPassword(user, user.PasswordHash, input.NewPassword) != PasswordVerificationResult.Failed)
            return Results.BadRequest(new { code = "PASSWORD_UNCHANGED", message = "Mật khẩu mới cần khác mật khẩu hiện tại." });

        user.PasswordHash = hasher.HashPassword(user, input.NewPassword);
        user.TokenVersion++;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        db.AuditEntries.Add(new AuditEntry { ActorUserId = id, Action = "USER_PASSWORD_CHANGED", EntityName = "User", EntityId = id });
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
