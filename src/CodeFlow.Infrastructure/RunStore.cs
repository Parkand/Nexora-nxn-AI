using Npgsql;

namespace CodeFlow.Infrastructure;

public readonly record struct ProjectScope(Guid Organization, Guid Project);
public sealed record JobLease(Guid Run, string Node, long Fence, DateTime DeadlineUtc);
public sealed record RunEvent(long Cursor, string Kind, DateTime CreatedUtc);

public sealed partial class RunStore(NpgsqlDataSource source)
{
    private async Task<TResult> Scoped<TResult>(ProjectScope scope, Func<NpgsqlConnection,NpgsqlTransaction,Task<TResult>> operation, CancellationToken cancel)
    {
        if(scope.Organization==Guid.Empty || scope.Project==Guid.Empty) throw new ArgumentException("Missing project scope");
        await using var connection=await source.OpenConnectionAsync(cancel);
        await using var transaction=await connection.BeginTransactionAsync(cancel);
        await using(var context=new NpgsqlCommand("select set_config('codeflow.org',$1,true)",connection,transaction))
        {
            context.Parameters.Add(new NpgsqlParameter<string>{TypedValue=scope.Organization.ToString("D")});
            await context.ExecuteScalarAsync(cancel);
        }
        var result=await operation(connection,transaction);
        await transaction.CommitAsync(cancel);
        return result;
    }

    private static NpgsqlCommand Query(NpgsqlConnection connection,NpgsqlTransaction transaction,string sql,params object[] arguments)
    {
        var command=new NpgsqlCommand(sql,connection,transaction);
        foreach(var argument in arguments) command.Parameters.Add(new NpgsqlParameter{Value=argument});
        return command;
    }

    public Task<Guid> Start(ProjectScope scope,Guid workflow,long version,string sourceKind,Guid actor,Guid key,string digest,CancellationToken cancel=default)
        => Scoped(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,"select codeflow.start_version($1,$2,$3,$4,$5,$6,$7)",scope.Project,workflow,version,sourceKind,actor,key,digest);
            return (Guid)(await command.ExecuteScalarAsync(cancel))!;
        },cancel);

    public Task<JobLease?> Claim(ProjectScope scope,Guid worker,CancellationToken cancel=default)
        => Scoped<JobLease?>(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,"select run_id,node_id,fence,deadline from codeflow.claim_job($1,$2)",scope.Project,worker);
            await using var reader=await command.ExecuteReaderAsync(cancel);
            return await reader.ReadAsync(cancel) ? new(reader.GetGuid(0),reader.GetString(1),reader.GetInt64(2),reader.GetDateTime(3)) : null;
        },cancel);

    public Task<JobLease?> Renew(ProjectScope scope,Guid worker,JobLease lease,CancellationToken cancel=default)
        => Scoped<JobLease?>(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,"select codeflow.renew_job($1,$2,$3,$4,$5)",scope.Project,lease.Run,lease.Node,worker,lease.Fence);
            return await command.ExecuteScalarAsync(cancel) is DateTime deadline ? lease with {DeadlineUtc=deadline} : null;
        },cancel);

    public Task<long?> Complete(ProjectScope scope,Guid worker,JobLease lease,bool passed,CancellationToken cancel=default)
        => Scoped<long?>(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,"select codeflow.complete_job($1,$2,$3,$4,$5,$6)",scope.Project,lease.Run,lease.Node,worker,lease.Fence,passed);
            return await command.ExecuteScalarAsync(cancel) is long cursor ? cursor : null;
        },cancel);

    public Task<long?> Cancel(ProjectScope scope,Guid run,Guid actor,Guid operation,string reason,CancellationToken cancel=default)
        => Scoped<long?>(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,"select codeflow.cancel_run($1,$2,$3,$4,$5)",scope.Project,run,actor,operation,reason);
            return await command.ExecuteScalarAsync(cancel) is long cursor ? cursor : null;
        },cancel);

    public Task<IReadOnlyList<RunEvent>> Events(ProjectScope scope,Guid run,long after,int limit=100,CancellationToken cancel=default)
        => Scoped<IReadOnlyList<RunEvent>>(scope,async (connection,transaction)=>{
            if(after<0 || limit is <1 or >500) throw new ArgumentOutOfRangeException();
            await using var command=Query(connection,transaction,"select cursor,kind,created_at from codeflow.run_events where project_id=$1 and run_id=$2 and cursor>$3 order by cursor limit $4",scope.Project,run,after,limit);
            await using var reader=await command.ExecuteReaderAsync(cancel);
            var events=new List<RunEvent>();
            while(await reader.ReadAsync(cancel)) events.Add(new(reader.GetInt64(0),reader.GetString(1),reader.GetDateTime(2)));
            return events.AsReadOnly();
        },cancel);
}
