using System.Security.Cryptography;
using System.Text;
using CodeFlow.Domain;

namespace CodeFlow.Infrastructure;

public sealed record PairingChallenge(ProjectScope Scope,Guid Device,byte[] Nonce,DateTime ExpiresUtc)
{
    public byte[] ProofBytes() => Encoding.ASCII.GetBytes($"Nexora.CodeFlow/Pairing/1:{Scope.Organization:D}:{Scope.Project:D}:{Device:D}:{Convert.ToHexString(Nonce)}");
}

public sealed partial class RunStore
{
    private static ECDsa OpenDeviceKey(byte[] publicKey)
    {
        var key=ECDsa.Create();
        try
        {
            key.ImportSubjectPublicKeyInfo(publicKey,out var consumed);
            if(consumed!=publicKey.Length || key.ExportParameters(false).Curve.Oid.Value!="1.2.840.10045.3.1.7")
                throw new CryptographicException();
            return key;
        }
        catch {key.Dispose();throw;}
    }

    public Task<PairingChallenge> BeginPairing(ProjectScope scope,ReadOnlyMemory<byte> publicKey,CancellationToken cancel=default)
    {
        if(publicKey.Length is <64 or >256) throw new Rejected("DEVICE_KEY");
        var bytes=publicKey.ToArray();
        try {using var key=OpenDeviceKey(bytes);}
        catch(CryptographicException){throw new Rejected("DEVICE_KEY");}
        var device=Guid.NewGuid();
        var nonce=RandomNumberGenerator.GetBytes(32);
        return Scoped(scope,async (connection,transaction)=>{
            await using var command=Query(connection,transaction,
                "insert into codeflow.device_pairings(org_id,project_id,device_id,challenge,public_key) values($1,$2,$3,$4,$5) returning expires_at",
                scope.Organization,scope.Project,device,nonce,bytes);
            return new PairingChallenge(scope,device,nonce,(DateTime)(await command.ExecuteScalarAsync(cancel))!);
        },cancel);
    }

    public Task<bool> ConfirmPairing(ProjectScope scope,Guid device,Guid authorizedActor,ReadOnlyMemory<byte> signature,CancellationToken cancel=default)
        => Scoped(scope,async (connection,transaction)=>{
            if(authorizedActor==Guid.Empty || signature.Length!=64) return false;
            await using var select=Query(connection,transaction,
                "select challenge,public_key,expires_at from codeflow.device_pairings where project_id=$1 and device_id=$2 and confirmed_at is null and revoked_at is null and expires_at>clock_timestamp() for update",scope.Project,device);
            await using(var reader=await select.ExecuteReaderAsync(cancel))
            {
                if(!await reader.ReadAsync(cancel)) return false;
                var challenge=new PairingChallenge(scope,device,reader.GetFieldValue<byte[]>(0),reader.GetDateTime(2));
                using var key=OpenDeviceKey(reader.GetFieldValue<byte[]>(1));
                if(!key.VerifyData(challenge.ProofBytes(),signature.Span,HashAlgorithmName.SHA256,DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) return false;
            }
            await using var update=Query(connection,transaction,"update codeflow.device_pairings set confirmed_at=clock_timestamp(),confirmed_by=$3 where project_id=$1 and device_id=$2 and expires_at>clock_timestamp()",scope.Project,device,authorizedActor);
            return await update.ExecuteNonQueryAsync(cancel)==1;
        },cancel);

    public Task<bool> RevokePairing(ProjectScope scope,Guid device,CancellationToken cancel=default)
        => Scoped(scope,async (connection,transaction)=>{
            await using var update=Query(connection,transaction,"update codeflow.device_pairings set revoked_at=clock_timestamp() where project_id=$1 and device_id=$2 and revoked_at is null",scope.Project,device);
            return await update.ExecuteNonQueryAsync(cancel)==1;
        },cancel);
}
