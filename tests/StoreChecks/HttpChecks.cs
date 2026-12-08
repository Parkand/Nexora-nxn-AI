using System.Net;
using System.Security.Cryptography;
using System.Text;
using CodeFlow.Api;
using CodeFlow.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

internal static class HttpChecks
{
    private sealed class VaultFixture(string expectedPath,string secret):HttpMessageHandler
    {
        public bool Offline;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel)
        {
            if(request.Method!=HttpMethod.Get || request.RequestUri?.AbsolutePath!=expectedPath ||
                request.Headers.GetValues("X-Vault-Token").Single()!="test-token") throw new Exception("Vault request mismatch");
            return Task.FromResult(new HttpResponseMessage(Offline?HttpStatusCode.ServiceUnavailable:HttpStatusCode.OK){
                Content=new StringContent(System.Text.Json.JsonSerializer.Serialize(new{data=new{data=new{webhookSecret=secret}}}))
            });
        }
    }

    public static async Task Run(RunStore store,ProjectScope scope,Guid binding,Guid worker)
    {
        var builder=WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var app=builder.Build();
        var secret=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var fixture=new VaultFixture($"/v1/secret/data/codeflow/{scope.Organization:D}/{scope.Project:D}/github/{binding:D}",secret);
        using var vault=new HttpClient(fixture){BaseAddress=new Uri("https://vault.test/")};
        var tokenFile=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(tokenFile,"test-token");
            WebhookEndpoint.Map(app,store,scope,binding,new VaultKeyReader(vault,tokenFile,scope,binding).Read);
            await app.StartAsync();
            using var client=new HttpClient{BaseAddress=new Uri(app.Urls.Single())};
            const string body="""{"action":"opened","repository":{"id":22},"installation":{"id":33},"issue":{"number":1234}}""";
            var signature="sha256="+Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret),Encoding.UTF8.GetBytes(body)));
            var delivery=Guid.NewGuid().ToString("D");
            async Task<HttpStatusCode> Post(string signed)
            {
                using var message=new HttpRequestMessage(HttpMethod.Post,$"/hooks/github/{binding:D}"){Content=new StringContent(body,Encoding.UTF8,"application/json")};
                message.Headers.Add("X-GitHub-Event","issues"); message.Headers.Add("X-GitHub-Delivery",delivery);
                message.Headers.Add("X-Hub-Signature-256",signed);
                using var result=await client.SendAsync(message);
                return result.StatusCode;
            }
            fixture.Offline=true;
            if(await Post(signature)!=HttpStatusCode.ServiceUnavailable) throw new Exception("Vault failure not surfaced");
            fixture.Offline=false;
            if(await Post("sha256="+new string('0',64))!=HttpStatusCode.Forbidden || await store.Claim(scope,worker)!=null)
                throw new Exception("Unsigned or unavailable request queued");
            if(await Post(signature)!=HttpStatusCode.Accepted || await Post(signature)!=HttpStatusCode.Accepted ||
                await store.Claim(scope,worker)==null || await store.Claim(scope,worker)!=null) throw new Exception("HTTP replay failed");
        }
        finally {await app.StopAsync(); File.Delete(tokenFile);}
        Console.WriteLine("PASS HTTP webhook to PostgreSQL with Vault KV contract, outage and replay");
    }
}
