using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeFlow.Domain;

public static class PreviewInput
{
    private sealed record Input(Dictionary<string,byte[]> Snapshot, string[] AllowedPaths, Operation[] Operations);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase, UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties=false, RespectNullableAnnotations=true, RespectRequiredConstructorParameters=true
    };
    public static Candidate Read(Stream stream)
    {
        var buffer = new byte[1024*1024+1];
        var count = stream.ReadAtLeast(buffer,buffer.Length,false);
        if(count == buffer.Length) throw new Rejected("SIZE_LIMIT");
        var data = buffer.AsSpan(0,count);
        if(data.StartsWith(new byte[]{239,187,191})) data=data[3..];
        var request = JsonSerializer.Deserialize<Input>(data, Options) ?? throw new Rejected("INVALID_REQUEST");
        if(request.Snapshot.Values.Any(value=>value is null)) throw new Rejected("INVALID_REQUEST");
        return Candidate.Build(request.Snapshot,request.Operations,request.AllowedPaths.ToHashSet(StringComparer.Ordinal));
    }
}
