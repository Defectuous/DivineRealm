using DivineRealm.Sim.Core;
using DivineRealm.Sim.Definitions;
using DivineRealm.Sim.Models;

namespace DivineRealm.Sim.Generation;

/// <summary>
/// Builds a realm's hex world: an island of land in the ocean, with hills, mountains,
/// lakes and rivers, a climate (cold north, wet coasts), and regions carved out of it.
///
/// Two uses:
/// <list type="bullet">
/// <item>New realms: <see cref="RealmGenerator"/> calls <see cref="BuildTerrain"/>, then
///   <see cref="GrowRegions"/>, and takes each region's biome from its climate.</item>
/// <item>Old saves without a map: <see cref="EnsureMap"/> builds terrain and then places the
///   realm's existing regions on it, keeping their biomes and sizes.</item>
/// </list>
/// Only plain arithmetic is used (no Sin/Exp/Pow), so the same seed gives the same world
/// on every machine.
/// </summary>
public static class WorldGenerator
{
    // ================================================================ Public entry points

    /// <summary>How many land hexes a realm of this size gets.</summary>
    public static int LandHexTarget(BalanceDef bal, double areaKm2, int regionCount) =>
        Math.Max(regionCount * 8, Math.Clamp((int)Math.Round(areaKm2 / bal.HexAreaKm2), bal.MinLandHexes, bal.MaxLandHexes));

    /// <summary>
    /// Gives an old realm (saved before maps existed) a map built around its regions.
    /// Region names, biomes, areas, settlements and wildlife are kept; borders are redrawn
    /// to match the map. Returns true if a map was added (the realm should be saved).
    /// </summary>
    public static bool EnsureMap(Realm realm, GameData data)
    {
        if (realm.Map is not null || realm.Regions.Count == 0) return false;

        // A separate random stream, so building the map never changes the numbers the
        // simulation itself will roll next.
        var rng = new Pcg32(realm.Seed, stream: 11);
        HexGrid grid = BuildTerrain(rng, LandHexTarget(data.Balance, realm.AreaKm2, realm.Regions.Count));
        PlaceExistingRegions(grid, rng, realm);

        // Hexes take their region's biome, except real mountains. A mountain region gets
        // raised so it looks like one.
        var biomes = new Biome?[grid.Count];
        for (int i = 0; i < grid.Count; i++)
        {
            int owner = grid.Owner[i];
            if (owner < 0) continue;
            Biome regionBiome = realm.Regions[owner].Biome;
            if (regionBiome == Biome.Mountain && grid.Terrain[i] == HexTerrain.Lowland)
                grid.Terrain[i] = HexTerrain.Hills;
            biomes[i] = grid.Terrain[i] == HexTerrain.Mountains ? Biome.Mountain : regionBiome;
        }

        Finish(realm, grid, biomes);
        realm.SaveVersion = Realm.CurrentSaveVersion; // it now has everything a current save has
        return true;
    }

    /// <summary>Stores the map in the realm, and works out each region's features and borders from it.</summary>
    internal static void Finish(Realm realm, HexGrid grid, Biome?[] biomes)
    {
        realm.Map = grid.ToMap(biomes);
        for (int r = 0; r < realm.Regions.Count; r++)
        {
            Region region = realm.Regions[r];
            region.Features = grid.FeaturesOf(r);
            region.NeighborIds.Clear();
            foreach (int other in grid.BordersOf(r).Order())
                region.NeighborIds.Add(realm.Regions[other].Id);
        }
    }

    // ================================================================ Terrain

    // Share of the grid that is land; the rest is the ocean around the island.
    private const double LandShare = 0.45;

    /// <summary>
    /// Makes an island of about <paramref name="landTarget"/> land hexes: elevation from
    /// noise minus a fall-off toward the edges, then lakes, hills, mountains, climate and rivers.
    /// </summary>
    internal static HexGrid BuildTerrain(Pcg32 rng, int landTarget)
    {
        // A grid wider than tall (pointy-top hexes are 0.87 as tall as wide per row).
        double cells = landTarget / LandShare;
        int height = Math.Max(8, (int)Math.Round(Math.Sqrt(cells / 1.4)));
        int width = Math.Max(10, (int)Math.Round(cells / height));
        var g = new HexGrid(width, height);

        var elevationNoise = new ValueNoise(rng.NextUInt());
        var moistureNoise = new ValueNoise(rng.NextUInt());
        var temperatureNoise = new ValueNoise(rng.NextUInt());

        // ---- Raw elevation: hills of noise, pushed down toward the edges ----
        var raw = new double[g.Count];
        double midX = (width - 0.5) / 2, midY = (height - 1) * 0.866 / 2;
        for (int i = 0; i < g.Count; i++)
        {
            (double x, double y) = g.Position(i);
            int col = i % width, row = i / width;
            if (col == 0 || row == 0 || col == width - 1 || row == height - 1)
            {
                raw[i] = -10; // the outer ring is always ocean
                continue;
            }
            double nx = (x - midX) / midX, ny = (y - midY) / midY;
            raw[i] = elevationNoise.Fractal(x / 6.5, y / 6.5, octaves: 4) - 0.8 * (nx * nx + ny * ny);
        }

        // ---- Sea level: the landTarget highest hexes are land ----
        // C# vs Python: OrderByDescending(v => v) is sorted(raw, reverse=True).
        double[] sorted = raw.OrderByDescending(v => v).ToArray();
        double seaLevel = sorted[Math.Min(landTarget, sorted.Length) - 1];
        for (int i = 0; i < g.Count; i++)
            g.Terrain[i] = raw[i] >= seaLevel && raw[i] > -10 ? HexTerrain.Lowland : HexTerrain.Ocean;

        KeepLargestIsland(g);
        MarkLakes(g);

        // ---- Height: rank among land hexes, 0 (lowest) to 1 (highest) ----
        // Ranks rather than raw values, so every realm has the same share of hills and peaks.
        int[] land = g.LandHexes().OrderBy(i => raw[i]).ThenBy(i => i).ToArray();
        for (int k = 0; k < land.Length; k++)
        {
            int i = land[k];
            g.Elevation[i] = land.Length == 1 ? 0 : (double)k / (land.Length - 1);
            if (g.Elevation[i] >= 0.93) g.Terrain[i] = HexTerrain.Mountains;
            else if (g.Elevation[i] >= 0.74) g.Terrain[i] = HexTerrain.Hills;
        }
        for (int i = 0; i < g.Count; i++)
            if (!g.IsLand(i)) g.Elevation[i] = -1;

        // ---- Climate ----
        int[] waterDistance = g.DistanceToWater();
        double mapHeight = (height - 1) * 0.866;
        for (int i = 0; i < g.Count; i++)
        {
            if (!g.IsLand(i)) continue;
            (double x, double y) = g.Position(i);
            double nearWater = Math.Max(0, 1 - waterDistance[i] / 6.0);
            g.Moisture[i] = 0.6 * moistureNoise.Fractal(x / 5, y / 5, octaves: 3) + 0.45 * nearWater;
            // North (top) is cold, south warm; high ground is colder.
            g.Temperature[i] = 1.05 - 0.9 * (y / mapHeight)
                               + 0.35 * (temperatureNoise.Fractal(x / 8, y / 8, octaves: 2) - 0.5)
                               - 0.35 * g.Elevation[i];
        }

        // Turn moisture and warmth into ranks (0 = driest/coldest hex of this realm, 1 = wettest/
        // warmest), so every realm gets a sensible mix of biomes, then tilt the whole realm a
        // little wetter or drier, warmer or colder, so realms still feel different.
        double wetTilt = (rng.NextDouble() - 0.5) * 0.24, warmTilt = (rng.NextDouble() - 0.5) * 0.24;
        RankInPlace(g, g.Moisture, wetTilt);
        RankInPlace(g, g.Temperature, warmTilt);

        CarveRivers(g, rng);
        return g;
    }

    /// <summary>Replaces each land hex's value with its rank among land hexes (0..1), plus <paramref name="tilt"/>.</summary>
    private static void RankInPlace(HexGrid g, double[] values, double tilt)
    {
        int[] land = g.LandHexes().OrderBy(i => values[i]).ThenBy(i => i).ToArray();
        for (int k = 0; k < land.Length; k++)
            values[land[k]] = (land.Length == 1 ? 0.5 : (double)k / (land.Length - 1)) + tilt;
    }
    /// <summary>Turns every bit of land not connected to the biggest island back into ocean.</summary>
    private static void KeepLargestIsland(HexGrid g)
    {
        int[] component = g.Components(g.IsLand, out int count);
        if (count <= 1) return;
        int[] sizes = new int[count];
        foreach (int c in component) if (c >= 0) sizes[c]++;
        int biggest = Array.IndexOf(sizes, sizes.Max());
        for (int i = 0; i < g.Count; i++)
            if (component[i] >= 0 && component[i] != biggest) g.Terrain[i] = HexTerrain.Ocean;
    }

    /// <summary>Water that can't reach the map's edge is a lake.</summary>
    private static void MarkLakes(HexGrid g)
    {
        int[] component = g.Components(i => !g.IsLand(i), out _);
        var oceanic = new HashSet<int>();
        for (int i = 0; i < g.Count; i++)
        {
            int col = i % g.Width, row = i / g.Width;
            if (col == 0 || row == 0 || col == g.Width - 1 || row == g.Height - 1) oceanic.Add(component[i]);
        }
        for (int i = 0; i < g.Count; i++)
            if (component[i] >= 0 && !oceanic.Contains(component[i])) g.Terrain[i] = HexTerrain.Lake;
    }

    /// <summary>
    /// Rivers start in wet high ground and run downhill, always to the lowest neighbour,
    /// until they reach the sea, a lake or another river. One that gets stuck in a hollow
    /// is dropped.
    /// </summary>
    private static void CarveRivers(HexGrid g, Pcg32 rng)
    {
        List<int> sources = g.LandHexes().Where(i => g.Elevation[i] > 0.55 && g.Moisture[i] > 0.45).ToList();
        Shuffle(sources, rng);
        int wanted = Math.Max(2, g.LandHexes().Count() / 45);

        int made = 0;
        foreach (int source in sources)
        {
            if (made >= wanted) break;
            if (g.Flow[source] >= 0 || Enumerable.Range(0, 6).Any(d => g.Neighbor(source, d) is int n && n >= 0 && g.Flow[n] >= 0))
                continue; // keep rivers apart at their springs

            var path = new List<(int Hex, int Dir)>();
            int current = source;
            bool reachedWater = false;
            while (path.Count < 80)
            {
                int bestDir = -1;
                double bestHeight = g.Elevation[current];
                for (int d = 0; d < 6; d++)
                {
                    int n = g.Neighbor(current, d);
                    if (n >= 0 && g.Elevation[n] < bestHeight) { bestHeight = g.Elevation[n]; bestDir = d; }
                }
                if (bestDir < 0) break; // a hollow: nowhere lower to go

                path.Add((current, bestDir));
                int next = g.Neighbor(current, bestDir);
                if (!g.IsLand(next) || g.Flow[next] >= 0) { reachedWater = true; break; }
                current = next;
            }

            if (!reachedWater || path.Count < 3) continue;
            foreach ((int hex, int dir) in path) g.Flow[hex] = dir;
            made++;
        }
    }

    // ================================================================ Climate → biome

    /// <summary>The natural biome of every land hex (null for water), from height, warmth and rain.</summary>
    internal static Biome?[] ClimateBiomes(HexGrid g)
    {
        var biomes = new Biome?[g.Count];
        for (int i = 0; i < g.Count; i++)
        {
            if (!g.IsLand(i)) continue;
            double t = g.Temperature[i], m = g.Moisture[i];
            bool coastal = Enumerable.Range(0, 6).Any(d => g.Neighbor(i, d) is int n && n >= 0 && g.Terrain[n] == HexTerrain.Ocean);

            // Moisture and temperature are ranks (see RankInPlace), so these thresholds are
            // roughly shares of the land: the coldest ~15% is tundra, and so on.
            biomes[i] =
                g.Terrain[i] == HexTerrain.Mountains || g.Elevation[i] > 0.88 ? Biome.Mountain
                : t < 0.15 ? Biome.Tundra
                : m < 0.2 && t > 0.45 ? Biome.Desert
                : m > 0.86 && g.Elevation[i] < 0.45 ? Biome.Wetland
                : coastal && m < 0.7 ? Biome.Coast
                : m > 0.55 ? Biome.Forest
                : Biome.Grassland;
        }
        return biomes;
    }

    // ================================================================ Regions: new realms

    /// <summary>
    /// Splits the land into <paramref name="count"/> regions. Seeds are spread out across
    /// the island, then every region grows outward at the same time (cheapest path first,
    /// like water spreading), with mountains slow to cross so ranges tend to become borders.
    /// <paramref name="speeds"/> make some regions grow bigger than others.
    /// </summary>
    internal static void GrowRegions(HexGrid g, Pcg32 rng, int count, double[] speeds)
    {
        List<int> land = g.LandHexes().ToList();
        count = Math.Min(count, land.Count);

        // ---- Spread-out seeds: each new seed is the hex farthest from all earlier ones ----
        var seeds = new List<int>();
        List<int> lowland = land.Where(i => g.Terrain[i] != HexTerrain.Mountains).ToList();
        seeds.Add((lowland.Count > 0 ? lowland : land)[rng.NextInt((lowland.Count > 0 ? lowland : land).Count)]);
        while (seeds.Count < count)
        {
            int best = -1;
            double bestScore = -1;
            foreach (int i in land)
            {
                if (seeds.Contains(i)) continue;
                int nearest = seeds.Min(s => WorldMap.Distance(g.Width, i, s));
                double score = nearest + rng.NextDouble() * 1.5 - (g.Terrain[i] == HexTerrain.Mountains ? 2 : 0);
                if (score > bestScore) { bestScore = score; best = i; }
            }
            seeds.Add(best);
        }

        // ---- Grow all regions at once, cheapest step first ----
        // C# vs Python: PriorityQueue is like heapq: Dequeue() always returns the item with
        // the smallest priority.
        // A region stops growing at 1.6× the average size, so no region swallows the island.
        int cap = (int)Math.Ceiling(1.6 * land.Count / count);
        int[] size = new int[count];
        var queue = new PriorityQueue<(int Hex, int Region), double>();
        for (int r = 0; r < seeds.Count; r++) queue.Enqueue((seeds[r], r), 0);

        while (queue.TryDequeue(out (int Hex, int Region) item, out double cost))
        {
            if (g.Owner[item.Hex] >= 0 || size[item.Region] >= cap) continue;
            g.Owner[item.Hex] = item.Region;
            size[item.Region]++;
            for (int d = 0; d < 6; d++)
            {
                int n = g.Neighbor(item.Hex, d);
                if (n < 0 || !g.IsLand(n) || g.Owner[n] >= 0) continue;
                double step = 1 + rng.NextDouble() * 0.8
                              + (g.Terrain[n] == HexTerrain.Mountains ? 2.5 : g.Terrain[n] == HexTerrain.Hills ? 0.6 : 0);
                queue.Enqueue((n, item.Region), cost + step / speeds[item.Region]);
            }
        }

        // Land left over because the regions around it were full joins the smallest neighbour.
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int hex in land)
            {
                if (g.Owner[hex] >= 0) continue;
                int best = -1;
                for (int d = 0; d < 6; d++)
                {
                    int n = g.Neighbor(hex, d);
                    if (n >= 0 && g.Owner[n] >= 0 && (best < 0 || size[g.Owner[n]] < size[best])) best = g.Owner[n];
                }
                if (best < 0) continue;
                g.Owner[hex] = best;
                size[best]++;
                changed = true;
            }
        }
    }

    // ================================================================ Regions: old realms

    /// <summary>
    /// Places existing regions on new terrain so that regions which used to border still
    /// do, as far as possible: first the old border graph is laid out on a plane like a
    /// spring diagram (borders pull, everything else pushes apart), that layout is stretched
    /// over the island, and each region is seeded at its spot. Then all regions grow at
    /// once up to their share of the land. Coastal regions grow easily along the shore,
    /// mountain regions over high ground.
    /// </summary>
    private static void PlaceExistingRegions(HexGrid g, Pcg32 rng, Realm realm)
    {
        List<Region> regions = realm.Regions;
        int n = regions.Count;
        var index = new Dictionary<string, int>();
        for (int r = 0; r < n; r++) index[regions[r].Id] = r;

        List<int> land = g.LandHexes().ToList();
        int[] target = Apportion(regions.Select(r => r.AreaKm2).ToArray(), land.Count);

        // ---- 1. Spring layout of the old border graph, in a unit square ----
        var px = new double[n];
        var py = new double[n];
        for (int r = 0; r < n; r++) { px[r] = rng.NextDouble(); py[r] = rng.NextDouble(); }
        var edges = new List<(int A, int B)>();
        for (int r = 0; r < n; r++)
            foreach (string id in regions[r].NeighborIds)
                if (index.TryGetValue(id, out int other) && r < other) edges.Add((r, other));

        double rest = 1.0 / Math.Sqrt(n); // comfortable distance between bordering regions
        for (int iter = 0; iter < 300; iter++)
        {
            var mx = new double[n];
            var my = new double[n];
            for (int a = 0; a < n; a++)
                for (int b = a + 1; b < n; b++)
                {
                    double dx = px[a] - px[b], dy = py[a] - py[b];
                    double d2 = Math.Max(dx * dx + dy * dy, 1e-4);
                    double push = rest * rest / d2 * 0.05;
                    mx[a] += dx * push; my[a] += dy * push;
                    mx[b] -= dx * push; my[b] -= dy * push;
                }
            foreach ((int a, int b) in edges)
            {
                double dx = px[a] - px[b], dy = py[a] - py[b];
                double d = Math.Max(Math.Sqrt(dx * dx + dy * dy), 1e-3);
                double pull = (d - rest) / d * 0.1;
                mx[a] -= dx * pull; my[a] -= dy * pull;
                mx[b] += dx * pull; my[b] += dy * pull;
            }
            for (int r = 0; r < n; r++) { px[r] += mx[r]; py[r] += my[r]; }
        }

        // ---- 2. Stretch the layout over the island and seed each region at its spot ----
        double lx0 = land.Min(h => g.Position(h).X), lx1 = land.Max(h => g.Position(h).X);
        double ly0 = land.Min(h => g.Position(h).Y), ly1 = land.Max(h => g.Position(h).Y);
        double gx0 = px.Min(), gx1 = px.Max(), gy0 = py.Min(), gy1 = py.Max();
        double Stretch(double v, double v0, double v1, double to0, double to1) =>
            v1 - v0 < 1e-9 ? (to0 + to1) / 2 : to0 + (to1 - to0) * (0.2 + 0.6 * (v - v0) / (v1 - v0));

        var seeds = new int[n];
        foreach (int r in Enumerable.Range(0, n).OrderByDescending(r => target[r]).ThenBy(r => r))
        {
            double wantX = Stretch(px[r], gx0, gx1, lx0, lx1), wantY = Stretch(py[r], gy0, gy1, ly0, ly1);
            seeds[r] = land.Where(h => g.Owner[h] < 0)
                           .OrderBy(h => Sq(g.Position(h).X - wantX) + Sq(g.Position(h).Y - wantY) - BiomeFit(g, h, regions[r].Biome))
                           .ThenBy(h => h).First();
            g.Owner[seeds[r]] = r;
        }

        // ---- 3. Grow every region at once, each up to its target ----
        int[] size = Enumerable.Repeat(1, n).ToArray();
        var queue = new PriorityQueue<(int Hex, int Region), double>();
        void Expand(int hex, int r, double cost)
        {
            for (int d = 0; d < 6; d++)
            {
                int nb = g.Neighbor(hex, d);
                if (nb < 0 || !g.IsLand(nb) || g.Owner[nb] >= 0) continue;
                double step = (1.2 - 0.3 * BiomeFit(g, nb, regions[r].Biome) + rng.NextDouble() * 0.5)
                              / Math.Sqrt(Math.Max(1, target[r])); // big regions spread faster
                queue.Enqueue((nb, r), cost + Math.Max(0.01, step));
            }
        }
        for (int r = 0; r < n; r++) Expand(seeds[r], r, 0);

        while (queue.TryDequeue(out (int Hex, int Region) item, out double cost))
        {
            if (g.Owner[item.Hex] >= 0 || size[item.Region] >= target[item.Region]) continue;
            g.Owner[item.Hex] = item.Region;
            size[item.Region]++;
            Expand(item.Hex, item.Region, cost);
        }

        // ---- 4. Land still unclaimed joins the neighbouring region furthest below its target ----
        bool changed = true;
        while (changed)
        {
            changed = false;
            foreach (int hex in land)
            {
                if (g.Owner[hex] >= 0) continue;
                int best = -1;
                double bestFill = double.MaxValue;
                for (int d = 0; d < 6; d++)
                {
                    int nb = g.Neighbor(hex, d);
                    if (nb < 0 || g.Owner[nb] < 0) continue;
                    double fill = (double)size[g.Owner[nb]] / Math.Max(1, target[g.Owner[nb]]);
                    if (fill < bestFill) { bestFill = fill; best = g.Owner[nb]; }
                }
                if (best < 0) continue;
                g.Owner[hex] = best;
                size[best]++;
                changed = true;
            }
        }

        // ---- 5. Even out sizes that came out far from their targets ----
        Rebalance(g, target, size);
    }

    /// <summary>
    /// Evens out region sizes: a border hex moves from a region over its target to a
    /// neighbour under its target, whenever that brings the two closer to their targets and
    /// leaves the giving region in one piece. Repeated, sizes ripple through the map like
    /// water levelling out, so a boxed-in region can still reach its share.
    /// </summary>
    private static void Rebalance(HexGrid g, int[] target, int[] size)
    {
        double Fill(int r, int delta) => (double)(size[r] + delta) / Math.Max(1, target[r]);

        for (int pass = 0; pass < 200; pass++)
        {
            bool moved = false;
            for (int hex = 0; hex < g.Count; hex++)
            {
                int from = g.Owner[hex];
                if (from < 0 || size[from] <= 1) continue;

                // The neighbouring region this hex would help most.
                int to = -1;
                for (int d = 0; d < 6; d++)
                {
                    int nb = g.Neighbor(hex, d);
                    if (nb < 0 || g.Owner[nb] < 0 || g.Owner[nb] == from) continue;
                    int candidate = g.Owner[nb];
                    if (Fill(from, -1) > Fill(candidate, +1) && (to < 0 || Fill(candidate, 0) < Fill(to, 0))) to = candidate;
                }
                if (to < 0 || !StaysConnectedWithout(g, from, hex)) continue;

                g.Owner[hex] = to;
                size[from]--;
                size[to]++;
                moved = true;
            }
            if (!moved) break;
        }
    }

    /// <summary>Whether <paramref name="region"/> would still be one piece without <paramref name="removed"/>.</summary>
    private static bool StaysConnectedWithout(HexGrid g, int region, int removed)
    {
        int start = -1, total = 0;
        for (int i = 0; i < g.Count; i++)
            if (g.Owner[i] == region && i != removed) { total++; if (start < 0) start = i; }
        if (start < 0) return false;

        var seen = new HashSet<int> { start };
        var stack = new Stack<int>([start]);
        while (stack.Count > 0)
        {
            int i = stack.Pop();
            for (int d = 0; d < 6; d++)
            {
                int nb = g.Neighbor(i, d);
                if (nb >= 0 && nb != removed && g.Owner[nb] == region && seen.Add(nb)) stack.Push(nb);
            }
        }
        return seen.Count == total;
    }
    /// <summary>How much a region of this biome likes a hex: coastal regions the shore, mountain regions the heights.</summary>
    private static double BiomeFit(HexGrid g, int hex, Biome biome)
    {
        bool coastal = Enumerable.Range(0, 6).Any(d => g.Neighbor(hex, d) is int nb && nb >= 0 && g.Terrain[nb] == HexTerrain.Ocean);
        return biome switch
        {
            Biome.Coast => coastal ? 1 : -0.5,
            Biome.Mountain => 1.5 * g.Elevation[hex] - 0.5,
            _ => g.Terrain[hex] == HexTerrain.Mountains ? -0.5 : 0,
        };
    }
    // ================================================================ Helpers

    /// <summary>
    /// Splits <paramref name="total"/> whole units in proportion to <paramref name="weights"/>,
    /// each at least 1 (when there's enough), adding up exactly. Largest remainders get the leftovers.
    /// </summary>
    public static int[] Apportion(double[] weights, int total)
    {
        int n = weights.Length;
        double sum = weights.Sum();
        int[] result = new int[n];
        if (n == 0) return result;
        double[] exact = weights.Select(w => sum > 0 ? w / sum * total : (double)total / n).ToArray();
        for (int i = 0; i < n; i++) result[i] = Math.Max(total >= n ? 1 : 0, (int)Math.Floor(exact[i]));

        int diff = total - result.Sum();
        // Hand out (or take back) the difference, by largest (or smallest) remainder.
        int[] byRemainder = Enumerable.Range(0, n).OrderByDescending(i => exact[i] - result[i]).ThenBy(i => i).ToArray();
        for (int k = 0; diff != 0; k = (k + 1) % n)
        {
            int i = diff > 0 ? byRemainder[k] : byRemainder[n - 1 - k];
            if (diff > 0) { result[i]++; diff--; }
            else if (result[i] > 1) { result[i]--; diff++; }
        }
        return result;
    }

    internal static void Shuffle<T>(List<T> items, Pcg32 rng)
    {
        for (int i = items.Count - 1; i > 0; i--)
        {
            int j = rng.NextInt(i + 1);
            (items[i], items[j]) = (items[j], items[i]); // tuple swap, like a, b = b, a
        }
    }

    private static double Sq(double v) => v * v;
}

/// <summary>The map while it's being built: plain arrays, one slot per hex.</summary>
internal sealed class HexGrid(int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Count => Width * Height;

    public readonly HexTerrain[] Terrain = new HexTerrain[width * height];
    public readonly double[] Elevation = new double[width * height];   // land 0..1, water -1
    public readonly double[] Moisture = new double[width * height];
    public readonly double[] Temperature = new double[width * height];
    public readonly int[] Flow = Enumerable.Repeat(-1, width * height).ToArray();  // river direction, -1 none
    public readonly int[] Owner = Enumerable.Repeat(-1, width * height).ToArray(); // region index, -1 none

    public bool IsLand(int i) => Terrain[i] >= HexTerrain.Lowland;
    public int Neighbor(int i, int dir) => WorldMap.Neighbor(Width, Height, i, dir);
    public IEnumerable<int> LandHexes() => Enumerable.Range(0, Count).Where(IsLand);

    /// <summary>Hex centre in "hex units": neighbours are 1 apart in every direction.</summary>
    public (double X, double Y) Position(int i)
    {
        int col = i % Width, row = i / Width;
        return (col + 0.5 * (row & 1), row * 0.866);
    }

    /// <summary>Labels connected groups of hexes that pass <paramref name="include"/> (others get -1).</summary>
    public int[] Components(Func<int, bool> include, out int count)
    {
        int[] label = Enumerable.Repeat(-1, Count).ToArray();
        count = 0;
        for (int start = 0; start < Count; start++)
        {
            if (label[start] >= 0 || !include(start)) continue;
            var stack = new Stack<int>([start]);
            label[start] = count;
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                for (int d = 0; d < 6; d++)
                {
                    int n = Neighbor(i, d);
                    if (n >= 0 && label[n] < 0 && include(n)) { label[n] = count; stack.Push(n); }
                }
            }
            count++;
        }
        return label;
    }

    /// <summary>Steps from each hex to the nearest water (0 for water itself).</summary>
    public int[] DistanceToWater()
    {
        int[] dist = Enumerable.Repeat(int.MaxValue, Count).ToArray();
        var queue = new Queue<int>();
        for (int i = 0; i < Count; i++)
            if (!IsLand(i)) { dist[i] = 0; queue.Enqueue(i); }
        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            for (int d = 0; d < 6; d++)
            {
                int n = Neighbor(i, d);
                if (n >= 0 && dist[n] == int.MaxValue) { dist[n] = dist[i] + 1; queue.Enqueue(n); }
            }
        }
        return dist;
    }

    public RegionFeatures FeaturesOf(int region)
    {
        int hexes = 0, river = 0, coast = 0, lake = 0, hills = 0, mountains = 0;
        for (int i = 0; i < Count; i++)
        {
            if (Owner[i] != region) continue;
            hexes++;
            if (Flow[i] >= 0) river++;
            if (Terrain[i] == HexTerrain.Hills) hills++;
            if (Terrain[i] == HexTerrain.Mountains) mountains++;
            bool sea = false, pond = false;
            for (int d = 0; d < 6; d++)
            {
                int n = Neighbor(i, d);
                if (n < 0) continue;
                sea |= Terrain[n] == HexTerrain.Ocean;
                pond |= Terrain[n] == HexTerrain.Lake;
            }
            if (sea) coast++;
            if (pond) lake++;
        }
        return new RegionFeatures { Hexes = hexes, River = river, Coast = coast, Lake = lake, Hills = hills, Mountains = mountains };
    }

    /// <summary>Indexes of the regions sharing a hex edge with <paramref name="region"/>.</summary>
    public HashSet<int> BordersOf(int region)
    {
        var result = new HashSet<int>();
        for (int i = 0; i < Count; i++)
        {
            if (Owner[i] != region) continue;
            for (int d = 0; d < 6; d++)
            {
                int n = Neighbor(i, d);
                if (n >= 0 && Owner[n] >= 0 && Owner[n] != region) result.Add(Owner[n]);
            }
        }
        return result;
    }

    public WorldMap ToMap(Biome?[] biomes)
    {
        // C# vs Python: `new string(chars)` is like "".join(chars).
        char[] terrain = new char[Count], biome = new char[Count], owners = new char[Count], rivers = new char[Count], heights = new char[Count];
        for (int i = 0; i < Count; i++)
        {
            terrain[i] = WorldMap.TerrainChar(Terrain[i]);
            biome[i] = WorldMap.BiomeChar(IsLand(i) ? biomes[i] : null);
            owners[i] = Owner[i] >= 0 ? WorldMap.Base62[Owner[i]] : '-';
            rivers[i] = Flow[i] >= 0 ? (char)('0' + Flow[i]) : '-';
            heights[i] = IsLand(i) ? (char)('0' + (int)Math.Round(Elevation[i] * 9)) : '0';
        }
        return new WorldMap
        {
            Width = Width,
            Height = Height,
            Terrain = new string(terrain),
            Biomes = new string(biome),
            Owners = new string(owners),
            Rivers = new string(rivers),
            Heights = new string(heights),
        };
    }
}

/// <summary>
/// Smooth random hills: random values on a square lattice, blended between lattice points.
/// Values come from hashing the lattice coordinates, so the noise needs no stored table
/// and doesn't use up the realm's random numbers.
/// </summary>
internal sealed class ValueNoise(uint salt)
{
    private double Lattice(int x, int y)
    {
        // C# vs Python: `unchecked` lets integer multiplication wrap around instead of
        // failing, which is what a hash wants (Python ints never overflow at all).
        unchecked
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ salt * 0xCB1AB31Fu;
            h ^= h >> 13;
            h *= 0x5BD1E995u;
            h ^= h >> 15;
            return (h & 0xFFFFFF) / 16777216.0; // 0..1
        }
    }

    /// <summary>Noise at one point, 0..1.</summary>
    public double At(double x, double y)
    {
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        double fx = x - x0, fy = y - y0;
        // "Smoothstep" easing, so the blend has no visible creases at lattice lines.
        double sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
        double top = Lattice(x0, y0) + (Lattice(x0 + 1, y0) - Lattice(x0, y0)) * sx;
        double bottom = Lattice(x0, y0 + 1) + (Lattice(x0 + 1, y0 + 1) - Lattice(x0, y0 + 1)) * sx;
        return top + (bottom - top) * sy;
    }

    /// <summary>Several layers of noise, each finer and fainter: big landmasses with smaller bumps. 0..1.</summary>
    public double Fractal(double x, double y, int octaves)
    {
        double total = 0, amplitude = 1, frequency = 1, max = 0;
        for (int o = 0; o < octaves; o++)
        {
            total += At(x * frequency + o * 17.3, y * frequency - o * 9.1) * amplitude;
            max += amplitude;
            amplitude *= 0.5;
            frequency *= 2;
        }
        return total / max;
    }
}
