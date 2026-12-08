using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
namespace StudentProjects.Api.Operations;
public sealed class AutomationCoordinator(IServiceScopeFactory scopes,OperationsStore store,TimeProvider clock)
{
 private readonly ConcurrentDictionary<string,SemaphoreSlim> gates=new();
 public async Task Run(string key,Func<CancellationToken,Task> action,CancellationToken ct){
  var definition=JobCatalog.All.Single(j=>j.Id==key);var gate=gates.GetOrAdd(key,_=>new(1,1));if(!await gate.WaitAsync(0,ct))return;
  try{
   // The old workers keep working until the additive schema is installed; the Admin page explicitly reports that requirement.
   if(!await store.Ready(ct)){await action(ct);return;}
   await using var scope=scopes.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();var job=await db.Jobs.SingleOrDefaultAsync(j=>j.Id==key,ct);var now=clock.GetUtcNow();
   if(job is null||!job.Enabled||job.NextCheckAt>now||job.LeaseUntil>now)return;
   var hasWork=true;
   try{var source=scope.ServiceProvider.GetRequiredService<StudentProjects.Infrastructure.Persistence.StudentProjectsDbContext>();
    if(key=="git-schedules")hasWork=await source.GitProgressSchedules.AsNoTracking().AnyAsync(s=>s.Mode!="ONCE"&&(s.Status=="PENDING"||s.Status=="DISPATCHING"||s.Status=="QUEUED")||s.Status=="QUEUED"||s.Status=="DISPATCHING"||s.Status=="PENDING"&&s.ScheduledAt<=now,ct);
    if(key=="assessments")hasWork=await source.AuditEntries.AsNoTracking().AnyAsync(a=>(a.Action==StudentProjects.Api.Services.MilestoneAssessmentRequests.Automatic||a.Action==StudentProjects.Api.Services.MilestoneAssessmentRequests.Manual)&&!source.AuditEntries.Any(d=>d.Action==StudentProjects.Api.Services.MilestoneAssessmentRequests.Done&&d.EntityId==a.Id),ct);
   }catch{ /* The actual worker records a failed attempt when its data source is unavailable. */ }
   if(!hasWork){job.LastCheckedAt=now;job.LastOutcome="NO_WORK";job.NextCheckAt=now.AddSeconds(definition.Seconds);job.LeaseVersion=Guid.NewGuid();try{await db.SaveChangesAsync(ct);}catch(DbUpdateConcurrencyException){}return;}
   var owner=Guid.NewGuid();job.LeaseOwner=owner;job.LeaseUntil=now.AddMinutes(5);job.LastCheckedAt=now;job.LastStartedAt=now;job.LastOutcome="RUNNING";job.NextCheckAt=now.AddSeconds(definition.Seconds);job.LeaseVersion=Guid.NewGuid();
   var interrupted=await (from d in db.RunDetails join r in db.Runs on d.Id equals r.Id where d.JobId==key&&r.FinishedAt==null select new{d,r}).ToListAsync(ct);
   foreach(var old in interrupted){old.r.Status=AutomationRunStatus.FAILED;old.r.FinishedAt=now;old.r.ErrorMessage="Lượt xử lý bị gián đoạn trước khi hoàn tất.";old.d.Outcome="INTERRUPTED";old.d.Summary=old.r.ErrorMessage;}
   var run=new AutomationRun{JobName=key,Status=AutomationRunStatus.PENDING,StartedAt=now,CreatedAt=now,UpdatedAt=now};var detail=new AutomationDetail{Id=run.Id,JobId=key,LeaseOwner=owner};db.Runs.Add(run);db.RunDetails.Add(detail);
   try{await db.SaveChangesAsync(ct);}catch(DbUpdateConcurrencyException){return;}
   using var work=CancellationTokenSource.CreateLinkedTokenSource(ct);using var heartbeatStop=new CancellationTokenSource();var heartbeat=Renew(key,owner,work,heartbeatStop.Token);
   var outcome="SUCCEEDED";var summary="Đã hoàn tất lượt kiểm tra/xử lý hàng đợi theo quy tắc hiện có.";
   try{await action(work.Token);}catch(OperationCanceledException)when(work.IsCancellationRequested){outcome="INTERRUPTED";summary="Lượt xử lý bị gián đoạn; dữ liệu chưa hoàn tất sẽ được bộ xử lý hiện có kiểm tra lại.";}
   catch(Exception ex){outcome="FAILED";summary=OperationsStore.Classify(ex.Message).Message;await store.Fault("automation:"+key,ex,CancellationToken.None);}
   finally{await heartbeatStop.CancelAsync();try{await heartbeat;}catch(OperationCanceledException){}}
   // Fresh state preserves an Admin pause made while this run was executing.
   db.ChangeTracker.Clear();job=await db.Jobs.SingleAsync(j=>j.Id==key,CancellationToken.None);run=await db.Runs.SingleAsync(r=>r.Id==run.Id,CancellationToken.None);detail=await db.RunDetails.SingleAsync(d=>d.Id==run.Id,CancellationToken.None);
   run.Status=outcome=="SUCCEEDED"?AutomationRunStatus.SUCCEEDED:AutomationRunStatus.FAILED;run.FinishedAt=clock.GetUtcNow();run.UpdatedAt=run.FinishedAt.Value;run.ErrorMessage=outcome=="SUCCEEDED"?null:summary;detail.Outcome=outcome;detail.Summary=summary;
   db.Entry(job).State=EntityState.Detached;
   await db.SaveChangesAsync(CancellationToken.None);
   for(var attempt=0;attempt<3;attempt++){
    db.ChangeTracker.Clear();job=await db.Jobs.SingleAsync(j=>j.Id==key,CancellationToken.None);if(job.LeaseOwner!=owner)break;
    job.LeaseUntil=null;job.LeaseOwner=null;job.LastOutcome=outcome;job.LastFinishedAt=run.FinishedAt;job.LeaseVersion=Guid.NewGuid();
    try{await db.SaveChangesAsync(CancellationToken.None);break;}catch(DbUpdateConcurrencyException){ /* Preserve the latest Admin control and retry only the lease metadata. */ }
   }

  }finally{gate.Release();}
 }
 private async Task Renew(string key,Guid owner,CancellationTokenSource work,CancellationToken stop){while(!stop.IsCancellationRequested){await Task.Delay(TimeSpan.FromSeconds(30),stop);try{await using var scope=scopes.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();var row=await db.Jobs.SingleAsync(j=>j.Id==key,stop);if(row.LeaseOwner!=owner){await work.CancelAsync();return;}row.LeaseUntil=clock.GetUtcNow().AddMinutes(5);row.LeaseVersion=Guid.NewGuid();await db.SaveChangesAsync(stop);}catch(DbUpdateConcurrencyException){/* Re-read on the next heartbeat. */}catch(OperationCanceledException)when(stop.IsCancellationRequested){return;}catch{await work.CancelAsync();return;}}}
}
