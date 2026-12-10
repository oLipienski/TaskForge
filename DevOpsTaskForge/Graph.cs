using System.Windows;

namespace AdoMyTasks;

public enum EdgeKind { Dependency, Hierarchy, Other }

/// <summary>Dependency: predecessor → successor. Hierarchy: parent → child. Other: no direction.</summary>
public sealed record GEdge(int From, int To, EdgeKind Kind, string Label);

public sealed class GNode
{
    public int Id { get; init; }
    public string Title { get; init; } = "";
    public string Type { get; init; } = "";
    public string State { get; init; } = "";
    public string AssignedTo { get; init; } = "";
    public bool IsSeed { get; init; }
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class GraphData
{
    private const int MaxNeighbours = 500;

    public Dictionary<int, GNode> Nodes { get; } = [];
    public List<GEdge> Edges { get; } = [];
    public bool Truncated { get; private set; }

    /// <summary>Loads the seed items and everything within <paramref name="hops"/> links of them.</summary>
    public static async Task<GraphData> LoadAsync(AdoClient client, IReadOnlyCollection<int> seeds, int hops)
    {
        var data = new GraphData();
        var seedSet = seeds.ToHashSet();
        var links = new Dictionary<int, List<WorkLink>>();
        var pending = seeds.Distinct().ToList();
        var neighbours = 0;

        for (var hop = 0; hop <= hops && pending.Count > 0; hop++)
        {
            if (hop > 0)
            {
                if (neighbours + pending.Count > MaxNeighbours)
                {
                    pending = pending.Take(Math.Max(0, MaxNeighbours - neighbours)).ToList();
                    data.Truncated = true;
                }
                neighbours += pending.Count;
            }

            var next = new HashSet<int>();
            foreach (var item in await client.GetWorkItemsWithRelationsAsync(pending))
            {
                var id = item.GetProperty("id").GetInt32();
                var fields = item.GetProperty("fields");
                data.Nodes[id] = new GNode
                {
                    Id = id, Title = Wi.Str(fields, F.Title), Type = Wi.Str(fields, F.Type),
                    State = Wi.Str(fields, F.State), AssignedTo = Wi.Person(fields, "System.AssignedTo"),
                    IsSeed = seedSet.Contains(id),
                };
                var (work, _) = Relations.Parse(item, client.Org, Wi.Str(fields, F.Project));
                links[id] = work;
                foreach (var link in work) next.Add(link.TargetId);
            }
            pending = next.Where(id => !data.Nodes.ContainsKey(id)).ToList();
        }

        var seen = new HashSet<(int, int, EdgeKind)>();
        foreach (var (id, work) in links)
        foreach (var link in work)
        {
            if (link.TargetId == id || !data.Nodes.ContainsKey(link.TargetId)) continue;
            var edge = link.Kind switch
            {
                LinkKind.Parent => new GEdge(link.TargetId, id, EdgeKind.Hierarchy, "Parent → child"),
                LinkKind.Child => new GEdge(id, link.TargetId, EdgeKind.Hierarchy, "Parent → child"),
                LinkKind.Predecessor => new GEdge(link.TargetId, id, EdgeKind.Dependency, "Predecessor → successor"),
                LinkKind.Successor => new GEdge(id, link.TargetId, EdgeKind.Dependency, "Predecessor → successor"),
                _ => new GEdge(Math.Min(id, link.TargetId), Math.Max(id, link.TargetId), EdgeKind.Other,
                    link.Kind == LinkKind.Related ? "Related" : link.Label),
            };
            if (seen.Add((edge.From, edge.To, edge.Kind))) data.Edges.Add(edge);
        }
        return data;
    }
}

/// <summary>
/// Left-to-right layered layout: every arrow points right where possible, each connected group is
/// laid out on its own, and the groups are packed into rows.
/// </summary>
public static class GraphLayout
{
    public const double NodeWidth = 236, NodeHeight = 66;
    private const double HGap = 90, VGap = 18, GroupGap = 56, MaxRowWidth = 2600;

    public static Size Arrange(List<GNode> nodes, List<GEdge> edges)
    {
        if (nodes.Count == 0) return new Size(0, 0);

        var root = nodes.ToDictionary(n => n.Id, n => n.Id);
        int Find(int x)
        {
            while (root[x] != x)
            {
                root[x] = root[root[x]];
                x = root[x];
            }
            return x;
        }
        foreach (var e in edges) root[Find(e.From)] = Find(e.To);

        var edgesByGroup = edges.GroupBy(e => Find(e.From)).ToDictionary(g => g.Key, g => g.ToList());
        var groups = nodes.GroupBy(n => Find(n.Id))
            .Select(g =>
            {
                var list = g.ToList();
                var size = ArrangeGroup(list, edgesByGroup.GetValueOrDefault(g.Key) ?? []);
                return (Nodes: list, Size: size);
            })
            .OrderByDescending(g => g.Size.Height).ThenByDescending(g => g.Size.Width)
            .ToList();

        // Shelf packing: fill a row left to right, then start the next row below it.
        double x = 0, y = 0, rowHeight = 0, totalWidth = 0;
        foreach (var (group, size) in groups)
        {
            if (x > 0 && x + size.Width > MaxRowWidth)
            {
                x = 0;
                y += rowHeight + GroupGap;
                rowHeight = 0;
            }
            foreach (var n in group)
            {
                n.X += x;
                n.Y += y;
            }
            x += size.Width + GroupGap;
            rowHeight = Math.Max(rowHeight, size.Height);
            totalWidth = Math.Max(totalWidth, x - GroupGap);
        }
        return new Size(totalWidth, y + rowHeight);
    }

    private static Size ArrangeGroup(List<GNode> nodes, List<GEdge> edges)
    {
        var byId = nodes.ToDictionary(n => n.Id);
        var ids = nodes.Select(n => n.Id).OrderBy(i => i).ToList();
        var succ = ids.ToDictionary(i => i, _ => new List<int>());
        var near = ids.ToDictionary(i => i, _ => new List<int>());
        foreach (var e in edges)
        {
            if (e.From == e.To) continue;
            succ[e.From].Add(e.To);
            near[e.From].Add(e.To);
            near[e.To].Add(e.From);
        }

        // 1. Ignore the edges that close a cycle, so the rest can be ordered.
        var visit = ids.ToDictionary(i => i, _ => 0);
        var forward = ids.ToDictionary(i => i, _ => new List<int>());
        var incoming = ids.ToDictionary(i => i, _ => 0);
        void Dfs(int u)
        {
            visit[u] = 1;
            foreach (var v in succ[u])
            {
                if (visit[v] == 1) continue; // back edge
                forward[u].Add(v);
                incoming[v]++;
                if (visit[v] == 0) Dfs(v);
            }
            visit[u] = 2;
        }
        foreach (var id in ids)
            if (visit[id] == 0) Dfs(id);

        // 2. Column = longest path from a start node.
        var column = ids.ToDictionary(i => i, _ => 0);
        var hasPred = ids.ToDictionary(i => i, i => incoming[i] > 0);
        var queue = new Queue<int>(ids.Where(i => incoming[i] == 0));
        while (queue.Count > 0)
        {
            var u = queue.Dequeue();
            foreach (var v in forward[u])
            {
                column[v] = Math.Max(column[v], column[u] + 1);
                if (--incoming[v] == 0) queue.Enqueue(v);
            }
        }
        // Start nodes sit right before their nearest follower instead of far left.
        foreach (var id in ids)
            if (!hasPred[id] && forward[id].Count > 0)
                column[id] = forward[id].Min(v => column[v]) - 1;

        var columns = ids.GroupBy(i => column[i]).OrderBy(g => g.Key).Select(g => g.ToList()).ToList();

        // 3. Order within columns to reduce crossings (barycentre sweeps).
        var pos = new Dictionary<int, double>();
        void Index(List<int> col)
        {
            for (var i = 0; i < col.Count; i++) pos[col[i]] = (i + 0.5) / col.Count;
        }
        columns.ForEach(Index);
        for (var sweep = 0; sweep < 8; sweep++)
        {
            for (var k = 0; k < columns.Count; k++)
            {
                var c = sweep % 2 == 0 ? k : columns.Count - 1 - k;
                var sorted = columns[c].OrderBy(i => near[i].Count == 0 ? pos[i] : near[i].Average(n => pos[n])).ToList();
                columns[c] = sorted;
                Index(sorted);
            }
        }

        // 4. Coordinates, then pull nodes towards their neighbours while keeping the order.
        const double step = NodeHeight + VGap;
        var tallest = columns.Max(c => c.Count);
        for (var c = 0; c < columns.Count; c++)
        for (var i = 0; i < columns[c].Count; i++)
        {
            var n = byId[columns[c][i]];
            n.X = c * (NodeWidth + HGap);
            n.Y = (tallest - columns[c].Count) * step / 2 + i * step;
        }
        for (var pass = 0; pass < 12; pass++)
        {
            for (var k = 0; k < columns.Count; k++)
            {
                var col = columns[pass % 2 == 0 ? k : columns.Count - 1 - k];
                var wanted = col.Select(i => near[i].Count == 0 ? byId[i].Y : near[i].Average(n => byId[n].Y)).ToArray();
                var placed = new double[col.Count];
                for (var i = 0; i < col.Count; i++)
                    placed[i] = i == 0 ? wanted[0] : Math.Max(wanted[i], placed[i - 1] + step);
                var shift = Enumerable.Range(0, col.Count).Average(i => wanted[i] - placed[i]);
                for (var i = 0; i < col.Count; i++) byId[col[i]].Y = placed[i] + shift;
            }
        }

        var top = nodes.Min(n => n.Y);
        foreach (var n in nodes) n.Y -= top;
        return new Size(columns.Count * (NodeWidth + HGap) - HGap, nodes.Max(n => n.Y) + NodeHeight);
    }
}
