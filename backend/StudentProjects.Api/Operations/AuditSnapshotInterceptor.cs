using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Operations;
public sealed class AuditSnapshotInterceptor(IServiceScopeFactory scopes,OperationsStore store,ILogger<AuditSnapshotInterceptor> logger):SaveChangesInterceptor
{
 private readonly ConditionalWeakTable<DbContext,List<AuditDetail>> pending=new();
 public static readonly HashSet<string> Fields=["FullName","Email","IsActive","StudentCode","Faculty","Specialty","Title","Name","Status","StartsAt","EndsAt","IsOpen","DeadlineAt","Points","Outcome","ProposalStatus","ReviewStatus","Enabled","Note"];
 public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData data,InterceptionResult<int> result,CancellationToken ct=default){
  var db=data.Context;if(db is not StudentProjectsDbContext)return base.SavingChangesAsync(data,result,ct);db.ChangeTracker.DetectChanges();var list=new List<AuditDetail>();
  foreach(var audit in db.ChangeTracker.Entries<AuditEntry>().Where(e=>e.State==EntityState.Added).Select(e=>e.Entity)){
   var before=new Dictionary<string,object?>();var after=new Dictionary<string,object?>();var label="";
   foreach(var entry in db.ChangeTracker.Entries().Where(e=>e.Entity is not AuditEntry&&e.State is EntityState.Modified or EntityState.Added or EntityState.Deleted)){
    var matches=entry.Metadata.ClrType.Name==audit.EntityName&&entry.Properties.Any(p=>p.Metadata.Name=="Id"&&Equals(p.CurrentValue,audit.EntityId));
    if(audit.EntityName=="User"&&entry.Entity is StudentProfile or LecturerProfile)matches=entry.Properties.Any(p=>p.Metadata.Name=="UserId"&&Equals(p.CurrentValue,audit.EntityId));if(!matches)continue;
    foreach(var prop in entry.Properties.Where(p=>Fields.Contains(p.Metadata.Name))){
     var old=entry.State==EntityState.Added?null:prop.OriginalValue;var current=entry.State==EntityState.Deleted?null:prop.CurrentValue;
     if(prop.Metadata.Name is "FullName" or "Title" or "Name")label=Convert.ToString(current??old)??label;
     if(!Equals(old,current)){before[prop.Metadata.Name]=old;after[prop.Metadata.Name]=current;}
    }
   }
   list.Add(new(){Id=audit.Id,EntityLabel=label[..Math.Min(label.Length,300)],BeforeJson=JsonSerializer.Serialize(before),AfterJson=JsonSerializer.Serialize(after)});
  }
  pending.Remove(db);pending.Add(db,list);return base.SavingChangesAsync(data,result,ct);
 }
 public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData data,int result,CancellationToken ct=default){
  if(data.Context is not StudentProjectsDbContext source||!pending.TryGetValue(source,out var rows))return result;pending.Remove(source);
  try{if(rows.Count==0||!await store.Ready(ct))return result;var ids=rows.Select(r=>r.Id).ToArray();var events=await source.AuditEntries.AsNoTracking().Where(a=>ids.Contains(a.Id)).ToListAsync(ct);var actors=events.Where(a=>a.ActorUserId!=null).Select(a=>a.ActorUserId!.Value).Distinct().ToArray();var people=await source.Users.AsNoTracking().Where(u=>actors.Contains(u.Id)).ToDictionaryAsync(u=>u.Id,u=>u.FullName,ct);
   await using var scope=scopes.CreateAsyncScope();var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();var existing=await db.AuditDetails.Where(d=>ids.Contains(d.Id)).Select(d=>d.Id).ToListAsync(ct);
   foreach(var row in rows.Where(r=>!existing.Contains(r.Id))){var actor=events.FirstOrDefault(a=>a.Id==row.Id)?.ActorUserId;row.ActorName=actor.HasValue?people.GetValueOrDefault(actor.Value,"Chưa có tên người thực hiện"):"Hệ thống";db.AuditDetails.Add(row);}await db.SaveChangesAsync(ct);
  }catch{logger.LogWarning("A committed audit event has no extended snapshot; original audit remains available.");}return result;
 }
 public override Task SaveChangesFailedAsync(DbContextErrorEventData data,CancellationToken ct=default){if(data.Context is not null)pending.Remove(data.Context);return Task.CompletedTask;}
}
