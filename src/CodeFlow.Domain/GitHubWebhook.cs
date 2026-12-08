using System.Security.Cryptography;
using System.Text.Json;

namespace CodeFlow.Domain;

public sealed record IssueTrigger(Guid Delivery,long Repository,long Installation,long Issue);
public static class GitHubWebhook
{
    public static IssueTrigger VerifyIssue(ReadOnlySpan<byte> body,ReadOnlySpan<byte> secret,string signature,
        string delivery,string eventType,long expectedRepository,long expectedInstallation)
    {
        if(body.Length is 0 or > 1048576 || secret.Length < 32 || signature.Length != 71 ||
            !signature.StartsWith("sha256=",StringComparison.Ordinal)) throw new Rejected("WEBHOOK_AUTH");
        Span<byte> supplied=stackalloc byte[32];
        if(Convert.FromHexString(signature.AsSpan(7),supplied,out var consumed,out var written)!=System.Buffers.OperationStatus.Done ||
            consumed!=64 || written!=32 || !CryptographicOperations.FixedTimeEquals(HMACSHA256.HashData(secret,body),supplied))
            throw new Rejected("WEBHOOK_AUTH");
        if(eventType!="issues" || !Guid.TryParseExact(delivery,"D",out var deliveryId) || deliveryId==Guid.Empty)
            throw new Rejected("WEBHOOK_EVENT");
        try
        {
            using var document=JsonDocument.Parse(body.ToArray(),new JsonDocumentOptions{MaxDepth=32,AllowDuplicateProperties=false});
            var root=document.RootElement;
            if(root.GetProperty("action").GetString()!="opened") throw new Rejected("WEBHOOK_EVENT");
            var repo=root.GetProperty("repository").GetProperty("id").GetInt64();
            var install=root.GetProperty("installation").GetProperty("id").GetInt64();
            var issue=root.GetProperty("issue").GetProperty("number").GetInt64();
            if(repo<=0 || install<=0 || issue<=0 || repo!=expectedRepository || install!=expectedInstallation)
                throw new Rejected("WEBHOOK_SCOPE");
            return new(deliveryId,repo,install,issue);
        }
        catch(Exception error) when(error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {throw new Rejected("WEBHOOK_PAYLOAD");}
    }
}
