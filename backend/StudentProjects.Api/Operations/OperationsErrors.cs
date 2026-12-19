using Microsoft.EntityFrameworkCore;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Operations;
public sealed record ErrorGroup(string Id,string Origin,string Code,string Message,string Severity,int Count,DateTimeOffset FirstSeenAt,DateTimeOffset LastSeenAt,string Status,bool Reopened,string Note,Guid Version,Guid SampleId);
public static class OperationsErrors
{
 private sealed record Occurrence(Guid Id,string Origin,string Message,string Severity,DateTimeOffset At);
 private static string Origin(string value)=>value switch{
  "automation:notifications"=>"Kiểm tra hạn và thông báo","automation:git-schedules"=>"Lịch phân tích Git","automation:assessments"=>"Đối chiếu Milestone","git-analysis"=>"Phân tích tiến độ Git","code-analysis"=>"Phân tích mã nguồn","git-schedule"=>"Lịch phân tích Git","http"=>"API ứng dụng",_=>"Hệ thống"};
 public static async Task<ErrorGroup[]> Read(StudentProjectsDbContext source,OperationsDbContext ops,DateTimeOffset from,CancellationToken ct){
  var rows=await ops.Errors.AsNoTracking().Where(e=>e.CreatedAt>=from).Select(e=>new Occurrence(e.Id,e.Origin,e.Message,e.Severity,e.CreatedAt)).ToListAsync(ct);
  var git=await source.GitProgressRuns.AsNoTracking().Where(r=>r.Status=="FAILED"&&(r.CompletedAt??r.CreatedAt)>=from).Select(r=>new Occurrence(r.Id,"git-analysis",r.ErrorMessage??"","error",r.CompletedAt??r.CreatedAt)).ToListAsync(ct);rows.AddRange(git);
  rows.AddRange(await source.CodeAnalysisRuns.AsNoTracking().Where(r=>r.Status=="FAILED"&&(r.CompletedAt??r.CreatedAt)>=from).Select(r=>new Occurrence(r.Id,"code-analysis",r.ErrorMessage??"","error",r.CompletedAt??r.CreatedAt)).ToListAsync(ct));
  var failedIds=await source.GitProgressRuns.AsNoTracking().Where(r=>r.Status=="FAILED").Select(r=>r.Id).ToListAsync(ct);
  rows.AddRange(await source.GitProgressSchedules.AsNoTracking().Where(s=>s.Status=="FAILED"&&(s.FinishedAt??s.CreatedAt)>=from&&(!s.GitProgressRunId.HasValue||!failedIds.Contains(s.GitProgressRunId.Value))).Select(s=>new Occurrence(s.Id,"git-schedule",s.Message,"error",s.FinishedAt??s.CreatedAt)).ToListAsync(ct));
  var cases=await ops.ErrorCases.AsNoTracking().ToDictionaryAsync(c=>c.Id,ct);
  return rows.GroupBy(r=>OperationsStore.Fingerprint(r.Origin,OperationsStore.Classify(r.Message).Code)).Select(g=>{
   var last=g.OrderByDescending(r=>r.At).ThenBy(r=>r.Id).First();var safe=OperationsStore.Classify(last.Message);var saved=cases.GetValueOrDefault(g.Key);var reopened=saved?.Status=="resolved"&&last.At>saved.UpdatedAt;
   var severity=g.Any(r=>r.Severity.Equals("critical",StringComparison.OrdinalIgnoreCase))?"critical":g.Any(r=>r.Severity.Equals("error",StringComparison.OrdinalIgnoreCase))?"error":"warning";
   return new ErrorGroup(g.Key,Origin(last.Origin),safe.Code,safe.Message,severity,g.Count(),g.Min(r=>r.At),last.At,reopened?"open":saved?.Status??"open",reopened,saved?.Note??"",saved?.Version??Guid.Empty,last.Id);
  }).OrderByDescending(g=>g.LastSeenAt).ThenBy(g=>g.Id).ToArray();
 }
}
