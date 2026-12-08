using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeFlow.Domain;

public sealed record PreviewRun(Candidate Candidate, IReadOnlyList<string> CompletedSteps);

public static class PreviewInput
{
    private static readonly ControlFlow Flow = ControlFlow.Compile(
        [new("read",ControlKind.Entry),new("validate",ControlKind.Step),new("candidate",ControlKind.Step),new("finish",ControlKind.Finish)],
        [new("read","next","validate"),new("validate","next","candidate"),new("candidate","next","finish")]);
    private sealed record Input(Dictionary<string,byte[]> Snapshot, string[] AllowedPaths, Operation[] Operations);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false, RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true
    };
    public static Candidate Read(Stream stream) => Run(stream).Candidate;

    public static PreviewRun Run(Stream stream)
    {
        Input? input=null;
        IReadOnlyList<Change>? changes=null;
        Candidate? candidate=null;
        var completed=new List<string>();
        foreach(var step in Flow.Evaluate(new Dictionary<string,bool>()))
        {
            switch(step.Node)
            {
                case "read": input=Parse(stream); break;
                case "validate": changes=Patch.Preview(input!.Snapshot,input.Operations,input.AllowedPaths.ToHashSet(StringComparer.Ordinal)); break;
                case "candidate": candidate=Candidate.FromValidated(input!.Snapshot,changes!); break;
                case "finish": break;
                default: throw new InvalidOperationException("Unknown local preview step");
            }
            completed.Add(step.Node);
        }
        return new(candidate!,completed.AsReadOnly());
    }

    private static Input Parse(Stream stream)
    {
        var buffer = new byte[1024*1024+1];
        var count = stream.ReadAtLeast(buffer,buffer.Length,false);
        if(count == buffer.Length) throw new Rejected("SIZE_LIMIT");
        var data = buffer.AsSpan(0,count);
        if(data.StartsWith(new byte[]{239,187,191})) data=data[3..];
        var request = JsonSerializer.Deserialize<Input>(data, Options) ?? throw new Rejected("INVALID_REQUEST");
        if(request.Snapshot.Values.Any(value=>value is null)) throw new Rejected("INVALID_REQUEST");
        return request;
    }
}
