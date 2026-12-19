using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
namespace StudentProjects.Api.Operations;
public sealed class OperationsStore(IServiceScopeFactory scopes,TimeProvider clock,ILogger<OperationsStore> logger)
{
 public async Task<bool> Ready(CancellationToken ct){try{await using var s=scopes.CreateAsyncScope();var db=s.ServiceProvider.GetRequiredService<OperationsDbContext>();if(!db.Database.IsSqlServer())return true;
  var c=db.Database.GetDbConnection();await c.OpenAsync(ct);await using var cmd=c.CreateCommand();cmd.CommandText="SELECT CASE WHEN OBJECT_ID('dbo.AdminAutomationJobs','U') IS NOT NULL AND COL_LENGTH('dbo.AdminAutomationJobs','LeaseVersion') IS NOT NULL AND OBJECT_ID('dbo.AdminAutomationRunDetails','U') IS NOT NULL AND OBJECT_ID('dbo.AdminAuditDetails','U') IS NOT NULL AND OBJECT_ID('dbo.AdminErrorCases','U') IS NOT NULL AND OBJECT_ID('dbo.AutomationRuns','U') IS NOT NULL AND OBJECT_ID('dbo.SystemErrors','U') IS NOT NULL THEN 1 ELSE 0 END";return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct))==1;
 }catch(OperationCanceledException)when(ct.IsCancellationRequested){throw;}catch{return false;}}
 public static (string Code,string Message) Classify(string? text){var t=(text??"").ToLowerInvariant();return t.Contains("429")||t.Contains("rate limit")||t.Contains("rate_limit")?("RATE_LIMIT","Dịch vụ bên ngoài đang giới hạn yêu cầu."):
  t.Contains("timeout")||t.Contains("timed out")||t.Contains("quá thời gian")?("TIMEOUT","Thao tác kỹ thuật vượt quá thời gian chờ."):
  t.Contains("ai_unavailable")||t.Contains("ollama")||t.Contains("11434")||t.Contains("dịch vụ ai")?("AI_UNAVAILABLE","Không kết nối hoặc nhận được kết quả từ dịch vụ AI."):
  t.Contains("github")?("GITHUB_UNAVAILABLE","Không hoàn tất kết nối hoặc xử lý dữ liệu GitHub."):("TECHNICAL_ERROR","Đã ghi nhận lỗi kỹ thuật. Tra cứu log máy chủ bằng mã đối chiếu.");}
 public async Task<Guid?> Fault(string origin,Exception exception,CancellationToken ct){try{if(!await Ready(ct))return null;await using var s=scopes.CreateAsyncScope();var db=s.ServiceProvider.GetRequiredService<OperationsDbContext>();var safe=Classify(exception.Message);var now=clock.GetUtcNow();var row=new SystemError{Origin=origin[..Math.Min(origin.Length,200)],Severity="error",Message=safe.Code+": "+safe.Message,CreatedAt=now,UpdatedAt=now};db.Errors.Add(row);await db.SaveChangesAsync(ct);logger.LogError("Operations fault {ErrorId} in {Origin}; type {ExceptionType}; stack {Stack}",row.Id,origin,exception.GetType().Name,exception.StackTrace);return row.Id;}catch{return null;}}
 public static string Fingerprint(string origin,string code)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(origin+"|"+code))).ToLowerInvariant();
 public static IResult Unavailable()=>Results.Json(new{code="OPERATIONS_SCHEMA_REQUIRED",message="Cấu trúc database quản trị chưa đầy đủ. Liên hệ quản trị viên kiểm tra database của ứng dụng."},statusCode:503);
}
