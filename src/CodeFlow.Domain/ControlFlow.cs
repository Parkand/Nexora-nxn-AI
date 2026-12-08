namespace CodeFlow.Domain;

public enum ControlKind { Entry, Step, Branch, Fork, JoinAll, JoinAny, Finish }
public sealed record ControlNode(string Id, ControlKind Kind);
public sealed record Route(string From,string Label,string To);
public sealed record Activation(string Node,bool Active,IReadOnlyList<Route> ActiveInputs);

public sealed class ControlFlow
{
    private readonly ControlNode[] order;
    private readonly ILookup<string,Route> incoming, outgoing;
    private ControlFlow(ControlNode[] sorted,Route[] edges)
    {
        order=sorted; incoming=edges.ToLookup(edge=>edge.To); outgoing=edges.ToLookup(edge=>edge.From);
    }

    public static ControlFlow Compile(IReadOnlyList<ControlNode> nodes,IReadOnlyList<Route> edges)
    {
        if(nodes.Count is < 2 or > 512 || edges.Count>2048) throw new Rejected("GRAPH_SIZE");
        var byId=new Dictionary<string,ControlNode>(StringComparer.Ordinal);
        foreach(var node in nodes)
            if(node is null || string.IsNullOrWhiteSpace(node.Id) || !Enum.IsDefined(node.Kind) || !byId.TryAdd(node.Id,node))
                throw new Rejected("INVALID_NODE");
        if(nodes.Count(node=>node.Kind==ControlKind.Entry)!=1 || !nodes.Any(node=>node.Kind==ControlKind.Finish))
            throw new Rejected("GRAPH_BOUNDARY");
        if(edges.Any(edge=>edge is null || string.IsNullOrWhiteSpace(edge.Label) || !byId.ContainsKey(edge.From) || !byId.ContainsKey(edge.To)))
            throw new Rejected("INVALID_EDGE");
        var sortedEdges=edges.OrderBy(edge=>edge.From,StringComparer.Ordinal).ThenBy(edge=>edge.Label,StringComparer.Ordinal).ToArray();
        var inbound=sortedEdges.ToLookup(edge=>edge.To); var outbound=sortedEdges.ToLookup(edge=>edge.From);
        var degree=nodes.ToDictionary(node=>node.Id,node=>inbound[node.Id].Count());
        var ready=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var node in nodes)
        {
            var inputs=degree[node.Id]; var labels=outbound[node.Id].Select(edge=>edge.Label).ToArray();
            if(node.Kind==ControlKind.Entry ? inputs!=0 : node.Kind is ControlKind.JoinAll or ControlKind.JoinAny ? inputs<2 : inputs!=1)
                throw new Rejected("INVALID_INPUT_COUNT");
            bool valid=node.Kind switch {
                ControlKind.Finish=>labels.Length==0,
                ControlKind.Branch=>labels.SequenceEqual(new[]{"false","true"}),
                ControlKind.Fork=>labels.Length>=2 && labels.Distinct().Count()==labels.Length,
                _=>labels.SequenceEqual(new[]{"next"})
            };
            if(!valid) throw new Rejected("INVALID_ROUTES");
            if(inputs==0) ready.Add(node.Id);
        }
        var sorted=new List<ControlNode>();
        while(ready.Count!=0)
        {
            var id=ready.Min!;ready.Remove(id);sorted.Add(byId[id]);
            foreach(var edge in outbound[id]) if(--degree[edge.To]==0) ready.Add(edge.To);
        }
        if(sorted.Count!=nodes.Count) throw new Rejected("GRAPH_CYCLE");
        return new(sorted.ToArray(),sortedEdges);
    }

    public IReadOnlyList<Activation> Evaluate(IReadOnlyDictionary<string,bool> branches)
    {
        var active=new HashSet<Route>();var trace=new List<Activation>();
        foreach(var node in order)
        {
            var inputs=incoming[node.Id].Where(active.Contains).ToArray();
            bool enabled=node.Kind==ControlKind.Entry || (node.Kind==ControlKind.JoinAll ? inputs.Length==incoming[node.Id].Count() : inputs.Length>0);
            trace.Add(new(node.Id,enabled,Array.AsReadOnly(inputs)));
            if(!enabled) continue;
            string? label=null;
            if(node.Kind==ControlKind.Branch)
            {
                if(!branches.TryGetValue(node.Id,out var decision)) throw new Rejected("MISSING_BRANCH_RESULT");
                label=decision?"true":"false";
            }
            foreach(var edge in outgoing[node.Id]) if(label==null || edge.Label==label) active.Add(edge);
        }
        return trace.AsReadOnly();
    }
}
