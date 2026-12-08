using CodeFlow.Domain;
using System.Text.Json;
using System.Text.Json.Serialization;

var options = new JsonSerializerOptions(JsonSerializerDefaults.General) {
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true,
    WriteIndented = true
};
try
{
    using var stream = Console.OpenStandardInput();
    var buffer = new byte[1024 * 1024 + 1];
    int count = stream.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
    if (count == buffer.Length) throw new Rejected("SIZE_LIMIT");
    var request = JsonSerializer.Deserialize<Input>(buffer.AsSpan(0,count), options) ?? throw new Rejected("INVALID_REQUEST");
    if (request.Snapshot.Values.Any(value => value is null)) throw new Rejected("INVALID_REQUEST");
    if (args.Length > 1 || (args.Length == 1 && args[0] != "--manifest")) throw new Rejected("INVALID_OPTION");
    var candidate = Candidate.Build(request.Snapshot, request.Operations, request.AllowedPaths.ToHashSet(StringComparer.Ordinal));
    Console.WriteLine(args.Length == 1 ? JsonSerializer.Serialize(candidate, options) : JsonSerializer.Serialize(candidate.Changes, options));
    return 0;
}
catch (Exception error) when (error is JsonException or Rejected)
{
    Console.Error.WriteLine(error is Rejected ? error.Message : "INVALID_JSON");
    return 1;
}
internal sealed record Input(Dictionary<string, byte[]> Snapshot, string[] AllowedPaths, Operation[] Operations);
