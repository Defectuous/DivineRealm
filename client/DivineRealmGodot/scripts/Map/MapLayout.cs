using DivineRealm.Sim.Core;
using DivineRealm.Sim.Models;
using Godot;

namespace DivineRealm.Client.Map;

/// <summary>
/// Where each region sits on screen. The simulation only knows which regions border
/// which (a graph), so the client invents positions: neighbours pull together like
/// springs, everything else pushes apart, and big regions get big circles.
/// Seeded from the realm's seed, so a realm always looks the same.
/// Positions are in "layout units"; the map view scales them to fit the screen.
/// </summary>
public sealed class MapLayout
{
    public IReadOnlyDictionary<string, Vector2> Centers { get; }
    public IReadOnlyDictionary<string, float> Radii { get; }

    /// <summary>The box around every region, used to fit the map on screen.</summary>
    public Rect2 Bounds { get; }

    private MapLayout(Dictionary<string, Vector2> centers, Dictionary<string, float> radii)
    {
        Centers = centers;
        Radii = radii;

        Rect2 bounds = new(centers.Values.First(), Vector2.Zero);
        foreach ((string id, Vector2 c) in centers)
        {
            float r = radii[id];
            bounds = bounds.Expand(c - new Vector2(r, r)).Expand(c + new Vector2(r, r));
        }
        Bounds = bounds;
    }

    public static MapLayout Compute(Realm realm)
    {
        List<Region> regions = realm.Regions;
        int n = regions.Count;
        var index = new Dictionary<string, int>();
        for (int i = 0; i < n; i++) index[regions[i].Id] = i;

        // Circle size follows area (sqrt, so a region 4x bigger is 2x wider).
        double meanArea = regions.Average(r => r.AreaKm2);
        float[] radius = regions.Select(r => (float)Math.Clamp(Math.Sqrt(r.AreaKm2 / meanArea), 0.6, 1.6)).ToArray();

        // Each border once, as index pairs.
        var edges = new List<(int A, int B)>();
        foreach (Region r in regions)
            foreach (string nb in r.NeighborIds)
                if (index.TryGetValue(nb, out int j) && index[r.Id] < j) edges.Add((index[r.Id], j));

        // Start on a jittered ring. A separate PRNG stream so the layout never
        // disturbs the simulation's own random numbers.
        var rng = new Pcg32(realm.Seed, stream: 7);
        var pos = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            double angle = Math.Tau * i / n + rng.NextDouble() * 0.5;
            float ring = n * 0.45f;
            pos[i] = new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle)) * ring;
        }

        // ---- Force-directed relaxation ----
        float step = 1.0f;
        for (int iter = 0; iter < 500; iter++)
        {
            var move = new Vector2[n];

            // Everything repels; overlapping circles repel hard.
            for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    Vector2 delta = pos[i] - pos[j];
                    float d = Math.Max(delta.Length(), 0.01f);
                    Vector2 dir = delta / d;
                    float minDistance = radius[i] + radius[j] + 0.3f;
                    float push = 2.0f / (d * d) + (d < minDistance ? (minDistance - d) * 2f : 0f);
                    move[i] += dir * push;
                    move[j] -= dir * push;
                }

            // Neighbours pull toward a comfortable distance, like springs.
            foreach ((int a, int b) in edges)
            {
                Vector2 delta = pos[a] - pos[b];
                float d = Math.Max(delta.Length(), 0.01f);
                float rest = radius[a] + radius[b] + 0.45f;
                Vector2 pull = delta / d * ((d - rest) * 0.3f);
                move[a] -= pull;
                move[b] += pull;
            }

            // A little gravity keeps unconnected bits from drifting off.
            for (int i = 0; i < n; i++)
            {
                move[i] -= pos[i] * 0.02f;
                float len = move[i].Length();
                if (len > step) move[i] *= step / len; // cool down: smaller steps over time
                pos[i] += move[i];
            }
            step = Math.Max(0.02f, step * 0.99f);
        }

        var centers = new Dictionary<string, Vector2>();
        var radii = new Dictionary<string, float>();
        for (int i = 0; i < n; i++)
        {
            centers[regions[i].Id] = pos[i];
            radii[regions[i].Id] = radius[i];
        }
        return new MapLayout(centers, radii);
    }

    /// <summary>
    /// The layout turned by <paramref name="angle"/> radians. The map view tries a few
    /// angles and keeps the one that best fills its shape (a wide panel wants a wide map).
    /// </summary>
    public MapLayout Rotated(float angle)
    {
        var centers = Centers.ToDictionary(kv => kv.Key, kv => kv.Value.Rotated(angle));
        return new MapLayout(centers, Radii.ToDictionary(kv => kv.Key, kv => kv.Value));
    }

    /// <summary>
    /// A stable number from a string. (C#'s string.GetHashCode changes every run,
    /// unlike what you might expect from Python with PYTHONHASHSEED fixed.)
    /// </summary>
    public static uint StableHash(string text)
    {
        uint hash = 2166136261; // FNV-1a
        foreach (char c in text)
        {
            hash ^= c;
            hash *= 16777619;
        }
        return hash;
    }
}
