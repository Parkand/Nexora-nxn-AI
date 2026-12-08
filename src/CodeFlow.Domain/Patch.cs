using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CodeFlow.Domain;

public sealed record Edit(string OldText, string NewText);
public sealed record Operation(string Op, string Path, string? ExpectedSha256 = null, string? Text = null, Edit[]? Edits = null);
public sealed record Change(string Path, string? Before, string? After, string? BeforeHash, string? AfterHash)
{
    public string Diff => ReviewDiff.Render(Path, Before, After);
}
public sealed class Rejected(string code) : Exception(code);

public static class Patch
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly Regex Reserved = new(@"^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(\.|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    public static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    private static bool ValidPath(string? path) => path is { Length: > 0 and <= 240 } && path.Split('/').All(part =>
        Regex.IsMatch(part, @"\A[A-Za-z0-9_-][A-Za-z0-9._-]*\z") && !part.EndsWith('.') && !Reserved.IsMatch(part) &&
        !new[] {".pem",".key",".pfx",".p12"}.Any(ext => part.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));

    private static void CheckText(string? value)
    {
        if (value is null || value.Length > 262144 || value.Any(ch => char.IsControl(ch) && ch is not ('\n' or '\r' or '\t')))
            throw new Rejected("INVALID_TEXT");
        try { if (Utf8.GetByteCount(value) > 262144) throw new Rejected("SIZE_LIMIT"); }
        catch (EncoderFallbackException) { throw new Rejected("INVALID_TEXT"); }
    }

    public static IReadOnlyList<Change> Preview(IReadOnlyDictionary<string, byte[]> snapshot, IReadOnlyList<Operation> operations,
        IReadOnlySet<string> allowedPaths, bool allowDelete = false, ProjectPaths? policy = null)
    {
        if (operations.Count is < 1 or > 64) throw new Rejected("OPERATION_LIMIT");
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var directories = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Register(string path)
        {
            if (!ValidPath(path)) throw new Rejected("INVALID_PATH");
            var prefix = "";
            foreach (var segment in path.Split('/').SkipLast(1))
            {
                prefix = prefix == "" ? segment : prefix + "/" + segment;
                if (files.ContainsKey(prefix) || (directories.TryGetValue(prefix, out var casing) && casing != prefix)) throw new Rejected("PATH_COLLISION");
                directories[prefix] = prefix;
            }
            if (directories.ContainsKey(path)) throw new Rejected("PATH_COLLISION");
        }
        foreach (var entry in snapshot)
        {
            Register(entry.Key);
            if (!files.TryAdd(entry.Key, entry.Value)) throw new Rejected("PATH_COLLISION");
            names.Add(entry.Key);
        }
        var changes = new List<Change>();
        var touched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var operation in operations)
        {
            if (operation is null) throw new Rejected("INVALID_OPERATION");
            var path = operation.Path;
            Register(path);
            (policy ?? ProjectPaths.Default).Check(path);
            if (!allowedPaths.Contains(path) || !touched.Add(path)) throw new Rejected("SCOPE_OR_DUPLICATE");
            var exists = files.TryGetValue(path, out var bytes);
            if (exists && !names.Contains(path)) throw new Rejected("PATH_COLLISION");
            string? before = null, after = null, beforeHash = null;
            bool bom = false;
            if (exists)
            {
                if (bytes!.Length > 262147) throw new Rejected("SIZE_LIMIT");
                beforeHash = Hash(bytes);
                if (beforeHash != operation.ExpectedSha256) throw new Rejected("STALE_INPUT");
                bom = bytes.AsSpan().StartsWith(new byte[] {239,187,191});
                try { before = Utf8.GetString(bytes.AsSpan(bom ? 3 : 0)); }
                catch (DecoderFallbackException) { throw new Rejected("INVALID_TEXT"); }
                CheckText(before);
            }
            switch (operation.Op)
            {
                case "create" when !exists && operation.ExpectedSha256 is null && operation.Edits is null:
                    CheckText(operation.Text); after = operation.Text; files.Add(path, []); break;
                case "delete" when exists && allowDelete && operation.Text is null && operation.Edits is null: break;
                case "update" when exists && operation.Text is null && operation.Edits is { Length: > 0 and <= 64 } edits:
                    var ranges = new List<(int Start, Edit Edit)>();
                    foreach (var edit in edits)
                    {
                        if (edit is null || string.IsNullOrEmpty(edit.OldText)) throw new Rejected("INVALID_EDIT");
                        CheckText(edit.OldText); CheckText(edit.NewText);
                        int index = before!.IndexOf(edit.OldText, StringComparison.Ordinal);
                        if (index < 0 || before.IndexOf(edit.OldText, index + 1, StringComparison.Ordinal) >= 0) throw new Rejected("AMBIGUOUS_EDIT");
                        ranges.Add((index, edit));
                    }
                    var builder = new StringBuilder();
                    int cursor = 0;
                    foreach (var range in ranges.OrderBy(item => item.Start))
                    {
                        if (range.Start < cursor) throw new Rejected("OVERLAP");
                        builder.Append(before, cursor, range.Start - cursor).Append(range.Edit.NewText);
                        if (builder.Length > 262144) throw new Rejected("SIZE_LIMIT");
                        cursor = range.Start + range.Edit.OldText.Length;
                    }
                    after = builder.Append(before, cursor, before!.Length - cursor).ToString();
                    CheckText(after);
                    if (after == before) throw new Rejected("NO_CHANGE");
                    if (after.Length == 0) throw new Rejected("EMPTY_UPDATE");
                    break;
                default: throw new Rejected("INVALID_OPERATION");
            }
            string? afterHash = after is null ? null : Hash(bom ? [239,187,191,..Utf8.GetBytes(after)] : Utf8.GetBytes(after));
            changes.Add(new(path, before, after, beforeHash, afterHash));
        }
        return changes.AsReadOnly();
    }
}
