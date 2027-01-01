using System;
using System.Collections.Generic;

namespace NpcsAlive.Village
{
    /// <summary>One building of a village plan, with its pieces in its own coordinates.</summary>
    internal sealed class PlannedBuilding
    {
        public string Name;
        /// <summary>World position of the building's origin (floor centre, at floor height).</summary>
        public float X, Y, Z;
        /// <summary>Degrees; the building's front (-Z) faces the village centre.</summary>
        public float Yaw;
        public List<PieceSpec> Pieces;
        public string Style;
        /// <summary>Footprint in modules, for levelling.</summary>
        public int W, D;
        /// <summary>The ground under the footprint is to be levelled to just below the floor before building.</summary>
        public bool Level;
        /// <summary>
        /// Index of the building this one replaces on the same plot, or -1. It is built once every first building
        /// stands; its builders first take down what of the old one it does not reuse.
        /// </summary>
        public int Replaces = -1;
    }

    /// <summary>One 2 m step of a road: paved (the main road to the gate) or a dirt path (a door to the road).</summary>
    internal struct RoadPoint
    {
        public float X, Z;
        public bool Paved;
        /// <summary>The building it serves; made once that building is finished.</summary>
        public int Building;
    }

    /// <summary>A whole village: same seed and terrain, same plan.</summary>
    internal sealed class VillagePlan
    {
        public int Seed;
        public float CenterX, CenterZ;
        /// <summary>Palisade radius the plan ended up with; grows past the setting when the houses need room.</summary>
        public float Radius;
        /// <summary>Villagers the plan was sized for.</summary>
        public int Population;
        /// <summary>Storage rooms added because the chests were full ("storage +1", ...).</summary>
        public int ExtraStorage;
        public readonly List<PlannedBuilding> Buildings = new List<PlannedBuilding>();
        /// <summary>Main road first, then each building's path, in building order.</summary>
        public readonly List<RoadPoint> Roads = new List<RoadPoint>();
        public bool HasGate;
        public float GateX, GateZ;
        /// <summary>Buildings the planner found no room for, for the log.</summary>
        public readonly List<string> Skipped = new List<string>();

        public int PieceCount
        {
            get
            {
                int n = 0;
                foreach (PlannedBuilding b in Buildings)
                {
                    n += b.Pieces.Count;
                }
                return n;
            }
        }

        /// <summary>A short fingerprint of every piece, to check that a plan is the same after a restart.</summary>
        public string Fingerprint()
        {
            unchecked
            {
                int h = 17;
                foreach (PlannedBuilding b in Buildings)
                {
                    foreach (PieceSpec p in b.Pieces)
                    {
                        h = h * 31 + p.Prefab.GetHashCode();
                        h = h * 31 + (int)Math.Round((b.X + p.X) * 10);
                        h = h * 31 + (int)Math.Round((b.Y + p.Y) * 10);
                        h = h * 31 + (int)Math.Round((b.Z + p.Z) * 10);
                    }
                }
                return h.ToString("x8");
            }
        }
    }

    internal sealed class VillageSettings
    {
        public float Radius = 35f;
        /// <summary>Fewest houses, whatever the population.</summary>
        public int Houses = 4;
        public int Towers = 4;
        /// <summary>Villagers the plan is sized for: a house per NpcsPerHouse, extra storage and kitchens as it grows.</summary>
        public int Population;
        public int NpcsPerHouse = 2;
        public int NpcsPerStorage = 10;
        public int NpcsPerKitchen = 12;
        /// <summary>Storage rooms asked for because the chests were full, on top of those for the population.</summary>
        public int ExtraStorage;
        /// <summary>Plan a paved main road and dirt paths to the doors.</summary>
        public bool Roads = true;
        /// <summary>Share of house plots that get a bigger house later, replacing the first.</summary>
        public double UpgradeShare = 0.5;
        public bool Palisade = true;
        /// <summary>Largest height difference under a building's footprint, in metres.</summary>
        public float MaxHeightDifference = 2f;
        public float WaterLevel = 30f;
        /// <summary>Level the ground under houses, storage, kitchen and workbench; the floor then needs no posts.</summary>
        public bool Level = true;
    }

    /// <summary>
    /// Lays out a village around a centre, free of game types: the workbench in the middle, storage and kitchen
    /// near it, houses in a ring, towers just inside a palisade with a gate. Every building faces the centre and
    /// goes on the flattest free plot of its ring that is above water.
    /// </summary>
    internal static class VillageLayout
    {
        /// <summary>Absolute ground height at a world point.</summary>
        public delegate float Height(float x, float z);

        private struct Placed
        {
            public float X, Z, R;
        }

        /// <summary>
        /// Plans the village; when a house finds no room inside the palisade, plans again with an 8 m wider one
        /// (up to 4 times).
        /// </summary>
        public static VillagePlan Plan(int seed, float cx, float cz, Height height, VillageSettings set)
        {
            VillagePlan plan = null;
            for (int grow = 0; grow <= 4; grow++)
            {
                plan = PlanOnce(seed, cx, cz, height, set, set.Radius + grow * 8f);
                if (!plan.Skipped.Exists(n => n.StartsWith("house")))
                {
                    break;
                }
            }
            return plan;
        }

        /// <summary>
        /// The buildings, in plan order. The fixed core comes first, then one entry per villager slot, so a larger
        /// population only appends buildings and leaves the ones already planned where they were.
        /// </summary>
        private static List<string> Program(VillageSettings set)
        {
            var list = new List<string> { "workbench", "storage 1", "kitchen 1", "defences" };
            int houses = 0, storages = 1, kitchens = 1;
            for (int i = 0; i < set.Houses; i++)
            {
                list.Add($"house {++houses}");
            }
            for (int n = 1; n <= set.Population; n++)
            {
                int per = Math.Max(1, set.NpcsPerHouse);
                if ((n + per - 1) / per > houses)
                {
                    list.Add($"house {++houses}");
                }
                if (set.NpcsPerStorage > 0 && n / set.NpcsPerStorage + 1 > storages)
                {
                    list.Add($"storage {++storages}");
                }
                if (set.NpcsPerKitchen > 0 && n / set.NpcsPerKitchen + 1 > kitchens)
                {
                    list.Add($"kitchen {++kitchens}");
                }
            }
            // Named apart from the population's storage rooms, so a larger population does not rename them.
            for (int i = 1; i <= set.ExtraStorage; i++)
            {
                list.Add($"storage +{i}");
            }
            return list;
        }

        /// <summary>A random stream per building, so adding buildings later does not change earlier ones.</summary>
        private static Random Rng(int seed, string name)
        {
            unchecked
            {
                int h = (int)2166136261;
                foreach (char c in name)
                {
                    h = (h ^ c) * 16777619;
                }
                return new Random(seed ^ h);
            }
        }

        private static VillagePlan PlanOnce(int seed, float cx, float cz, Height height, VillageSettings set, float R)
        {
            var plan = new VillagePlan { Seed = seed, CenterX = cx, CenterZ = cz, Radius = R, Population = set.Population, ExtraStorage = set.ExtraStorage };
            var placed = new List<Placed>();
            s_level = set.Level;
            foreach (string name in Program(set))
            {
                Random rng = Rng(seed, name);
                if (name == "workbench")
                {
                    TryPlace(plan, placed, name, 2, 2, 0f, 6f, cx, cz, height, set, rng,
                        g => BuildingGenerator.WorkbenchShelter(rng, g), "open 2x2");
                }
                else if (name.StartsWith("storage"))
                {
                    HouseStyle st = BuildingGenerator.StorageStyle(rng);
                    TryPlace(plan, placed, name, st.Width, st.Depth, 5f, name == "storage 1" ? 12f : R - 5f, cx, cz, height, set, rng,
                        g => BuildingGenerator.House(st, g, rng), st.ToString());
                    Retry(plan, placed, name, st.Width, st.Depth, R, cx, cz, height, set, rng,
                        g => BuildingGenerator.House(st, g, rng), st.ToString());
                }
                else if (name.StartsWith("kitchen"))
                {
                    TryPlace(plan, placed, name, 3, 2, 6f, name == "kitchen 1" ? 14f : R - 5f, cx, cz, height, set, rng,
                        g => BuildingGenerator.Kitchen(rng, g), "open 3x2");
                    Retry(plan, placed, name, 3, 2, R, cx, cz, height, set, rng, g => BuildingGenerator.Kitchen(rng, g), "open 3x2");
                }
                else if (name == "defences")
                {
                    // Towers just inside the palisade, more of them on a wider ring.
                    int towers = set.Towers <= 0 ? 0 : Math.Max(set.Towers, (int)Math.Round(set.Towers * R / set.Radius));
                    float turn = (float)rng.NextDouble() * 90f;
                    for (int i = 0; i < towers; i++)
                    {
                        float a = (turn + i * 360f / towers) * (float)Math.PI / 180f;
                        float r = R - 3.5f;
                        TryPlaceAt(plan, placed, $"tower {i + 1}", 2, 2, cx + r * (float)Math.Cos(a), cz + r * (float)Math.Sin(a),
                            cx, cz, height, set, g => BuildingGenerator.Tower(g), "tower");
                    }
                    if (set.Palisade)
                    {
                        Palisade(plan, cx, cz, R, height, set, rng);
                    }
                }
                else
                {
                    HouseStyle st = BuildingGenerator.RandomFirstHouse(rng);
                    // Some plots get a bigger house later, which replaces the first; the plot is sized for both.
                    HouseStyle up = rng.NextDouble() < set.UpgradeShare ? BuildingGenerator.RandomUpgrade(rng) : null;
                    int w = Math.Max(st.TotalWidth, up?.TotalWidth ?? 0);
                    int d = Math.Max(st.TotalDepth, up?.TotalDepth ?? 0);
                    int count = plan.Buildings.Count;
                    TryPlace(plan, placed, name, w, d, 9f, R - 5f, cx, cz, height, set, rng,
                        g => BuildingGenerator.House(st, g, rng), st.ToString());
                    if (up != null && plan.Buildings.Count > count)
                    {
                        PlannedBuilding first = plan.Buildings[count];
                        Add(plan, new List<Placed>(), $"{name} rebuilt", w, d, first.X, first.Z, cx, cz, height,
                            g => BuildingGenerator.House(up, g, rng), up.ToString());
                        plan.Buildings[plan.Buildings.Count - 1].Replaces = count;
                    }
                }
            }
            if (set.Roads)
            {
                Roads(plan, placed, cx, cz);
            }
            return plan;
        }

        private const float RoadStep = 2f;

        /// <summary>
        /// A paved road from the workbench out to the gate, then a dirt path from each building's door to the
        /// nearest point of that road (to the centre without a gate). Steps that fall on another building are left out.
        /// </summary>
        private static void Roads(VillagePlan plan, List<Placed> placed, float cx, float cz)
        {
            int workbench = plan.Buildings.FindIndex(b => b.Name == "workbench");
            float ex = cx, ez = cz;
            if (plan.HasGate && workbench >= 0)
            {
                ex = plan.GateX;
                ez = plan.GateZ;
                // Inside the gate: from 3 m off the centre to 1 m short of the palisade.
                Line(plan, placed, cx, cz, ex, ez, 3f, 1f, true, workbench, -1);
            }
            for (int b = 0; b < plan.Buildings.Count; b++)
            {
                PlannedBuilding pb = plan.Buildings[b];
                if (b == workbench || pb.Name == "palisade" || pb.Name.StartsWith("tower") || pb.Replaces >= 0)
                {
                    continue;
                }
                // The front (-Z) faces the centre; the path starts 1.5 m out from it.
                Rotate(0f, -(pb.D * BuildingGenerator.Module / 2f + 1.5f), pb.Yaw, out float fx, out float fz);
                float sx = pb.X + fx, sz = pb.Z + fz;
                // Nearest point of the main road (centre to gate), or the centre.
                float tx = cx, tz = cz;
                if (plan.HasGate)
                {
                    float dx = ex - cx, dz = ez - cz;
                    float len2 = dx * dx + dz * dz;
                    float t = len2 > 0f ? Math.Max(0f, Math.Min(1f, ((sx - cx) * dx + (sz - cz) * dz) / len2)) : 0f;
                    tx = cx + t * dx;
                    tz = cz + t * dz;
                }
                Line(plan, placed, sx, sz, tx, tz, 0f, plan.HasGate ? 1f : 3f, false, b, b);
            }
        }

        /// <summary>Road steps from (x0, z0) to (x1, z1), leaving out <paramref name="skipStart"/> and <paramref name="skipEnd"/> metres.</summary>
        private static void Line(VillagePlan plan, List<Placed> placed, float x0, float z0, float x1, float z1,
            float skipStart, float skipEnd, bool paved, int building, int own)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float len = (float)Math.Sqrt(dx * dx + dz * dz);
            if (len < 0.1f)
            {
                return;
            }
            for (float d = skipStart; d <= len - skipEnd; d += RoadStep)
            {
                float x = x0 + dx * d / len, z = z0 + dz * d / len;
                if (OnBuilding(plan, placed, x, z, own) || NearRoad(plan, x, z, paved ? 0.5f : 1.5f))
                {
                    continue;
                }
                plan.Roads.Add(new RoadPoint { X = x, Z = z, Paved = paved, Building = building });
            }
        }

        private static bool OnBuilding(VillagePlan plan, List<Placed> placed, float x, float z, int own)
        {
            for (int b = 0; b < plan.Buildings.Count; b++)
            {
                PlannedBuilding pb = plan.Buildings[b];
                if (b == own || pb.Name == "palisade" || pb.Replaces >= 0)
                {
                    continue;
                }
                float r = Footprint(pb.W, pb.D) * 0.8f;
                float dx = x - pb.X, dz = z - pb.Z;
                if (dx * dx + dz * dz < r * r)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool NearRoad(VillagePlan plan, float x, float z, float within)
        {
            foreach (RoadPoint r in plan.Roads)
            {
                float dx = x - r.X, dz = z - r.Z;
                if (dx * dx + dz * dz < within * within)
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>A core building with no room near the centre: tries anywhere inside the palisade.</summary>
        private static void Retry(VillagePlan plan, List<Placed> placed, string name, int w, int d, float R,
            float cx, float cz, Height height, VillageSettings set, Random rng,
            Func<BuildingGenerator.GroundBelow, List<PieceSpec>> make, string style)
        {
            if (plan.Skipped.Remove(name))
            {
                TryPlace(plan, placed, name, w, d, 5f, R - 5f, cx, cz, height, set, rng, make, style);
            }
        }

        /// <summary>Tries plots on rings between <paramref name="rMin"/> and <paramref name="rMax"/>; keeps the flattest.</summary>
        private static void TryPlace(VillagePlan plan, List<Placed> placed, string name, int w, int d, float rMin, float rMax,
            float cx, float cz, Height height, VillageSettings set, Random rng,
            Func<BuildingGenerator.GroundBelow, List<PieceSpec>> make, string style)
        {
            float bestScore = float.MaxValue;
            float bx = 0, bz = 0;
            float start = (float)rng.NextDouble() * 360f;
            float radius = Footprint(w, d);
            // Room to the next building: 4 to 10 m, at random.
            float gap = 4f + (float)rng.NextDouble() * 6f;
            for (float r = rMin; r <= Math.Max(rMin, rMax); r += 2f)
            {
                int steps = r < 1f ? 1 : Math.Max(8, (int)(2 * Math.PI * r / 3f));
                for (int s = 0; s < steps; s++)
                {
                    float a = (start + s * 360f / steps) * (float)Math.PI / 180f;
                    float x = cx + r * (float)Math.Cos(a);
                    float z = cz + r * (float)Math.Sin(a);
                    if (Collides(placed, x, z, radius + gap))
                    {
                        continue;
                    }
                    float score = Unevenness(x, z, w, d, Face(x, z, cx, cz), height, set, out bool ok);
                    if (!ok)
                    {
                        continue;
                    }
                    // Prefer flat ground, then the inner part of the ring.
                    score += (r - rMin) * 0.05f;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bx = x;
                        bz = z;
                    }
                }
            }
            if (bestScore == float.MaxValue)
            {
                plan.Skipped.Add(name);
                return;
            }
            Add(plan, placed, name, w, d, bx, bz, cx, cz, height, make, style);
        }

        private static void TryPlaceAt(VillagePlan plan, List<Placed> placed, string name, int w, int d, float x, float z,
            float cx, float cz, Height height, VillageSettings set, Func<BuildingGenerator.GroundBelow, List<PieceSpec>> make, string style)
        {
            Unevenness(x, z, w, d, Face(x, z, cx, cz), height, set, out bool ok);
            if (!ok || Collides(placed, x, z, Footprint(w, d) + 2f))
            {
                plan.Skipped.Add(name);
                return;
            }
            Add(plan, placed, name, w, d, x, z, cx, cz, height, make, style);
        }

        private static void Add(VillagePlan plan, List<Placed> placed, string name, int w, int d, float x, float z,
            float cx, float cz, Height height, Func<BuildingGenerator.GroundBelow, List<PieceSpec>> make, string style)
        {
            float yaw = Face(x, z, cx, cz);
            // Towers stand on posts. Other buildings: with levelling, the floor goes on the mean ground height and
            // the ground under it (with a metre round it) is levelled to just below; without, on the highest
            // ground with posts under the lower corners.
            bool level = s_level && !name.StartsWith("tower");
            float floor = (level ? MeanUnder(x, z, w, d, yaw, height) : HighestUnder(x, z, w, d, yaw, height)) + 0.05f;
            float hw = w * BuildingGenerator.Module / 2f + 1f, hd = d * BuildingGenerator.Module / 2f + 1f;
            List<PieceSpec> pieces = make((lx, lz) =>
            {
                Rotate(lx, lz, yaw, out float wx, out float wz);
                float below = height(x + wx, z + wz) - floor;
                if (level && Math.Abs(lx) <= hw && Math.Abs(lz) <= hd)
                {
                    // Vanilla levelling moves the ground at most 1 m: deeper hollows still get posts.
                    return Math.Min(-0.05f, below + 1f);
                }
                return below;
            });
            plan.Buildings.Add(new PlannedBuilding { Name = name, X = x, Y = floor, Z = z, Yaw = yaw, Pieces = pieces, Style = style, W = w, D = d, Level = level });
            placed.Add(new Placed { X = x, Z = z, R = Footprint(w, d) });
        }

        /// <summary>
        /// A ring of stake walls at <paramref name="radius"/>, following the ground, with a gate; no wall over water.
        /// Pieces are in world coordinates around the centre.
        /// </summary>
        private static void Palisade(VillagePlan plan, float cx, float cz, float radius, Height height, VillageSettings set, Random rng)
        {
            var pieces = new List<PieceSpec>();
            const float step = 2.2f;
            int n = (int)Math.Ceiling(2 * Math.PI * radius / step);
            int gate = rng.Next(n);
            (float x, float z)? gateAt = null;
            for (int i = 0; i < n; i++)
            {
                float a = i * 2f * (float)Math.PI / n;
                float x = radius * (float)Math.Cos(a);
                float z = radius * (float)Math.Sin(a);
                float y = height(cx + x, cz + z);
                if (y < set.WaterLevel + 0.3f)
                {
                    continue;
                }
                // Along the tangent: local +X maps to (-sin a, cos a).
                float yaw = (float)(Math.Atan2(-Math.Cos(a), -Math.Sin(a)) * 180.0 / Math.PI);
                if (i == gate)
                {
                    gateAt = (x, z);
                    pieces.Add(new PieceSpec { Prefab = "wood_gate", X = x, Y = y + 1f, Z = z, Yaw = yaw, Stage = Stage.Walls });
                }
                else
                {
                    pieces.Add(new PieceSpec { Prefab = "stake_wall", X = x, Y = y - 0.2f, Z = z, Yaw = yaw, Stage = Stage.Walls });
                }
            }
            if (gateAt.HasValue)
            {
                plan.HasGate = true;
                plan.GateX = cx + gateAt.Value.x;
                plan.GateZ = cz + gateAt.Value.z;
            }
            plan.Buildings.Add(new PlannedBuilding { Name = "palisade", X = cx, Y = 0f, Z = cz, Yaw = 0f, Pieces = pieces, Style = $"{pieces.Count} pieces, gate {gate}" });
        }

        /// <summary>Yaw that turns the building's front (-Z) towards the centre.</summary>
        private static float Face(float x, float z, float cx, float cz)
        {
            float dx = cx - x, dz = cz - z;
            if (dx * dx + dz * dz < 0.01f)
            {
                return 0f;
            }
            // Local -Z maps to (-sin yaw, -cos yaw).
            return (float)(Math.Atan2(-dx, -dz) * 180.0 / Math.PI);
        }

        /// <summary>As Unity's Quaternion.Euler(0, yaw, 0) applied to (x, 0, z).</summary>
        private static void Rotate(float x, float z, float yaw, out float wx, out float wz)
        {
            double r = yaw * Math.PI / 180.0;
            float c = (float)Math.Cos(r), s = (float)Math.Sin(r);
            wx = x * c + z * s;
            wz = -x * s + z * c;
        }

        /// <summary>Height difference under the footprint; not ok over water or beyond the limit.</summary>
        private static float Unevenness(float x, float z, int w, int d, float yaw, Height height, VillageSettings set, out bool ok)
        {
            float min = float.MaxValue, max = float.MinValue;
            Sample(x, z, w, d, yaw, height, ref min, ref max);
            ok = min > set.WaterLevel + 0.5f && max - min <= set.MaxHeightDifference;
            return max - min;
        }

        [ThreadStatic] private static bool s_level;

        private static float MeanUnder(float x, float z, int w, int d, float yaw, Height height)
        {
            float hw = w * BuildingGenerator.Module / 2f, hd = d * BuildingGenerator.Module / 2f;
            float sum = 0f;
            int n = 0;
            for (float lx = -hw; lx <= hw + 0.01f; lx += 2f)
            {
                for (float lz = -hd; lz <= hd + 0.01f; lz += 2f)
                {
                    Rotate(lx, lz, yaw, out float wx, out float wz);
                    sum += height(x + wx, z + wz);
                    n++;
                }
            }
            return sum / n;
        }

        /// <summary>Points 2 m apart covering the footprint and a metre round it, in building coordinates.</summary>
        public static List<(float x, float z)> LevelPoints(int w, int d)
        {
            var list = new List<(float, float)>();
            float hw = w * BuildingGenerator.Module / 2f + 1f, hd = d * BuildingGenerator.Module / 2f + 1f;
            for (float lx = -hw + 1f; lx <= hw - 0.99f; lx += 2f)
            {
                for (float lz = -hd + 1f; lz <= hd - 0.99f; lz += 2f)
                {
                    list.Add((lx, lz));
                }
            }
            return list;
        }

        private static float HighestUnder(float x, float z, int w, int d, float yaw, Height height)
        {
            float min = float.MaxValue, max = float.MinValue;
            Sample(x, z, w, d, yaw, height, ref min, ref max);
            return max;
        }

        private static void Sample(float x, float z, int w, int d, float yaw, Height height, ref float min, ref float max)
        {
            float hw = w * BuildingGenerator.Module / 2f, hd = d * BuildingGenerator.Module / 2f;
            for (float lx = -hw; lx <= hw + 0.01f; lx += 2f)
            {
                for (float lz = -hd; lz <= hd + 0.01f; lz += 2f)
                {
                    Rotate(lx, lz, yaw, out float wx, out float wz);
                    float h = height(x + wx, z + wz);
                    min = Math.Min(min, h);
                    max = Math.Max(max, h);
                }
            }
        }

        /// <summary>Radius of a circle around a w by d module footprint.</summary>
        private static float Footprint(int w, int d)
        {
            float hw = w * BuildingGenerator.Module / 2f, hd = d * BuildingGenerator.Module / 2f;
            return (float)Math.Sqrt(hw * hw + hd * hd);
        }

        private static bool Collides(List<Placed> placed, float x, float z, float r)
        {
            foreach (Placed p in placed)
            {
                float dx = p.X - x, dz = p.Z - z;
                float need = p.R + r;
                if (dx * dx + dz * dz < need * need)
                {
                    return true;
                }
            }
            return false;
        }
    }
}
