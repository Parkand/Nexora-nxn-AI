using System.Security.Cryptography;
using CodeFlow.Domain;

namespace CodeFlow.Infrastructure;

public sealed partial class RunStore
{
    public Task<Guid> ReceiveIssue(ProjectScope scope,Guid bindingId,ReadOnlyMemory<byte> body,
        ReadOnlyMemory<byte> bindingSecret,string signature,string delivery,string eventType,CancellationToken cancel=default)
    {
        if(body.Length is 0 or >1048576) throw new Rejected("WEBHOOK_PAYLOAD");
        var bytes=body.ToArray();
        return Scoped(scope,async (connection,transaction)=>{
            await using var binding=Query(connection,transaction,
                "select repository,installation,workflow_id,version_no from codeflow.issue_bindings where project_id=$1 and binding_id=$2 and enabled for update",
                scope.Project,bindingId);
            long repository,installation,version;
            Guid workflow;
            await using(var reader=await binding.ExecuteReaderAsync(cancel))
            {
                if(!await reader.ReadAsync(cancel)) throw new Rejected("WEBHOOK_SCOPE");
                repository=reader.GetInt64(0); installation=reader.GetInt64(1); workflow=reader.GetGuid(2); version=reader.GetInt64(3);
            }
            var trigger=GitHubWebhook.VerifyIssue(bytes,bindingSecret.Span,signature,delivery,eventType,repository,installation);
            var digest=Convert.ToHexStringLower(SHA256.HashData(bytes));
            await using var lookup=Query(connection,transaction,
                "select run_id,body_digest from codeflow.issue_deliveries where project_id=$1 and binding_id=$2 and (delivery=$3 or (repository=$4 and installation=$5 and issue=$6))",
                scope.Project,bindingId,trigger.Delivery,repository,installation,trigger.Issue);
            await using(var reader=await lookup.ExecuteReaderAsync(cancel))
            {
                if(await reader.ReadAsync(cancel))
                {
                    var existing=reader.GetGuid(0);
                    if(reader.GetString(1)!=digest || await reader.ReadAsync(cancel)) throw new Rejected("WEBHOOK_CONFLICT");
                    return existing;
                }
            }
            await using var start=Query(connection,transaction,"select codeflow.start_version($1,$2,$3,'github',$4,$5,$6)",
                scope.Project,workflow,version,bindingId,trigger.Delivery,digest);
            var run=(Guid)(await start.ExecuteScalarAsync(cancel))!;
            await using var receipt=Query(connection,transaction,
                "insert into codeflow.issue_deliveries(org_id,project_id,binding_id,delivery,repository,installation,issue,body_digest,run_id) values($1,$2,$3,$4,$5,$6,$7,$8,$9)",
                scope.Organization,scope.Project,bindingId,trigger.Delivery,repository,installation,trigger.Issue,digest,run);
            try { await receipt.ExecuteNonQueryAsync(cancel); }
            catch(Npgsql.PostgresException error) when(error.SqlState=="CF001") { throw new Rejected("WEBHOOK_SCOPE"); }
            return run;
        },cancel);
    }
}
