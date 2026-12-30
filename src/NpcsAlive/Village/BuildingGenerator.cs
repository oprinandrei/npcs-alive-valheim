using System;
using System.Collections.Generic;

namespace NpcsAlive.Village
{
    /// <summary>Build order: each stage rests on the ones before it, so every piece is supported when placed.</summary>
    internal enum Stage
    {
        Foundation = 0,
        Walls = 1,
        Roof = 2,
        Furniture = 3,
    }

    /// <summary>One vanilla piece of a building, in the building's own coordinates (metres, yaw in degrees).</summary>
    internal struct PieceSpec
    {
        public string Prefab;
        public float X;
        public float Y;
        public float Z;
        public float Yaw;
        public Stage Stage;

        public override string ToString() => $"{Prefab} ({X:0.0},{Y:0.0},{Z:0.0}) yaw {Yaw:0} {Stage}";
    }

    internal enum RoofStyle
    {
        /// <summary>45° plank roof, rises 2 m per module.</summary>
        Steep,
        /// <summary>26° plank roof, rises 1 m per module.</summary>
        Low,
        /// <summary>26° turf roof.</summary>
        Turf,
        /// <summary>One 26° slope from the high back wall down to the front.</summary>
        Shed,
    }

    internal enum WallStyle
    {
        Planks,
        Logs,
    }

    /// <summary>What a building is for; decides walls and contents.</summary>
    internal enum Purpose
    {
        /// <summary>Walls, door, beds, fire, chests.</summary>
        Home,
        /// <summary>Walls and door, chests along the walls; the village stockpile.</summary>
        Storage,
        /// <summary>Roof on posts, open sides; contents from the caller (kitchen, workbench).</summary>
        Open,
    }

    /// <summary>Everything that makes one house differ from another. Made from a seed by <see cref="BuildingGenerator.RandomHouse"/>.</summary>
    internal sealed class HouseStyle
    {
        /// <summary>Modules along X, the ridge.</summary>
        public int Width = 3;
        /// <summary>Modules along Z; 2 or 4.</summary>
        public int Depth = 2;
        public RoofStyle Roof = RoofStyle.Steep;
        public WallStyle Walls = WallStyle.Planks;
        /// <summary>Door on the front (-Z) wall, or on the left (-X) end.</summary>
        public bool SideDoor;
        /// <summary>Module the door is in, counted along its wall.</summary>
        public int DoorSlot;
        public bool Yard;
        public bool Torches;
        public bool BedsLeft;
        /// <summary>Module along X the fire is under; the roof above it is left open for the smoke.</summary>
        public int FireSlot;
        /// <summary>Modules along X with a window (a half-height wall) in the front and back walls; -1 for none.</summary>
        public int FrontWindow = -1;
        public int BackWindow = -1;
        public Purpose Purpose = Purpose.Home;

        public override string ToString() =>
            $"{Purpose} {Width}x{Depth} {Roof} roof, {Walls}, door {(SideDoor ? "side" : "front")} {DoorSlot}, fire {FireSlot}, windows {FrontWindow}/{BackWindow}{(Yard ? ", yard" : "")}{(Torches ? ", torches" : "")}";
    }

    /// <summary>
    /// Procedural buildings from vanilla pieces on a 2 m grid, free of game types. A building's origin is the centre
    /// of its floor at floor height; +Z is the back, the front is -Z.
    /// </summary>
    /// <remarks>
    /// Piece conventions, measured in game: walls and poles have their pivot at mid height; a roof piece at yaw 0
    /// rises towards -Z; a gable triangle (wood_wall_roof*) at yaw 0 is tall at its +X end and has its pivot at its
    /// bottom edge.
    /// </remarks>
    internal static class BuildingGenerator
    {
        /// <summary>Vanilla wood pieces are 2 m.</summary>
        public const float Module = 2f;

        /// <summary>Wall height, floor to eave.</summary>
        private const float Eave = 2f;

        /// <summary>Ground height at a building-local point, relative to the floor (negative = below).</summary>
        public delegate float GroundBelow(float x, float z);

        private sealed class RoofPieces
        {
            public string Slope;
            public string Ridge;
            public string Gable;
            /// <summary>Filler under a gable triangle, one module wide and <see cref="Rise"/> high.</summary>
            public string Filler;
            /// <summary>Height a slope piece rises over one module.</summary>
            public float Rise;
            /// <summary>Height of the slope piece's pivot above the bottom of its module.</summary>
            public float SlopePivot;
            /// <summary>Height of the ridge piece's pivot below the ridge line.</summary>
            public float RidgeDrop;
        }

        private static RoofPieces PiecesFor(RoofStyle r)
        {
            switch (r)
            {
                case RoofStyle.Steep:
                    return new RoofPieces { Slope = "wood_roof_45", Ridge = "wood_roof_top_45", Gable = "wood_wall_roof_45", Filler = "woodwall", Rise = 2f, SlopePivot = 1f, RidgeDrop = 0.5f };
                case RoofStyle.Turf:
                    return new RoofPieces { Slope = "turf_roof", Ridge = "turf_roof_top", Gable = "turf_roof_wall", Filler = "wood_wall_half", Rise = 1f, SlopePivot = 0f, RidgeDrop = 0.4f };
                default:
                    return new RoofPieces { Slope = "wood_roof", Ridge = "wood_roof_top", Gable = "wood_wall_roof", Filler = "wood_wall_half", Rise = 1f, SlopePivot = 0f, RidgeDrop = 0.2f };
            }
        }

        /// <summary>A random but repeatable house style.</summary>
        public static HouseStyle RandomHouse(Random rng)
        {
            var s = new HouseStyle
            {
                Depth = rng.Next(4) == 0 ? 4 : 2,
                Roof = (RoofStyle)rng.Next(4),
                Walls = rng.Next(3) == 0 ? WallStyle.Logs : WallStyle.Planks,
                SideDoor = rng.Next(4) == 0,
                Yard = rng.Next(3) == 0,
                Torches = rng.Next(2) == 0,
                BedsLeft = rng.Next(2) == 0,
            };
            s.Width = s.Depth == 4 ? rng.Next(4, 7) : rng.Next(2, 6);
            if (s.Roof == RoofStyle.Shed)
            {
                // A long single slope gets too tall.
                s.Depth = 2;
            }
            int slots = s.SideDoor ? s.Depth : s.Width;
            s.DoorSlot = rng.Next(3) == 0 ? rng.Next(slots) : slots / 2;
            // The fire: under a module away from the ends where the beds and chests are, when there is room.
            s.FireSlot = s.Width >= 4 ? rng.Next(1, s.Width - 1) : s.Width / 2;
            // A window in front (not where the door is) and one at the back.
            s.FrontWindow = PickOther(rng, s.Width, s.SideDoor ? -1 : s.DoorSlot);
            s.BackWindow = s.FireSlot;
            return s;
        }

        private static int PickOther(Random rng, int count, int avoid)
        {
            if (count <= 1)
            {
                return avoid == 0 ? -1 : 0;
            }
            int i = rng.Next(count - 1);
            return avoid >= 0 && i >= avoid ? i + 1 : i;
        }

        public static List<PieceSpec> House(HouseStyle st, GroundBelow ground, Random rng)
        {
            var list = new List<PieceSpec>();
            float halfW = st.Width * Module / 2f;
            float halfD = st.Depth * Module / 2f;

            Floor(list, st.Width, st.Depth, ground);
            if (st.Purpose == Purpose.Open)
            {
                Posts(list, st.Width, st.Depth, halfW, halfD);
            }
            else
            {
                Walls(list, st, halfW, halfD);
            }
            if (st.Roof == RoofStyle.Shed)
            {
                ShedRoof(list, st, halfW, halfD);
            }
            else
            {
                GableRoof(list, st, halfW, halfD);
            }
            if (st.Purpose == Purpose.Home)
            {
                Furniture(list, st, halfW, halfD, rng);
            }
            else if (st.Purpose == Purpose.Storage)
            {
                StorageChests(list, st, halfW, halfD);
            }
            if (st.Purpose != Purpose.Open)
            {
                ClearDoorway(list, st, halfW, halfD);
                Steps(list, st, halfW, halfD, ground);
            }
            if (st.Yard)
            {
                Yard(list, st, halfW, halfD, ground);
            }

            list.Sort((a, b) => a.Stage.CompareTo(b.Stage));
            return list;
        }

        /// <summary>A storage house: walls and a door, chests along the inside of the walls, no fire.</summary>
        public static HouseStyle StorageStyle(Random rng)
        {
            HouseStyle s = RandomHouse(rng);
            s.Purpose = Purpose.Storage;
            s.Depth = 2;
            s.Width = rng.Next(3, 5);
            s.Yard = false;
            s.SideDoor = false;
            s.DoorSlot = s.Width / 2;
            // No fire, so no roof vent; one window for light.
            s.FireSlot = -1;
            s.BackWindow = -1;
            s.FrontWindow = PickOther(rng, s.Width, s.DoorSlot);
            return s;
        }

        /// <summary>An open roof on posts: <paramref name="width"/> by <paramref name="depth"/> modules.</summary>
        public static HouseStyle OpenStyle(Random rng, int width, int depth)
        {
            return new HouseStyle
            {
                Purpose = Purpose.Open,
                Width = width,
                Depth = depth,
                Roof = rng.Next(3) == 0 ? RoofStyle.Turf : RoofStyle.Low,
                FireSlot = -1,
            };
        }

        /// <summary>The kitchen: an open roof over a fire, a cooking spit, a table and a chest.</summary>
        public static List<PieceSpec> Kitchen(Random rng, GroundBelow ground)
        {
            HouseStyle st = OpenStyle(rng, 3, 2);
            // The fire is under the open-ended middle; smoke leaves through the open sides.
            List<PieceSpec> list = House(st, ground, rng);
            Add(list, "fire_pit", 0f, 0f, 0f, 0f, Stage.Furniture);
            Add(list, "piece_cookingstation", 0f, 0f, 0f, 0f, Stage.Furniture);
            Add(list, "piece_table", -1.8f, 0f, 1.0f, 0f, Stage.Furniture);
            Add(list, "piece_chest_wood", 2.0f, 0f, 1.2f, 180f, Stage.Furniture);
            return list;
        }

        /// <summary>The workbench under an open roof; it marks the village centre.</summary>
        public static List<PieceSpec> WorkbenchShelter(Random rng, GroundBelow ground)
        {
            HouseStyle st = OpenStyle(rng, 2, 2);
            List<PieceSpec> list = House(st, ground, rng);
            Add(list, "piece_workbench", 0f, 0f, 0f, 0f, Stage.Furniture);
            return list;
        }

        /// <summary>
        /// A watchtower: a 2 by 2 module platform 2 m up on posts, half walls round it, open towards -Z where two
        /// stairs climb up from the ground.
        /// </summary>
        public static List<PieceSpec> Tower(GroundBelow ground)
        {
            var list = new List<PieceSpec>();
            const int size = 2;
            float half = size * Module / 2f;
            const float deck = 2f;
            // Posts from the ground to the deck at every grid point, stacked deeper where the ground drops.
            for (int i = 0; i <= size; i++)
            {
                for (int j = 0; j <= size; j++)
                {
                    float x = Edge(i, size);
                    float z = Edge(j, size);
                    float g = ground(x, z);
                    for (float top = deck; top > g + 0.1f && top > -8f; top -= Module)
                    {
                        Add(list, "wood_pole2", x, top - Module / 2f, z, 0f, Stage.Foundation);
                    }
                }
            }
            for (int i = 0; i < size; i++)
            {
                for (int j = 0; j < size; j++)
                {
                    Add(list, "wood_floor", Cell(i, size), deck, Cell(j, size), 0f, Stage.Foundation);
                }
            }
            // Half walls round the deck, except the module at the front where the stairs arrive.
            for (int i = 0; i < size; i++)
            {
                float c = Cell(i, size);
                if (i != 0)
                {
                    Add(list, "wood_wall_half", c, deck + 0.5f, -half, 0f, Stage.Walls);
                }
                Add(list, "wood_wall_half", c, deck + 0.5f, half, 0f, Stage.Walls);
                Add(list, "wood_wall_half", -half, deck + 0.5f, c, 90f, Stage.Walls);
                Add(list, "wood_wall_half", half, deck + 0.5f, c, 90f, Stage.Walls);
            }
            // Two stairs up to the open front module: yaw 180 climbs towards +Z (measured in game).
            float sx = Cell(0, size);
            for (int k = 0; k < 2; k++)
            {
                float z = -half - (k + 0.5f) * Module;
                float top = deck - k * StairRise;
                Add(list, "wood_stair", sx, top - StairRise, z, 180f, Stage.Walls);
            }
            Add(list, "piece_groundtorch_wood", half - 0.4f, deck, half - 0.4f, 0f, Stage.Furniture);
            list.Sort((a, b) => a.Stage.CompareTo(b.Stage));
            return list;
        }

        /// <summary>Posts at every grid point of the outline, holding up an open roof.</summary>
        private static void Posts(List<PieceSpec> list, int width, int depth, float halfW, float halfD)
        {
            for (int i = 0; i <= width; i++)
            {
                for (int j = 0; j <= depth; j++)
                {
                    if (i == 0 || i == width || j == 0 || j == depth)
                    {
                        Add(list, "wood_pole2", Edge(i, width), Module / 2f, Edge(j, depth), 0f, Stage.Walls);
                    }
                }
            }
        }

        /// <summary>Chests along the back wall and the front wall beside the door, one per module.</summary>
        private static void StorageChests(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            for (int i = 0; i < st.Width; i++)
            {
                float x = Cell(i, st.Width);
                Add(list, "piece_chest_wood", x, 0f, halfD - 0.8f, 180f, Stage.Furniture);
                if (i != st.DoorSlot)
                {
                    Add(list, "piece_chest_wood", x, 0f, -halfD + 0.8f, 0f, Stage.Furniture);
                }
            }
        }

        /// <summary>Floor tiles, with poles stacked under any grid corner above the ground.</summary>
        private static void Floor(List<PieceSpec> list, int width, int depth, GroundBelow ground)
        {
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < depth; j++)
                {
                    Add(list, "wood_floor", Cell(i, width), 0f, Cell(j, depth), 0f, Stage.Foundation);
                }
            }
            for (int i = 0; i <= width; i++)
            {
                for (int j = 0; j <= depth; j++)
                {
                    float x = Edge(i, width);
                    float z = Edge(j, depth);
                    float drop = -ground(x, z);
                    for (float top = 0f; drop > 0.3f && top > -drop - 0.1f && top > -8f; top -= Module)
                    {
                        Add(list, "wood_pole2", x, top - Module / 2f, z, 0f, Stage.Foundation);
                    }
                }
            }
        }

        private static void Walls(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            for (int i = 0; i < st.Width; i++)
            {
                float x = Cell(i, st.Width);
                WallSegment(list, st, x, -halfD, 0f, !st.SideDoor && i == st.DoorSlot, i == st.FrontWindow);
                WallSegment(list, st, x, halfD, 0f, false, i == st.BackWindow);
            }
            for (int j = 0; j < st.Depth; j++)
            {
                float z = Cell(j, st.Depth);
                WallSegment(list, st, -halfW, z, 90f, st.SideDoor && j == st.DoorSlot, false);
                WallSegment(list, st, halfW, z, 90f, false, false);
            }
            string post = st.Walls == WallStyle.Logs ? "wood_pole_log" : "wood_pole2";
            foreach (float x in new[] { -halfW, halfW })
            {
                foreach (float z in new[] { -halfD, halfD })
                {
                    Add(list, post, x, Module / 2f, z, 0f, Stage.Walls);
                }
            }
        }

        /// <summary>
        /// One module of wall standing on the floor; or a door; or a window, which is the lower half of a wall with
        /// the upper metre left open (glass windows need bronze nails).
        /// </summary>
        private static void WallSegment(List<PieceSpec> list, HouseStyle st, float x, float z, float yaw, bool door, bool window)
        {
            if (door)
            {
                Add(list, "wood_door", x, Module / 2f, z, yaw, Stage.Walls);
                return;
            }
            if (window)
            {
                if (st.Walls == WallStyle.Logs)
                {
                    Add(list, "wood_wall_log", x, 0.25f, z, yaw, Stage.Walls);
                    Add(list, "wood_wall_log", x, 0.75f, z, yaw, Stage.Walls);
                }
                else
                {
                    Add(list, "wood_wall_half", x, 0.5f, z, yaw, Stage.Walls);
                }
                return;
            }
            if (st.Walls == WallStyle.Logs)
            {
                // Four logs per 2 m of wall.
                for (int k = 0; k < 4; k++)
                {
                    Add(list, "wood_wall_log", x, 0.25f + k * 0.5f, z, yaw, Stage.Walls);
                }
                return;
            }
            Add(list, "woodwall", x, Module / 2f, z, yaw, Stage.Walls);
        }

        /// <summary>
        /// Two slopes meeting at a ridge along X. Each side has Depth/2 modules of slope; the gable ends are filled
        /// with triangles over stacked fillers. Longhouses get poles under the ridge.
        /// </summary>
        private static void GableRoof(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            RoofPieces p = PiecesFor(st.Roof);
            int n = st.Depth / 2;
            float ridge = Eave + n * p.Rise;
            for (int i = 0; i < st.Width; i++)
            {
                float x = Cell(i, st.Width);
                for (int k = 0; k < n; k++)
                {
                    // Module k counted from the eave; its centre is k+0.5 modules in from the wall.
                    float zIn = halfD - (k + 0.5f) * Module;
                    float y = Eave + k * p.Rise + p.SlopePivot;
                    // Front slope rises towards +Z (the ridge): yaw 180. Back slope rises towards -Z: yaw 0.
                    Add(list, p.Slope, x, y, -zIn, 180f, Stage.Roof);
                    // Smoke vent: the top of the back slope over the fire stays open.
                    if (!(i == st.FireSlot && k == n - 1))
                    {
                        Add(list, p.Slope, x, y, zIn, 0f, Stage.Roof);
                    }
                }
                if (i != st.FireSlot)
                {
                    Add(list, p.Ridge, x, ridge - p.RidgeDrop, 0f, 0f, Stage.Roof);
                }
            }
            foreach (float x in new[] { -halfW, halfW })
            {
                for (int k = 0; k < n; k++)
                {
                    float zIn = halfD - (k + 0.5f) * Module;
                    float baseY = Eave + k * p.Rise;
                    // Under the triangle of module k: k fillers, each one module of rise.
                    for (int f = 0; f < k; f++)
                    {
                        AddFiller(list, p, x, Eave + f * p.Rise, -zIn);
                        AddFiller(list, p, x, Eave + f * p.Rise, zIn);
                    }
                    // Triangle tall towards the ridge: front half tall at +Z (yaw 270), back half tall at -Z (yaw 90).
                    Add(list, p.Gable, x, baseY, -zIn, 270f, Stage.Roof);
                    Add(list, p.Gable, x, baseY, zIn, 90f, Stage.Roof);
                }
            }
            if (st.Depth >= 4)
            {
                // Longhouse: posts from the floor to the ridge along the middle, at every second module.
                for (int i = 1; i < st.Width; i += 2)
                {
                    float x = Edge(i, st.Width);
                    for (float y = Module / 2f; y < ridge; y += Module)
                    {
                        Add(list, "wood_pole2", x, y, 0f, 0f, Stage.Walls);
                    }
                }
            }
        }

        /// <summary>
        /// One slope from a back wall raised by a filler row down to the front wall, with stepped triangles at the
        /// ends.
        /// </summary>
        private static void ShedRoof(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            RoofPieces p = PiecesFor(RoofStyle.Low);
            int n = st.Depth;
            for (int i = 0; i < st.Width; i++)
            {
                float x = Cell(i, st.Width);
                for (int k = 0; k < n; k++)
                {
                    // From the front wall (k = 0) rising to the back.
                    float z = -halfD + (k + 0.5f) * Module;
                    // Smoke vent: the highest slope piece over the fire stays open.
                    if (i == st.FireSlot && k == n - 1)
                    {
                        continue;
                    }
                    Add(list, p.Slope, x, Eave + k * p.Rise + p.SlopePivot, z, 180f, Stage.Roof);
                }
                // Back wall raised to meet the top of the slope.
                for (int f = 0; f < n; f++)
                {
                    AddFiller(list, p, x, Eave + f * p.Rise, halfD, 0f);
                }
            }
            foreach (float x in new[] { -halfW, halfW })
            {
                for (int k = 0; k < n; k++)
                {
                    float z = -halfD + (k + 0.5f) * Module;
                    for (int f = 0; f < k; f++)
                    {
                        AddFiller(list, p, x, Eave + f * p.Rise, z);
                    }
                    Add(list, p.Gable, x, Eave + k * p.Rise, z, 270f, Stage.Roof);
                }
            }
        }

        /// <summary>A filler one module wide and one rise high whose bottom is at <paramref name="bottom"/>.</summary>
        private static void AddFiller(List<PieceSpec> list, RoofPieces p, float x, float bottom, float z, float yaw = 90f)
        {
            Add(list, p.Filler, x, bottom + p.Rise / 2f, z, yaw, Stage.Roof);
        }

        /// <summary>Beds along the back wall from one end, chests at the other, a fire in the middle, a table in big houses.</summary>
        private static void Furniture(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, Random rng)
        {
            int beds = Math.Max(1, st.Width * st.Depth / 6);
            int chests = Math.Max(1, st.Width / 3);
            float side = st.BedsLeft ? -1f : 1f;
            float backZ = halfD - 1.1f;
            for (int b = 0; b < beds && b < st.Width - 1; b++)
            {
                float x = side * (halfW - 1.2f - b * Module);
                if (Math.Abs(x - Cell(st.FireSlot, st.Width)) < 1.6f)
                {
                    // Not on top of the fire.
                    continue;
                }
                Add(list, "bed", x, 0f, backZ, 90f, Stage.Furniture);
            }
            for (int c = 0; c < chests; c++)
            {
                float x = -side * (halfW - 1.0f - c * 1.8f);
                Add(list, "piece_chest_wood", x, 0f, halfD - 0.8f, 180f, Stage.Furniture);
            }
            // The fire stays clear of the door's path.
            // Under the roof vent, towards the back where the vent is; in a longhouse, under the ridge.
            float fireZ = st.Depth >= 4 ? halfD - 2.4f : 0.6f;
            Add(list, "fire_pit", Cell(st.FireSlot, st.Width), 0f, fireZ, 0f, Stage.Furniture);
            if (st.Width * st.Depth >= 12)
            {
                float tx = side * -(halfW - 2f);
                Add(list, "piece_table", tx, 0f, -halfD + 1.2f, 0f, Stage.Furniture);
                Add(list, "piece_chair", tx + (rng.Next(2) == 0 ? -0.8f : 0.8f), 0f, -halfD + 2.1f, 180f, Stage.Furniture);
            }
            if (st.Torches)
            {
                float tz = -halfD - 0.6f;
                float tx = st.SideDoor ? -halfW - 0.6f : Cell(st.DoorSlot, st.Width);
                Add(list, "piece_groundtorch_wood", st.SideDoor ? tx : tx - 1.2f, 0f, st.SideDoor ? Cell(st.DoorSlot, st.Depth) - 1.2f : tz, 0f, Stage.Furniture);
                Add(list, "piece_groundtorch_wood", st.SideDoor ? tx : tx + 1.2f, 0f, st.SideDoor ? Cell(st.DoorSlot, st.Depth) + 1.2f : tz, 0f, Stage.Furniture);
            }
        }

        /// <summary>Half sizes (X, Z) of furniture at yaw 0, from the measured prefab sizes plus a little room.</summary>
        private static (float x, float z) HalfSize(string prefab)
        {
            switch (prefab)
            {
                case "bed": return (1.2f, 2.0f);
                case "piece_chest_wood": return (0.9f, 0.6f);
                case "fire_pit": return (0.9f, 0.9f);
                case "piece_table": return (1.6f, 0.8f);
                case "piece_chair": return (0.5f, 0.5f);
                default: return (0.6f, 0.6f);
            }
        }

        private struct Rect
        {
            public float X0, X1, Z0, Z1;
            public bool Overlaps(Rect o) => X0 < o.X1 && o.X0 < X1 && Z0 < o.Z1 && o.Z0 < Z1;
        }

        private static Rect RectOf(PieceSpec p)
        {
            (float hx, float hz) = HalfSize(p.Prefab);
            if (Math.Abs(Math.Abs(p.Yaw % 180f) - 90f) < 1f)
            {
                (hx, hz) = (hz, hx);
            }
            return new Rect { X0 = p.X - hx, X1 = p.X + hx, Z0 = p.Z - hz, Z1 = p.Z + hz };
        }

        /// <summary>
        /// Keeps the space just inside the door free: furniture in it moves along its wall to a free spot inside the
        /// house, or is left out when there is none.
        /// </summary>
        private static void ClearDoorway(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            const float depth = 1.6f, halfWidth = 1.2f;
            Rect door = st.SideDoor
                ? new Rect { X0 = -halfW, X1 = -halfW + depth, Z0 = Cell(st.DoorSlot, st.Depth) - halfWidth, Z1 = Cell(st.DoorSlot, st.Depth) + halfWidth }
                : new Rect { X0 = Cell(st.DoorSlot, st.Width) - halfWidth, X1 = Cell(st.DoorSlot, st.Width) + halfWidth, Z0 = -halfD, Z1 = -halfD + depth };
            var kept = new List<Rect>();
            for (int i = 0; i < list.Count; i++)
            {
                PieceSpec p = list[i];
                if (p.Stage != Stage.Furniture || !Inside(p, halfW, halfD))
                {
                    continue;
                }
                Rect r = RectOf(p);
                if (!r.Overlaps(door) && !Any(kept, r))
                {
                    kept.Add(r);
                    continue;
                }
                bool moved = false;
                foreach (float shift in new[] { 2f, -2f, 4f, -4f, 6f, -6f })
                {
                    PieceSpec q = p;
                    q.X += shift;
                    Rect qr = RectOf(q);
                    if (qr.X0 >= -halfW + 0.2f && qr.X1 <= halfW - 0.2f && !qr.Overlaps(door) && !Any(kept, qr))
                    {
                        list[i] = q;
                        kept.Add(qr);
                        moved = true;
                        break;
                    }
                }
                if (!moved)
                {
                    list.RemoveAt(i);
                    i--;
                }
            }
        }

        private static bool Inside(PieceSpec p, float halfW, float halfD) => Math.Abs(p.X) < halfW && Math.Abs(p.Z) < halfD;

        private static bool Any(List<Rect> rects, Rect r)
        {
            foreach (Rect o in rects)
            {
                if (o.Overlaps(r))
                {
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Stairs down from the door to the ground when the floor is more than a step above it: one wood_stair per
        /// metre of height, going straight out from the door.
        /// </summary>
        private static void Steps(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, GroundBelow ground)
        {
            // Door position and the outward direction from it.
            float dx = st.SideDoor ? -halfW : Cell(st.DoorSlot, st.Width);
            float dz = st.SideDoor ? Cell(st.DoorSlot, st.Depth) : -halfD;
            float ox = st.SideDoor ? -1f : 0f;
            float oz = st.SideDoor ? 0f : -1f;
            // Rises towards the house. Measured in game (na_village preview stairs): a wood_stair at yaw 0 climbs
            // towards -Z, so yaw 180 climbs towards +Z (front door) and yaw 270 towards +X (side door).
            float yaw = st.SideDoor ? 270f : 180f;
            for (int k = 0; k < 4; k++)
            {
                // Centre of the stair k modules out from the wall.
                float cx = dx + ox * (k + 0.5f) * Module;
                float cz = dz + oz * (k + 0.5f) * Module;
                float top = -k * StairRise;
                float below = top - ground(cx, cz);
                if (below < 0.25f)
                {
                    break;
                }
                Add(list, "wood_stair", cx, top - StairRise, cz, yaw, Stage.Furniture);
            }
        }

        /// <summary>Height one wood_stair climbs; its pivot is at its bottom.</summary>
        private const float StairRise = 1f;

        /// <summary>A fenced yard in front of the house, open where the door is.</summary>
        private static void Yard(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, GroundBelow ground)
        {
            const int depth = 2;
            float front = -halfD - depth * Module;
            for (int i = 0; i < st.Width; i++)
            {
                if (!st.SideDoor && i == st.DoorSlot)
                {
                    continue;
                }
                float x = Cell(i, st.Width);
                Add(list, "wood_fence", x, ground(x, front), front, 0f, Stage.Furniture);
            }
            for (int j = 0; j < depth; j++)
            {
                float z = -halfD - (j + 0.5f) * Module;
                Add(list, "wood_fence", -halfW, ground(-halfW, z), z, 90f, Stage.Furniture);
                Add(list, "wood_fence", halfW, ground(halfW, z), z, 90f, Stage.Furniture);
            }
        }

        /// <summary>Centre of cell <paramref name="i"/> of <paramref name="count"/>, along an axis centred on 0.</summary>
        private static float Cell(int i, int count) => (i + 0.5f) * Module - count * Module / 2f;

        /// <summary>Grid line <paramref name="i"/> (0..count), along an axis centred on 0.</summary>
        private static float Edge(int i, int count) => i * Module - count * Module / 2f;

        private static void Add(List<PieceSpec> list, string prefab, float x, float y, float z, float yaw, Stage stage)
        {
            list.Add(new PieceSpec { Prefab = prefab, X = x, Y = y, Z = z, Yaw = yaw, Stage = stage });
        }
    }
}
