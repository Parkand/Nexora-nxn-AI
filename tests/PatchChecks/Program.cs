using System.Text;
using CodeFlow.Domain;
var bytes = Encoding.UTF8.GetPreamble().Concat("one\r\ntwo\r\n"u8.ToArray()).ToArray();
var files = new Dictionary<string,byte[]> { ["src/A.cs"] = bytes };
var hash = Patch.Hash(bytes);
var update = new Operation("update","src/A.cs",hash,Edits:[new("two","three"),new("one","two")]);
var create = new Operation("create","src/B.cs",Text:"sample");
IReadOnlyList<Change> Run(params Operation[] operations) => Patch.Preview(files,operations,new HashSet<string>{"src/A.cs","src/B.cs"});
void Reject(string reason, params Operation[] operations)
{
    try { Run(operations); }
    catch (Rejected error) when (error.Message == reason) { Console.WriteLine("PASS " + reason); return; }
    throw new Exception("Expected " + reason);
}
var changes = Run(create,update);
if (changes.Count != 2 || changes[0].After != "sample" || changes[1].After != "two\r\nthree\r\n" ||
    changes[1].AfterHash != Patch.Hash(Encoding.UTF8.GetPreamble().Concat("two\r\nthree\r\n"u8.ToArray()).ToArray())) throw new Exception("Incorrect candidate");
Console.WriteLine("PASS multi-file, original ranges, BOM and CRLF");
Reject("STALE_INPUT",create,update with {ExpectedSha256 = "bad"});
Reject("AMBIGUOUS_EDIT",update with {Edits=[new("\r\n","x")]});
Reject("OVERLAP",update with {Edits=[new("one","x"),new("ne","y")]});
Reject("INVALID_PATH",create with {Path="../X.cs"});
Reject("INVALID_PATH",create with {Path=".git/config"});
Reject("INVALID_PATH",create with {Path="src/AUX.txt"});
Reject("SCOPE_OR_DUPLICATE",create with {Path="src/C.cs"});
Reject("SCOPE_OR_DUPLICATE",update,update);
Reject("INVALID_OPERATION",new Operation("delete","src/A.cs",hash));
Reject("INVALID_TEXT",create with { Text="x\0y" });
if(files.Count != 1 || Patch.Hash(files["src/A.cs"]) != hash) throw new Exception("Modified snapshot");
Console.WriteLine("PASS snapshot unchanged");
var scope = new HashSet<string>{"src/A.cs","src/B.cs","package.json","ci/publish.ps1"};
var candidate = Candidate.Build(files,[create,update],scope);
if (candidate.Changes[1].Diff != "--- a/src/A.cs\n+++ b/src/A.cs\n@@ -1,2 +1,2 @@\n-one\r\n-two\r\n+two\r\n+three\r\n" ||
    candidate.Files[1].Sha256 != Patch.Hash("sample"u8.ToArray()) ||
    Candidate.Build(files,[update,create],scope).CandidateDigest != candidate.CandidateDigest) throw new Exception("Incorrect manifest or diff");
Console.WriteLine("PASS multi-file diff and deterministic manifest");
void MustReject(string reason, Action action)
{
    try { action(); }
    catch(Rejected error) when(error.Message == reason){Console.WriteLine("PASS "+reason);return;}
    throw new Exception("Expected "+reason);
}
MustReject("PROTECTED_PATH",()=>Candidate.Build(files,[create,create with {Path="package.json"}],scope));
MustReject("HARD_DENY",()=>Candidate.Build(files,[create with {Path="ci/publish.ps1"}],scope,policy:new ProjectPaths([],[],["ci/publish.ps1"])));
MustReject("PROTECTED_PATH",()=>Candidate.Build(files,[update],scope,policy:new ProjectPaths([],["src"],[])));
var binary = new byte[]{0xff,0xfe};
MustReject("INVALID_TEXT",()=>Candidate.Build(new Dictionary<string,byte[]>{{"src/A.cs",binary}},[create,update with {ExpectedSha256=Patch.Hash(binary)}],scope));
var deleted = Candidate.Build(files,[new Operation("delete","src/A.cs",hash)],scope,true);
if (deleted.Files.Count != 0 || deleted.Changes[0].AfterHash != null) throw new Exception("Incorrect deletion");
Console.WriteLine("PASS deletion removes entry");
ControlNode[] graph=[new("entry",ControlKind.Entry),new("choose",ControlKind.Branch),new("left",ControlKind.Step),
    new("right",ControlKind.Step),new("join",ControlKind.JoinAny),new("finish",ControlKind.Finish)];
Route[] routes=[new("entry","next","choose"),new("choose","true","left"),new("choose","false","right"),
    new("left","next","join"),new("right","next","join"),new("join","next","finish")];
var decisions=new Dictionary<string,bool>{{"choose",true}};
var trace=ControlFlow.Compile(graph,routes.Reverse().ToArray()).Evaluate(decisions);
if(trace.Single(item=>item.Node=="right").Active || !trace[^1].Active || trace.Single(item=>item.Node=="join").ActiveInputs.Single().From!="left")
    throw new Exception("Incorrect branch or join");
graph[4]=new("join",ControlKind.JoinAll);
if(ControlFlow.Compile(graph,routes).Evaluate(decisions)[^1].Active) throw new Exception("Skipped input activated joinAll");
MustReject("GRAPH_CYCLE",()=>ControlFlow.Compile([..graph,new("loop",ControlKind.Step)],[..routes,new("loop","next","loop")]));
MustReject("MISSING_BRANCH_RESULT",()=>ControlFlow.Compile(graph,routes).Evaluate(new Dictionary<string,bool>()));
Console.WriteLine("PASS branch, skip propagation and join");
var secret=System.Security.Cryptography.RandomNumberGenerator.GetBytes(32);
var payload=Encoding.UTF8.GetBytes("""{"action":"opened","repository":{"id":22},"installation":{"id":33},"issue":{"number":4}}""");
var signature="sha256="+Convert.ToHexStringLower(System.Security.Cryptography.HMACSHA256.HashData(secret,payload));
var delivery=Guid.NewGuid().ToString("D");
if(GitHubWebhook.VerifyIssue(payload,secret,signature,delivery,"issues",22,33).Issue!=4) throw new Exception("Incorrect issue");
MustReject("WEBHOOK_SCOPE",()=>GitHubWebhook.VerifyIssue(payload,secret,signature,delivery,"issues",22,34));
MustReject("WEBHOOK_AUTH",()=>GitHubWebhook.VerifyIssue([..payload,32],secret,signature,delivery,"issues",22,33));
Console.WriteLine("PASS signed issue binding");
