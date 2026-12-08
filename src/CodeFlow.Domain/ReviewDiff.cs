using System.Text;

namespace CodeFlow.Domain;

public static class ReviewDiff
{
    private static List<string> Lines(string? text)
    {
        var lines = new List<string>();
        if (text is null) return lines;
        int start = 0;
        for (int index = 0; index < text.Length; index++)
            if (text[index] == '\n') { lines.Add(text[start..(index+1)]); start = index + 1; }
        if (start < text.Length) lines.Add(text[start..]);
        return lines;
    }

    public static string Render(string path, string? before, string? after)
    {
        var left = Lines(before); var right = Lines(after);
        int prefix = 0, suffix = 0;
        while (prefix < Math.Min(left.Count,right.Count) && left[prefix] == right[prefix]) prefix++;
        while (suffix < Math.Min(left.Count,right.Count)-prefix && left[^(suffix+1)] == right[^(suffix+1)]) suffix++;
        var removed = left.Count-prefix-suffix; var added = right.Count-prefix-suffix;
        var output = new StringBuilder().Append("--- ").Append(before == null ? "/dev/null" : "a/"+path)
            .Append("\n+++ ").Append(after == null ? "/dev/null" : "b/"+path).Append('\n');
        if (removed+added == 0) return output.ToString();
        output.Append($"@@ -{prefix+(removed>0?1:0)},{removed} +{prefix+(added>0?1:0)},{added} @@\n");
        void Emit(char marker,string line)
        {
            output.Append(marker).Append(line);
            if (!line.EndsWith('\n')) output.Append("\n\\ No newline at end of file\n");
        }
        for(int index=prefix;index<left.Count-suffix;index++) Emit('-',left[index]);
        for(int index=prefix;index<right.Count-suffix;index++) Emit('+',right[index]);
        return output.ToString();
    }
}
