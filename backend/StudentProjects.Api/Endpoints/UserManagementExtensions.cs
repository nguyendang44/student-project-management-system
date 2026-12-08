using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Endpoints;
public static partial class UserManagementEndpoints
{
    public sealed record PasswordResetInput(string? Password);
    private static async Task<IResult> Summary(StudentProjectsDbContext db,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";
        var rows=await db.Users.AsNoTracking().Where(u=>u.RoleId==RoleIds.Student||u.RoleId==RoleIds.Lecturer).Select(u=>new{u.RoleId,u.IsActive}).ToListAsync(ct);
        return Results.Ok(new{total=rows.Count,students=rows.Count(u=>u.RoleId==RoleIds.Student),lecturers=rows.Count(u=>u.RoleId==RoleIds.Lecturer),inactive=rows.Count(u=>!u.IsActive)});
    }
    private static async Task<IResult> ResetPassword(Guid id,PasswordResetInput? input,ClaimsPrincipal actor,StudentProjectsDbContext db,IPasswordHasher<User> hasher,CancellationToken ct)
    {
        if(input?.Password is null||input.Password.Length is <12 or >128)return Invalid("Mật khẩu mới cần từ 12 đến 128 ký tự.");
        var user=await db.Users.SingleOrDefaultAsync(u=>u.Id==id,ct);
        if(user is null||user.RoleId!=RoleIds.Student&&user.RoleId!=RoleIds.Lecturer)return Results.NotFound();
        user.PasswordHash=hasher.HashPassword(user,input.Password);user.TokenVersion++;user.UpdatedAt=DateTimeOffset.UtcNow;
        db.AuditEntries.Add(new(){ActorUserId=Actor(actor),Action="USER_PASSWORD_RESET",EntityName="User",EntityId=id});await db.SaveChangesAsync(ct);
        return Results.Ok(new{message="Đã đặt lại mật khẩu và thu hồi các phiên đăng nhập trước đó."});
    }
    private static IResult ImportTemplate()=>Results.File(StudentWorkbook.Template(),StudentWorkbook.Mime,"mau-danh-sach-sinh-vien.xlsx");
    private static async Task<IResult> ImportStudents(HttpRequest request,ClaimsPrincipal actor,StudentProjectsDbContext db,IPasswordHasher<User> hasher,CancellationToken ct)
    {
        if(!request.HasFormContentType||request.ContentLength>2_000_000)return Invalid("Chọn file .xlsx không quá 1 MB.");
        var form=await request.ReadFormAsync(ct);var file=form.Files.GetFile("file");var password=form["password"].ToString();
        if(file is null||file.Length is <1 or >1_048_576||!file.FileName.EndsWith(".xlsx",StringComparison.OrdinalIgnoreCase)||password.Length is <12 or >128)
            return Invalid("Chọn file .xlsx tối đa 1 MB và mật khẩu ban đầu từ 12 đến 128 ký tự.");
        List<StudentWorkbook.Row> rows;
        try{using var stream=file.OpenReadStream();rows=StudentWorkbook.Read(stream);}
        catch(Exception e) when(e is InvalidDataException or System.Xml.XmlException or System.IO.IOException or ArgumentException or OverflowException){return Invalid("File Excel không đúng mẫu hoặc vượt giới hạn. Hãy dùng mẫu tải từ màn này.");}
        var errors=new List<object>();var emails=new HashSet<string>(StringComparer.OrdinalIgnoreCase);var codes=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var row in rows){var fields=new List<string>();if(!ValidName(row.FullName))fields.Add("Họ tên không hợp lệ");if(!ValidEmail(row.Email))fields.Add("Email không hợp lệ");
            if(string.IsNullOrWhiteSpace(row.StudentCode)||row.StudentCode.Length>40)fields.Add("Mã sinh viên không hợp lệ");if(row.Faculty.Length>200)fields.Add("Khoa quá dài");
            if(!emails.Add(row.Email)||!codes.Add(row.StudentCode))fields.Add("Email hoặc mã sinh viên trùng trong file");
            if(await IsDuplicate(db,row.Email.ToLowerInvariant(),row.StudentCode.ToUpperInvariant(),null,ct))fields.Add("Email hoặc mã sinh viên đã tồn tại");
            if(fields.Count>0)errors.Add(new{row=row.Number,message=string.Join("; ",fields)});
        }
        if(errors.Count>0)return Results.BadRequest(new{code="IMPORT_INVALID",message="Chưa tạo tài khoản nào. Kiểm tra các dòng lỗi.",errors});
        foreach(var row in rows){var user=new User{FullName=row.FullName,Email=row.Email.ToLowerInvariant(),RoleId=RoleIds.Student,IsActive=true};user.PasswordHash=hasher.HashPassword(user,password);
            db.Users.Add(user);db.Students.Add(new(){UserId=user.Id,StudentCode=row.StudentCode.ToUpperInvariant(),Faculty=row.Faculty});
            db.AuditEntries.Add(new(){ActorUserId=Actor(actor),Action="USER_CREATED_FROM_EXCEL",EntityName="User",EntityId=user.Id});}
        try{await db.SaveChangesAsync(ct);}catch(DbUpdateException e) when(UniqueConflict(e)){return Conflict("Email hoặc mã sinh viên vừa được tạo bởi thao tác khác; chưa nhập danh sách. Vui lòng kiểm tra lại.");}
        return Results.Ok(new{created=rows.Count,message=$"Đã tạo {rows.Count} tài khoản sinh viên."});
    }
}
