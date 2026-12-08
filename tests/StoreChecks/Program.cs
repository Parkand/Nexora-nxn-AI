using CodeFlow.Infrastructure;
using Npgsql;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

if(args.Length is not (1 or 3) || !int.TryParse(args[0],out var port)) throw new ArgumentException("Expected isolated test port");
var settings=new NpgsqlConnectionStringBuilder {
    Host="127.0.0.1",Port=port,Database="postgres",Username="cf_store_client",
    Password=Environment.GetEnvironmentVariable("PGPASSWORD") ?? throw new InvalidOperationException("Missing fixture password"),
    MaxPoolSize=2,Timeout=5
};
await using var source=NpgsqlDataSource.Create(settings.ConnectionString);
var store=new RunStore(source);
var org=Guid.Parse("00000000-0000-0000-0000-000000000001");
var scope=new ProjectScope(org,org);
if(args.Length==3)
{
    if(args[1]!="claim-and-wait") throw new ArgumentException("Unexpected test mode");
    var held=await store.Claim(scope,Guid.Parse(args[2])) ?? throw new Exception("Child did not claim the test job");
    Console.WriteLine(JsonSerializer.Serialize(held));
    await Console.Out.FlushAsync();
    await Task.Delay(Timeout.InfiniteTimeSpan);
    return;
}
var workflow=Guid.Parse("00000000-0000-0000-0000-000000000070");
var key=Guid.NewGuid();
var actor=Guid.NewGuid();
var runs=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>store.Start(scope,workflow,1,"workspace",actor,key,new string('a',64))));
if(runs.Distinct().Count()!=1) throw new Exception("Duplicate start");
var workers=new[]{Guid.NewGuid(),Guid.NewGuid()};
var leases=await Task.WhenAll(workers.Select(worker=>store.Claim(scope,worker)));
var winner=Array.FindIndex(leases,lease=>lease!=null);
if(winner<0 || leases.Count(lease=>lease!=null)!=1 || leases[winner]!.Run!=runs[0]) throw new Exception("Duplicate claim");
var lease=leases[winner]!;
if(await store.Complete(scope,workers[1-winner],lease,true)!=null) throw new Exception("Wrong worker accepted");
var receipts=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>store.Complete(scope,workers[winner],lease,true)));
if(receipts.Any(cursor=>cursor!=2)) throw new Exception("Inconsistent completion");
var events=await store.Events(scope,runs[0],1);
if(events.Count!=1 || events[0].Kind!="job.succeeded") throw new Exception("Broken event replay");
var wrongTenant=new ProjectScope(Guid.NewGuid(),scope.Project);
if((await store.Events(wrongTenant,runs[0],0)).Count!=0) throw new Exception("Cross-tenant leak");
try {await store.Start(scope,workflow,1,"workspace",actor,key,new string('b',64)); throw new Exception("Conflict accepted");}
catch(PostgresException error) when(error.SqlState=="22023"){}
if((await store.Events(scope,runs[0],0)).Count!=2) throw new Exception("Pool reuse after rollback failed");
Console.WriteLine("PASS concurrent starts, exclusive claim, completion replay, cursor resume, tenant isolation and rollback");
var recoveryRun=await store.Start(scope,workflow,1,"workspace",actor,Guid.NewGuid(),new string('c',64));
var formerWorker=Guid.NewGuid();
var start=new ProcessStartInfo("dotnet"){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
foreach(var argument in new[]{Assembly.GetExecutingAssembly().Location,args[0],"claim-and-wait",formerWorker.ToString()})
    start.ArgumentList.Add(argument);
using var child=Process.Start(start) ?? throw new Exception("Test worker not started");
JobLease abandoned;
try
{
    var message=await child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
    abandoned=JsonSerializer.Deserialize<JobLease>(message ?? "") ?? throw new Exception("Missing claim");
    if(abandoned.Run!=recoveryRun) throw new Exception("Unexpected run");
}
finally
{
    if(!child.HasExited) child.Kill();
    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
}
var replacement=Guid.NewGuid();
if(await store.Claim(scope,replacement)!=null) throw new Exception("Worker death stole an unexpired lease");
await using(var connection=await source.OpenConnectionAsync())
await using(var transaction=await connection.BeginTransactionAsync())
{
    await using var context=new NpgsqlCommand("select set_config('codeflow.org',$1,true)",connection,transaction);
    context.Parameters.Add(new NpgsqlParameter{Value=org.ToString()});
    await context.ExecuteNonQueryAsync();
    await using var expire=new NpgsqlCommand("update codeflow.jobs set deadline=clock_timestamp()-interval '1 second' where project_id=$1 and run_id=$2 and node_id=$3 and fence=$4 and worker_id=$5",connection,transaction);
    foreach(var value in new object[]{scope.Project,recoveryRun,abandoned.Node,abandoned.Fence,formerWorker})
        expire.Parameters.Add(new NpgsqlParameter{Value=value});
    if(await expire.ExecuteNonQueryAsync()!=1) throw new Exception("Test deadline adjustment failed");
    await transaction.CommitAsync();
}
var reclaimed=await store.Claim(scope,replacement) ?? throw new Exception("Expired claim not recovered");
if(reclaimed.Run!=recoveryRun || reclaimed.Fence<=abandoned.Fence) throw new Exception("Invalid replacement claim");
if(await store.Renew(scope,formerWorker,abandoned)!=null || await store.Complete(scope,formerWorker,abandoned,true)!=null)
    throw new Exception("Abandoned claim accepted");
var renewed=await store.Renew(scope,replacement,reclaimed) ?? throw new Exception("Renewal failed");
if(renewed.DeadlineUtc<=reclaimed.DeadlineUtc || await store.Complete(scope,replacement,renewed,true)!=2 ||
    (await store.Events(scope,recoveryRun,0)).Count!=2) throw new Exception("Incomplete recovery");
Console.WriteLine("PASS process termination after claim, expiry, reclaim, renewal and single completion");
var cancelledRun=await store.Start(scope,workflow,1,"workspace",actor,Guid.NewGuid(),new string('d',64));
var activeLease=await store.Claim(scope,replacement) ?? throw new Exception("No cancellable job");
var cancellation=Guid.NewGuid();
if(await store.Cancel(wrongTenant,cancelledRun,actor,cancellation,"stop")!=null) throw new Exception("Foreign cancellation");
var cancellations=await Task.WhenAll(Enumerable.Range(0,4).Select(_=>store.Cancel(scope,cancelledRun,actor,cancellation,"stop")));
if(cancellations.Any(cursor=>cursor!=2) || await store.Renew(scope,replacement,activeLease)!=null ||
    await store.Complete(scope,replacement,activeLease,true)!=null || await store.Claim(scope,replacement)!=null)
    throw new Exception("Cancellation did not revoke lease");
var history=await store.Events(scope,cancelledRun,0);
if(history.Count!=2 || history[1].Kind!="run.cancelled") throw new Exception("Wrong cancellation history");
try { await store.Cancel(scope,cancelledRun,actor,cancellation,"different"); throw new Exception("Conflicting replay accepted"); }
catch(PostgresException error) when(error.SqlState=="22023"){}
var queuedRun=await store.Start(scope,workflow,1,"workspace",actor,Guid.NewGuid(),new string('e',64));
if(await store.Cancel(scope,queuedRun,actor,Guid.NewGuid(),"queued cancellation")!=2 ||
    await store.Claim(scope,replacement)!=null) throw new Exception("Cancelled job dispatched");
for(var attempt=0;attempt<8;attempt++)
{
    var raceRun=await store.Start(scope,workflow,1,"workspace",actor,Guid.NewGuid(),new string('f',64));
    var raceLease=await store.Claim(scope,replacement) ?? throw new Exception("Missing race claim");
    var outcomes=await Task.WhenAll(store.Cancel(scope,raceRun,actor,Guid.NewGuid(),"race"),store.Complete(scope,replacement,raceLease,true));
    var raceEvents=await store.Events(scope,raceRun,0);
    if(outcomes.Count(cursor=>cursor==2)!=1 || raceEvents.Count!=2 ||
        raceEvents[1].Kind!=(outcomes[0]==2?"run.cancelled":"job.succeeded")) throw new Exception("Inconsistent terminal event");
}
Console.WriteLine("PASS queued and leased cancellation, replay, scope, cancel/complete races");
var hookBinding=Guid.Parse("00000000-0000-0000-0000-000000000072");
var hookSecret=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
var hookBody=System.Text.Encoding.UTF8.GetBytes("""{"action":"opened","repository":{"id":22},"installation":{"id":33},"issue":{"number":7}}""");
string Sign(byte[] body)=>"sha256="+Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(hookSecret,body));
var hookDelivery=Guid.NewGuid().ToString("D");
Task<Guid> Receive(byte[] payload,string delivery,string signature)=>store.ReceiveIssue(scope,hookBinding,payload,hookSecret,signature,delivery,"issues");
var hookSignature=Sign(hookBody);
try { await Receive(hookBody,hookDelivery,"sha256="+new string('0',64)); throw new Exception("Invalid signature accepted"); }
catch(CodeFlow.Domain.Rejected error) when(error.Message=="WEBHOOK_AUTH"){}
var mismatch=System.Text.Encoding.UTF8.GetBytes("""{"action":"opened","repository":{"id":23},"installation":{"id":33},"issue":{"number":7}}""");
try { await Receive(mismatch,hookDelivery,Sign(mismatch)); throw new Exception("Foreign repository accepted"); }
catch(CodeFlow.Domain.Rejected error) when(error.Message=="WEBHOOK_SCOPE"){}
if(await store.Claim(scope,replacement)!=null) throw new Exception("Rejected delivery enqueued work");
var hookRuns=await Task.WhenAll(Enumerable.Range(0,8).Select(_=>Receive(hookBody,hookDelivery,hookSignature)));
if(hookRuns.Distinct().Count()!=1 || await Receive(hookBody,Guid.NewGuid().ToString("D"),hookSignature)!=hookRuns[0])
    throw new Exception("Replayed issue started multiple runs");
var mutated=System.Text.Encoding.UTF8.GetBytes("""{"action":"opened","repository":{"id":22},"installation":{"id":33},"issue":{"number":8}}""");
try { await Receive(mutated,hookDelivery,Sign(mutated)); throw new Exception("Conflicting delivery accepted"); }
catch(CodeFlow.Domain.Rejected error) when(error.Message=="WEBHOOK_CONFLICT"){}
if((await store.Claim(scope,replacement))?.Run!=hookRuns[0] || await store.Claim(scope,replacement)!=null ||
    (await store.Events(scope,hookRuns[0],0)).Count!=1) throw new Exception("Unexpected webhook queue or history");
Console.WriteLine("PASS signed GitHub issue to queue, duplicate deliveries, binding scope and conflicting payload");
await HttpChecks.Run(store,scope,hookBinding,replacement);
var consentBody=System.Text.Encoding.UTF8.GetBytes("""{"action":"opened","repository":{"id":22},"installation":{"id":33},"issue":{"number":9090}}""");
var consentDelivery=Guid.NewGuid().ToString("D");
await using(var fixtureConnection=await source.OpenConnectionAsync())
{
    async Task ExecuteFixture(string sql)
    {
        await using var transaction=await fixtureConnection.BeginTransactionAsync();
        await using var context=new NpgsqlCommand("select set_config('codeflow.org',$1,true)",fixtureConnection,transaction);
        context.Parameters.Add(new NpgsqlParameter{Value=org.ToString()});
        await context.ExecuteScalarAsync();
        await using var update=new NpgsqlCommand(sql,fixtureConnection,transaction);
        update.Parameters.Add(new NpgsqlParameter{Value=hookBinding});
        if(await update.ExecuteNonQueryAsync()!=1) throw new Exception("Fixture update failed");
        await transaction.CommitAsync();
    }
    async Task ExpectDenied()
    {
        try {await Receive(consentBody,consentDelivery,Sign(consentBody)); throw new Exception("Missing consent gate");}
        catch(CodeFlow.Domain.Rejected error) when(error.Message=="WEBHOOK_SCOPE"){}
        if(await store.Claim(scope,replacement)!=null) throw new Exception("Rejected delivery left a job behind");
    }
    await ExecuteFixture("update codeflow.issue_bindings set device_id=null where binding_id=$1");
    await ExpectDenied();
    await ExecuteFixture("update codeflow.issue_bindings set device_id=gen_random_uuid() where binding_id=$1");
    await ExpectDenied();
    await ExecuteFixture("update codeflow.issue_bindings set device_id=(select device_id from codeflow.issue_device_grants where binding_id=$1) where binding_id=$1");
    await ExecuteFixture("update codeflow.issue_device_grants set revoked_at=clock_timestamp() where binding_id=$1");
    await ExpectDenied();
    await ExecuteFixture("update codeflow.issue_device_grants set revoked_at=null,issued_at=clock_timestamp()-interval '2 hours',expires_at=clock_timestamp()-interval '1 hour' where binding_id=$1");
    await ExpectDenied();
    await ExecuteFixture("update codeflow.issue_device_grants set expires_at=clock_timestamp()+interval '1 hour' where binding_id=$1");
    var consentRun=await Receive(consentBody,consentDelivery,Sign(consentBody));
    if((await store.Claim(scope,replacement))?.Run!=consentRun) throw new Exception("Authorized retry missing");
}
Console.WriteLine("PASS device consent: missing, wrong device, revoked, expired, authorized retry");
