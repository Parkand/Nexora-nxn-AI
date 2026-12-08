using CodeFlow.Infrastructure;
using Npgsql;

if(args.Length!=1 || !int.TryParse(args[0],out var port)) throw new ArgumentException("Expected isolated test port");
var settings=new NpgsqlConnectionStringBuilder {
    Host="127.0.0.1",Port=port,Database="postgres",Username="cf_store_client",
    Password=Environment.GetEnvironmentVariable("PGPASSWORD") ?? throw new InvalidOperationException("Missing fixture password"),
    MaxPoolSize=2,Timeout=5
};
await using var source=NpgsqlDataSource.Create(settings.ConnectionString);
var store=new RunStore(source);
var org=Guid.Parse("00000000-0000-0000-0000-000000000001");
var scope=new ProjectScope(org,org);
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
