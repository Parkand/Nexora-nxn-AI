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
    if (args.Length > 1 || (args.Length == 1 && args[0] != "--manifest")) throw new Rejected("INVALID_OPTION");
    var candidate = PreviewInput.Read(stream);
    Console.WriteLine(args.Length == 1 ? JsonSerializer.Serialize(candidate, options) : JsonSerializer.Serialize(candidate.Changes, options));
    return 0;
}
catch (Exception error) when (error is JsonException or Rejected)
{
    Console.Error.WriteLine(error is Rejected ? error.Message : "INVALID_JSON");
    return 1;
}
