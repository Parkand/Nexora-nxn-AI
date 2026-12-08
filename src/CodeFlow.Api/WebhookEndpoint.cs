using System.Security.Cryptography;
using CodeFlow.Domain;
using CodeFlow.Infrastructure;
using Npgsql;

namespace CodeFlow.Api;

public static class WebhookEndpoint
{
    public static void Map(WebApplication app,RunStore store,ProjectScope scope,Guid binding,Func<CancellationToken,Task<byte[]>> readSecret)
    {
        app.MapPost($"/hooks/github/{binding:D}",async (HttpRequest request,CancellationToken cancel)=>{
            const int maxBytes=1048576;
            if(!request.HasJsonContentType()) return Results.StatusCode(415);
            if(request.ContentLength>maxBytes) return Results.StatusCode(413);
            string? Header(string name)=>request.Headers.TryGetValue(name,out var values) && values.Count==1 ? values[0] : null;
            var signature=Header("X-Hub-Signature-256");
            var delivery=Header("X-GitHub-Delivery");
            if(signature is not {Length:71} || !signature.StartsWith("sha256=",StringComparison.Ordinal) ||
                !Guid.TryParseExact(delivery,"D",out var id) || id==Guid.Empty || Header("X-GitHub-Event")!="issues")
                return Results.BadRequest();
            var buffer=new byte[maxBytes+1];
            int count=await request.Body.ReadAtLeastAsync(buffer,buffer.Length,false,cancel);
            if(count>maxBytes) return Results.StatusCode(413);
            if(count==0) return Results.BadRequest();
            byte[] key;
            try {key=await readSecret(cancel);}
            catch(Exception error) when(!cancel.IsCancellationRequested && error is IOException or UnauthorizedAccessException or HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or InvalidOperationException)
            {return Results.StatusCode(503);}
            catch(InvalidDataException){return Results.StatusCode(503);}
            try
            {
                await store.ReceiveIssue(scope,binding,buffer.AsMemory(0,count),key,signature,delivery!,"issues",cancel);
                return Results.StatusCode(202);
            }
            catch(Rejected error){return Results.StatusCode(error.Message switch {
                "WEBHOOK_AUTH" or "WEBHOOK_SCOPE"=>403,"WEBHOOK_CONFLICT"=>409,_=>400
            });}
            catch(NpgsqlException){return Results.StatusCode(503);}
            finally {CryptographicOperations.ZeroMemory(key);}
        });
    }
}
