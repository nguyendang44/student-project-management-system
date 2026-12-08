using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Configuration;
public static class SystemSettingsEndpoints
{
 public sealed record UpdateInput(Guid Version,SystemPreferences? Values);
 public static void MapSystemSettingsEndpoints(this IEndpointRouteBuilder app){
  var admin=app.MapGroup("/api/v1/settings").RequireAuthorization(p=>p.RequireRole("Admin"));
  admin.MapGet("",Read);admin.MapPut("",Save);admin.MapGet("/history",History);
  app.MapGet("/api/v1/system-preferences",async(StudentProjectsDbContext db,HttpResponse response,CancellationToken ct)=>{response.Headers.CacheControl="no-store";var p=await SystemPreferencesStore.Runtime(db,ct);return Results.Ok(SystemPreferencesStore.Public(p.Values));}).RequireAuthorization();
 }
 private static IResult Conflict()=>Results.Conflict(new{code="SETTINGS_CONFLICT",message="Cấu hình đã được người khác thay đổi. Tải lại để xem bản mới trước khi lưu."});
 private static async Task<IResult> Read(SettingsDbContext db,HttpResponse response,TimeProvider clock,CancellationToken ct){
  response.Headers.CacheControl="no-store";if(!await SystemPreferencesStore.Ready(db,ct))return SystemPreferencesStore.Unavailable();
  var row=await db.Settings.AsNoTracking().SingleOrDefaultAsync(s=>s.Key==SystemPreferencesStore.Key,ct);var saved=SystemPreferencesStore.Parse(row?.Value);
  if(row is not null&&saved is null)return Results.Json(new{code="SETTINGS_INVALID",message="Dữ liệu cấu hình không hợp lệ. Liên hệ quản trị database; chưa thể lưu đè cấu hình."},statusCode:503);
  return Results.Ok(new{values=saved?.Values??SystemPreferences.Defaults,version=saved?.Version??Guid.Empty,updatedAt=(DateTimeOffset?)saved?.UpdatedAt,updatedBy=saved?.ActorName,generatedAt=clock.GetUtcNow()});
 }
 private static async Task<IResult> Save(UpdateInput? input,SettingsDbContext db,StudentProjectsDbContext main,ClaimsPrincipal actor,TimeProvider clock,CancellationToken ct){
  if(input?.Values is null||!input.Values.Valid())return Results.BadRequest(new{message="Tên hệ thống từ 1–40 ký tự, mô tả tối đa 120 ký tự; nhắc trước 1, 3 hoặc 7 ngày; file Word từ 1–10 MB."});
  if(!await SystemPreferencesStore.Ready(db,ct))return SystemPreferencesStore.Unavailable();var row=await db.Settings.SingleOrDefaultAsync(s=>s.Key==SystemPreferencesStore.Key,ct);var old=SystemPreferencesStore.Parse(row?.Value);
  if(row is not null&&old is null)return Results.Conflict(new{message="Dữ liệu cấu hình không hợp lệ; không thể ghi đè."});if((old?.Version??Guid.Empty)!=input.Version)return Conflict();
  var values=input.Values.Clean();var before=old?.Values??SystemPreferences.Defaults;
  if(values==before)return Results.Ok(new{values,version=old?.Version??Guid.Empty,updatedAt=(DateTimeOffset?)old?.UpdatedAt,updatedBy=old?.ActorName});
  var who=Guid.Parse(actor.FindFirstValue(ClaimTypes.NameIdentifier)!);var name=await main.Users.Where(u=>u.Id==who).Select(u=>u.FullName).SingleAsync(ct);var now=clock.GetUtcNow();var saved=new SavedPreferences(Guid.NewGuid(),values,now,who,name);
  if(row is null){row=new(){Key=SystemPreferencesStore.Key,CreatedAt=now};db.Settings.Add(row);}row.Value=JsonSerializer.Serialize(saved);row.UpdatedAt=now;
  db.History.Add(new(){Version=saved.Version,Section=SystemPreferencesStore.Sections(before,values),BeforeJson=JsonSerializer.Serialize(before),AfterJson=JsonSerializer.Serialize(values),ActorId=who,ActorName=name,CreatedAt=now});
  db.Audits.Add(new(){ActorUserId=who,Action="SYSTEM_SETTINGS_UPDATED",EntityName="SystemSetting",EntityId=row.Id,CreatedAt=now,UpdatedAt=now});
  try{await db.SaveChangesAsync(ct);}catch(DbUpdateException){return Conflict();}
  return Results.Ok(new{values,version=saved.Version,updatedAt=(DateTimeOffset?)now,updatedBy=name});
 }
 private static async Task<IResult> History(SettingsDbContext db,HttpResponse response,int? page,CancellationToken ct){
  response.Headers.CacheControl="no-store";if(page is <1 or >100000)return Results.BadRequest(new{message="Trang lịch sử không hợp lệ."});if(!await SystemPreferencesStore.Ready(db,ct))return SystemPreferencesStore.Unavailable();
  var rows=await db.History.AsNoTracking().OrderByDescending(h=>h.CreatedAt).ThenBy(h=>h.Id).Skip(((page??1)-1)*10).Take(10).ToListAsync(ct);
  SystemPreferences? Values(string s){try{var v=JsonSerializer.Deserialize<SystemPreferences>(s);return v is not null&&v.Valid()?v:null;}catch(JsonException){return null;}}
  return Results.Ok(new{items=rows.Select(h=>new{h.Id,h.Version,h.Section,h.ActorName,h.CreatedAt,before=Values(h.BeforeJson),after=Values(h.AfterJson)}),total=await db.History.CountAsync(ct),page=page??1,pageSize=10});
 }
}
