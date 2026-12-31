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
    }

    /// <summary>A whole village: same seed and terrain, same plan.</summary>
    internal sealed class VillagePlan
    {
        public int Seed;
        public float CenterX, CenterZ;
        public readonly List<PlannedBuilding> Buildings = new List<PlannedBuilding>();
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
        public int Houses = 4;
        public int Towers = 4;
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

        public static VillagePlan Plan(int seed, float cx, float cz, Height height, VillageSettings set)
        {
            var rng = new Random(seed);
            var plan = new VillagePlan { Seed = seed, CenterX = cx, CenterZ = cz };
            var placed = new List<Placed>();
            float R = set.Radius;

            s_level = set.Level;
            TryPlace(plan, placed, "workbench", 2, 2, 0f, 6f, cx, cz, height, set, rng,
                g => BuildingGenerator.WorkbenchShelter(rng, g), "open 2x2");
            HouseStyle storage = BuildingGenerator.StorageStyle(rng);
            TryPlace(plan, placed, "storage", storage.Width, storage.Depth, 5f, 12f, cx, cz, height, set, rng,
                g => BuildingGenerator.House(storage, g, rng), storage.ToString());
            TryPlace(plan, placed, "kitchen", 3, 2, 6f, 14f, cx, cz, height, set, rng,
                g => BuildingGenerator.Kitchen(rng, g), "open 3x2");
            for (int i = 0; i < set.Houses; i++)
            {
                HouseStyle st = BuildingGenerator.RandomHouse(rng);
                // Yards stick out 4 m in front.
                int depth = st.Depth + (st.Yard ? 2 : 0);
                TryPlace(plan, placed, $"house {i + 1}", st.Width, depth, 9f, R - 5f, cx, cz, height, set, rng,
                    g => BuildingGenerator.House(st, g, rng), st.ToString());
            }
            if (set.Palisade)
            {
                Palisade(plan, cx, cz, R, height, set, rng);
            }
            float turn = (float)rng.NextDouble() * 90f;
            for (int i = 0; i < set.Towers; i++)
            {
                float a = (turn + i * 360f / Math.Max(1, set.Towers)) * (float)Math.PI / 180f;
                float r = R - 3.5f;
                TryPlaceAt(plan, placed, $"tower {i + 1}", 2, 2, cx + r * (float)Math.Cos(a), cz + r * (float)Math.Sin(a),
                    cx, cz, height, set, g => BuildingGenerator.Tower(g), "tower");
            }
            return plan;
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
                    pieces.Add(new PieceSpec { Prefab = "wood_gate", X = x, Y = y + 1f, Z = z, Yaw = yaw, Stage = Stage.Walls });
                }
                else
                {
                    pieces.Add(new PieceSpec { Prefab = "stake_wall", X = x, Y = y - 0.2f, Z = z, Yaw = yaw, Stage = Stage.Walls });
                }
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
