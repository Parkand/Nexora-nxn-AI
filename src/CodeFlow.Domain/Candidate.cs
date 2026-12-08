using System.Text;
using System.Text.Json;

namespace CodeFlow.Domain;

public sealed record FileEntry(string Path, string Sha256);
public sealed record Candidate(string SnapshotDigest, string CandidateDigest, IReadOnlyList<FileEntry> Files, IReadOnlyList<Change> Changes)
{
    public static Candidate Build(IReadOnlyDictionary<string,byte[]> source, IReadOnlyList<Operation> operations,
        IReadOnlySet<string> allow, bool allowDelete = false, ProjectPaths? policy = null)
    {
        var changes = Patch.Preview(source, operations, allow, allowDelete, policy);
        return FromValidated(source,changes);
    }

    internal static Candidate FromValidated(IReadOnlyDictionary<string,byte[]> source,IReadOnlyList<Change> changes)
    {
        var entries = new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach (var pair in source) entries.Add(pair.Key, Patch.Hash(pair.Value));
        FileEntry[] Manifest() => entries.Select(pair => new FileEntry(pair.Key,pair.Value)).ToArray();
        var snapshot = Digest("SnapshotManifest", Manifest());
        foreach (var change in changes)
        {
            if(change.AfterHash is null) entries.Remove(change.Path);
            else entries[change.Path] = change.AfterHash;
        }
        var manifest = Manifest();
        return new(snapshot,Digest("CandidateManifest",manifest),Array.AsReadOnly(manifest),changes);
    }

    private static string Digest(string type, FileEntry[] files)
    {
        var manifest = new {files = files.Select(file => new {path=file.Path,sha256=file.Sha256}),type,version=1};
        return Patch.Hash(JsonSerializer.SerializeToUtf8Bytes(manifest));
    }
}
