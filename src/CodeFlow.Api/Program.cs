using System.Net;
using CodeFlow.Api;
using CodeFlow.Infrastructure;
using Npgsql;

var builder=WebApplication.CreateBuilder(args);
builder.WebHost.ConfigureKestrel(server=>{
    server.AddServerHeader=false;
    server.Limits.MaxRequestBodySize=1048576;
    server.Limits.MaxConcurrentConnections=32;
    server.Listen(IPAddress.Loopback,7443,listener=>listener.UseHttps());
});
var app=builder.Build();
app.MapGet("/health/live",()=>Results.NoContent());
if(builder.Configuration.GetValue<bool>("Webhook:Enabled"))
{
    string Required(string key)=>builder.Configuration[key] is {Length:>0} value ? value : throw new InvalidOperationException($"Missing {key}");
    var scope=new ProjectScope(Guid.Parse(Required("Webhook:Org")),Guid.Parse(Required("Webhook:Project")));
    var binding=Guid.Parse(Required("Webhook:Binding"));
    var address=new Uri(Required("Webhook:VaultOrigin"));
    if(address.Scheme!="https" || address.UserInfo!="" || address.PathAndQuery!="/" || address.Fragment!="")
        throw new InvalidOperationException("Expected an HTTPS Vault origin");
    var client=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false,UseCookies=false}){
        BaseAddress=address,Timeout=TimeSpan.FromSeconds(5),MaxResponseContentBufferSize=65536
    };
    var tokenFile=Required("Webhook:VaultTokenFile");
    var database=NpgsqlDataSource.Create(Required("ConnectionStrings:Webhook"));
    app.Lifetime.ApplicationStopped.Register(()=>{client.Dispose();database.Dispose();});
    WebhookEndpoint.Map(app,new RunStore(database),scope,binding,
        new VaultKeyReader(client,tokenFile,scope,binding).Read);
}
await app.RunAsync();
