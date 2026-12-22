namespace Realmforge.Sim.Zones;

/// <summary>
/// Pathfinding on the tile map. One tool does everything: a breadth-first search that
/// spreads out from a start tile, step by step (8 directions), until it reaches a tile
/// that counts as a goal. Because it spreads evenly, the first goal found is the nearest
/// one you can actually walk to, and its route comes for free.
///
/// C# vs Python: Func&lt;int, bool&gt; is a function from int to bool, like Callable[[int], bool].
/// </summary>
public static class Paths
{
    private static readonly (int Dx, int Dy)[] Directions =
        [(1, 0), (-1, 0), (0, 1), (0, -1), (1, 1), (1, -1), (-1, 1), (-1, -1)];

    // Reused between searches to avoid allocating new arrays every time. [ThreadStatic]
    // gives each thread its own copy, so two realms ticking in parallel never share them.
    [ThreadStatic] private static int[]? _parent;
    [ThreadStatic] private static int[]? _queue;
    [ThreadStatic] private static int[]? _visitedMark;
    [ThreadStatic] private static int _mark;

    /// <summary>
    /// Finds the nearest tile (by walking) where <paramref name="isGoal"/> is true.
    /// Returns its index and fills <paramref name="path"/> with the steps to it (not
    /// including the start), or returns -1 if no goal can be reached.
    /// A goal tile doesn't need to be walkable when <paramref name="goalMayBeBlocked"/> is
    /// set: then the path stops next to it (for praying beside the shrine, for example).
    /// </summary>
    public static int FindNearest(Zone zone, int startX, int startY, Func<int, bool> isGoal, List<int> path,
        bool goalMayBeBlocked = false, int maxSteps = int.MaxValue)
    {
        path.Clear();
        int size = zone.Width * zone.Height;
        if (_parent is null || _parent.Length != size)
        {
            _parent = new int[size];
            _queue = new int[size];
            _visitedMark = new int[size];
            _mark = 0;
        }
        int[] parent = _parent, queue = _queue!, visited = _visitedMark!;
        // A new mark number per search means "visited" resets without clearing the array.
        if (++_mark == int.MaxValue) { Array.Clear(visited); _mark = 1; }
        int mark = _mark;

        int start = zone.Index(startX, startY);
        if (isGoal(start)) return start;

        int head = 0, tail = 0;
        queue[tail++] = start;
        visited[start] = mark;
        parent[start] = -1;
        int[] depth = DepthBuffer(size);
        depth[start] = 0;

        while (head < tail)
        {
            int current = queue[head++];
            if (depth[current] >= maxSteps) continue;
            int cx = current % zone.Width, cy = current / zone.Width;

            foreach ((int dx, int dy) in Directions)
            {
                int nx = cx + dx, ny = cy + dy;
                if (!zone.InBounds(nx, ny)) continue;
                int next = zone.Index(nx, ny);
                if (visited[next] == mark) continue;

                // No cutting corners past walls when moving diagonally.
                if (dx != 0 && dy != 0 && (!zone.Passable(zone.Index(cx + dx, cy)) || !zone.Passable(zone.Index(cx, cy + dy))))
                    continue;

                bool passable = zone.Passable(next);
                if (!passable && !(goalMayBeBlocked && isGoal(next))) continue;

                visited[next] = mark;
                parent[next] = current;
                depth[next] = depth[current] + 1;

                if (isGoal(next))
                {
                    // Walk back from the goal to the start to build the route.
                    for (int step = passable ? next : current; step != start; step = parent[step]) path.Add(step);
                    path.Reverse();
                    return next;
                }
                queue[tail++] = next;
            }
        }
        return -1;
    }

    /// <summary>A route to one tile (or next to it, if it's blocked). False if unreachable.</summary>
    public static bool PathTo(Zone zone, int fromX, int fromY, int goal, List<int> path) =>
        FindNearest(zone, fromX, fromY, i => i == goal, path, goalMayBeBlocked: true) >= 0;

    [ThreadStatic] private static int[]? _depth;
    private static int[] DepthBuffer(int size) => _depth is { } d && d.Length == size ? d : _depth = new int[size];

    /// <summary>True when two tiles touch (including diagonally) or are the same.</summary>
    public static bool Adjacent(int ax, int ay, int bx, int by) => Math.Abs(ax - bx) <= 1 && Math.Abs(ay - by) <= 1;
}
