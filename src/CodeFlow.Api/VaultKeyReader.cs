using System.Text;
using System.Text.Json;
using CodeFlow.Infrastructure;

namespace CodeFlow.Api;

public sealed class VaultKeyReader(HttpClient client,string tokenFile,ProjectScope scope,Guid binding)
{
    public async Task<byte[]> Read(CancellationToken cancel)
    {
        var token=(await File.ReadAllTextAsync(tokenFile,cancel)).Trim();
        if(token.Length is <1 or >8192 || token.Any(char.IsControl)) throw new InvalidDataException();
        using var request=new HttpRequestMessage(HttpMethod.Get,$"/v1/secret/data/codeflow/{scope.Organization:D}/{scope.Project:D}/github/{binding:D}");
        request.Headers.Add("X-Vault-Token",token);
        using var response=await client.SendAsync(request,cancel);
        response.EnsureSuccessStatusCode();
        using var document=JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(cancel),
            new JsonDocumentOptions{MaxDepth=16,AllowDuplicateProperties=false});
        if(!document.RootElement.TryGetProperty("data",out var envelope) || !envelope.TryGetProperty("data",out var data) ||
            !data.TryGetProperty("webhookSecret",out var secret) || secret.ValueKind!=JsonValueKind.String ||
            secret.GetString() is not {} value || Encoding.UTF8.GetByteCount(value) is <32 or >4096)
            throw new InvalidDataException();
        return Encoding.UTF8.GetBytes(value);
    }
}
