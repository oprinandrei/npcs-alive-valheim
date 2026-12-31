using System;
using System.Collections.Generic;

namespace NpcsAlive.Village
{
    /// <summary>Build order: each stage rests on the ones before it, so every piece is supported when placed.</summary>
    internal enum Stage
    {
        Foundation = 0,
        Walls = 1,
        /// <summary>The upper floor of a two-storey house, on the ground-floor walls.</summary>
        UpperFloor = 2,
        UpperWalls = 3,
        Roof = 4,
        Furniture = 5,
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

    internal enum HouseShape
    {
        /// <summary>A rectangle of Width by Depth modules, one or two storeys.</summary>
        Rect,
        /// <summary>A two-storey main house with a one-storey kitchen wing behind one end, under a shed roof.</summary>
        L,
        /// <summary>A round hut: twelve plank walls on a circle, a cone of 45° roof planks open at the top for the smoke.</summary>
        Round,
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
        public HouseShape Shape = HouseShape.Rect;
        /// <summary>1 or 2; two storeys need Depth 4 and Width 3 or more, for the stairs.</summary>
        public int Floors = 1;
        /// <summary>L shape: the wing's modules along X, and whether it is at the -X end.</summary>
        public int WingWidth = 2;
        public bool WingLeft;

        /// <summary>Modules the whole footprint covers along Z (the L's wing adds 2).</summary>
        public int TotalDepth => Shape == HouseShape.L ? Depth + 2 : Shape == HouseShape.Round ? 4 : Depth + (Yard ? 2 : 0);
        public int TotalWidth => Shape == HouseShape.Round ? 4 : Width;

        public override string ToString() =>
            Shape == HouseShape.Round ? $"{Purpose} round hut" :
            $"{Purpose} {(Shape == HouseShape.L ? $"L {Width}x{Depth}+wing {WingWidth}x2 {(WingLeft ? "left" : "right")}, " : "")}{Floors} floor{(Floors > 1 ? "s" : "")} {Width}x{Depth} {Roof} roof, {Walls}, door {(SideDoor ? "side" : "front")} {DoorSlot}, fire {FireSlot}, windows {FrontWindow}/{BackWindow}{(Yard ? ", yard" : "")}{(Torches ? ", torches" : "")}";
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

        /// <summary>Wall height of one storey.</summary>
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

        /// <summary>
        /// A bigger house that later replaces a first one on the same plot: two storeys, or an L with a kitchen wing.
        /// </summary>
        public static HouseStyle RandomUpgrade(Random rng)
        {
            HouseStyle s = RandomHouse(rng);
            s.Shape = rng.Next(2) == 0 ? HouseShape.L : HouseShape.Rect;
            s.Floors = 2;
            s.Depth = 4;
            s.Width = rng.Next(3, 6);
            if (s.Roof == RoofStyle.Shed)
            {
                s.Roof = RoofStyle.Steep;
            }
            s.Yard = false;
            s.SideDoor = false;
            // The stairs run up the -X end; the door is not in that module.
            s.DoorSlot = 1 + rng.Next(s.Width - 1);
            s.FireSlot = -1;
            s.FrontWindow = PickOther(rng, s.Width, s.DoorSlot);
            s.BackWindow = rng.Next(s.Width);
            s.WingWidth = Math.Min(s.Width - 1, rng.Next(2, 4));
            s.WingLeft = rng.Next(2) == 0;
            return s;
        }

        /// <summary>A first house: mostly rectangles, some round huts.</summary>
        public static HouseStyle RandomFirstHouse(Random rng)
        {
            HouseStyle s = RandomHouse(rng);
            if (rng.Next(5) == 0)
            {
                s.Shape = HouseShape.Round;
                s.Yard = false;
            }
            return s;
        }

        /// <summary>
        /// Upper storey of a two-storey house: floor tiles on the ground-floor walls (open over the stairs, which run
        /// up the -X end from the front), a second row of walls with windows, and the stairs.
        /// </summary>
        private static void UpperStorey(List<PieceSpec> list, HouseStyle st, float halfW, float halfD)
        {
            for (int i = 0; i < st.Width; i++)
            {
                for (int j = 0; j < st.Depth; j++)
                {
                    if (i == 0 && (j == 1 || j == 2))
                    {
                        // Stairwell.
                        continue;
                    }
                    Add(list, "wood_floor", Cell(i, st.Width), Eave, Cell(j, st.Depth), 0f, Stage.UpperFloor);
                }
            }
            for (int i = 0; i < st.Width; i++)
            {
                float x = Cell(i, st.Width);
                UpperWall(list, st, x, -halfD, 0f, i % 2 == 1);
                UpperWall(list, st, x, halfD, 0f, i == st.BackWindow);
            }
            for (int j = 0; j < st.Depth; j++)
            {
                float z = Cell(j, st.Depth);
                UpperWall(list, st, -halfW, z, 90f, false);
                UpperWall(list, st, halfW, z, 90f, j == 1);
            }
            string post = st.Walls == WallStyle.Logs ? "wood_pole_log" : "wood_pole2";
            foreach (float x in new[] { -halfW, halfW })
            {
                foreach (float z in new[] { -halfD, halfD })
                {
                    Add(list, post, x, Eave + Module / 2f, z, 0f, Stage.UpperWalls);
                }
            }
            // Two stairs up the -X end: yaw 180 climbs towards +Z, from the second module to the landing at the back.
            float sx = Cell(0, st.Width);
            for (int k = 0; k < 2; k++)
            {
                Add(list, "wood_stair", sx, k * StairRise, Cell(1 + k, st.Depth), 180f, Stage.Walls);
            }
        }

        private static void UpperWall(List<PieceSpec> list, HouseStyle st, float x, float z, float yaw, bool window)
        {
            int before = list.Count;
            WallSegment(list, st, x, z, yaw, false, window);
            for (int i = before; i < list.Count; i++)
            {
                PieceSpec p = list[i];
                p.Y += Eave;
                p.Stage = Stage.UpperWalls;
                list[i] = p;
            }
        }

        /// <summary>
        /// Two storeys: a table, chairs and chests downstairs, beds upstairs along the back; a fire upstairs would
        /// need a vent through the roof, so the fire is downstairs at the front, under a window.
        /// </summary>
        private static void TwoStoreyFurniture(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, Random rng)
        {
            // Upstairs: beds along the back and front walls from the +X end, clear of the stairs and landing
            // in the -X module.
            for (int b = 0; halfW - 1.2f - b * Module - 2.0f >= -halfW + Module; b++)
            {
                float x = halfW - 1.2f - b * Module;
                Add(list, "bed", x, Eave, halfD - 1.1f, 90f, Stage.Furniture);
                Add(list, "bed", x, Eave, -halfD + 1.1f, 270f, Stage.Furniture);
            }
            // Downstairs, away from the stairs at the -X end.
            Add(list, "piece_table", halfW - 2.4f, 0f, 0.4f, 90f, Stage.Furniture);
            Add(list, "piece_chair", halfW - 1.0f, 0f, 0.4f, 270f, Stage.Furniture);
            Add(list, "piece_chest_wood", halfW - 0.8f, 0f, halfD - 1.0f, 270f, Stage.Furniture);
            Add(list, "piece_chest_wood", Cell(1, st.Width), 0f, halfD - 0.8f, 180f, Stage.Furniture);
            if (st.Torches)
            {
                float tx = Cell(st.DoorSlot, st.Width);
                Add(list, "piece_groundtorch_wood", tx - 1.2f, 0f, -halfD - 0.6f, 0f, Stage.Furniture);
                Add(list, "piece_groundtorch_wood", tx + 1.2f, 0f, -halfD - 0.6f, 0f, Stage.Furniture);
            }
        }

        /// <summary>
        /// An L: a two-storey main house at the front and a one-storey kitchen wing behind one end, its shed roof
        /// leaning on the main house's back wall. The wing opens into the house through a door in that wall. The
        /// origin is the centre of the whole footprint.
        /// </summary>
        private static List<PieceSpec> LHouse(HouseStyle st, GroundBelow ground, Random rng)
        {
            const int wingDepth = 2;
            float total = (st.Depth + wingDepth) * Module;
            float mainZ = -total / 2f + st.Depth * Module / 2f;
            var main = new HouseStyle
            {
                Width = st.Width, Depth = st.Depth, Roof = st.Roof, Walls = st.Walls, DoorSlot = st.DoorSlot,
                Torches = st.Torches, FireSlot = -1, FrontWindow = st.FrontWindow, BackWindow = -1, Floors = 2,
            };
            var list = new List<PieceSpec>();
            Append(list, House(main, (x, z) => ground(x, z + mainZ), rng), 0f, mainZ, 0f);

            // The wing, built facing away from the house (yaw 180): its back (+Z local) against the main back wall,
            // so the shed roof rises towards the house.
            var wing = new HouseStyle
            {
                Width = st.WingWidth, Depth = wingDepth, Roof = RoofStyle.Shed, Walls = st.Walls, DoorSlot = -1,
                FireSlot = st.WingWidth / 2, FrontWindow = st.WingWidth / 2, BackWindow = -1, Purpose = Purpose.Open,
            };
            float wingX = (st.WingLeft ? -1f : 1f) * (st.Width - st.WingWidth) * Module / 2f;
            float wingZ = mainZ + st.Depth * Module / 2f + wingDepth * Module / 2f;
            float whw = st.WingWidth * Module / 2f, whd = wingDepth * Module / 2f;
            var wl = new List<PieceSpec>();
            Floor(wl, wing.Width, wing.Depth, (x, z) => ground(wingX - x, wingZ - z));
            for (int i = 0; i < wing.Width; i++)
            {
                WallSegment(wl, wing, Cell(i, wing.Width), -whd, 0f, false, i == wing.FrontWindow);
            }
            for (int j = 0; j < wing.Depth; j++)
            {
                WallSegment(wl, wing, -whw, Cell(j, wing.Depth), 90f, false, false);
                WallSegment(wl, wing, whw, Cell(j, wing.Depth), 90f, false, false);
            }
            ShedRoof(wl, wing, whw, whd, Eave);
            // The house's back wall is the wing's back wall: drop the wing's own pieces on that line.
            wl.RemoveAll(p => Math.Abs(p.Z - whd) < 0.3f && p.Stage != Stage.Foundation && Math.Abs(p.X) < whw - 0.1f);
            Add(wl, "fire_pit", Cell(wing.FireSlot, wing.Width), 0f, 0.4f, 0f, Stage.Furniture);
            Add(wl, "piece_cookingstation", Cell(wing.FireSlot, wing.Width), 0f, 0.4f, 0f, Stage.Furniture);
            Add(wl, "piece_chest_wood", Cell(0, wing.Width), 0f, -whd + 0.8f, 0f, Stage.Furniture);
            Append(list, wl, wingX, wingZ, 180f);

            // A door from the house into the wing: the main back wall's ground-floor module in the middle of the wing.
            float doorX = wingX + (st.WingWidth % 2 == 1 ? 0f : Module / 2f);
            float backZ = mainZ + st.Depth * Module / 2f;
            list.RemoveAll(p => p.Stage == Stage.Walls && Math.Abs(p.Z - backZ) < 0.3f && Math.Abs(p.X - doorX) < 0.3f && p.Y < Eave);
            Add(list, "wood_door", doorX, Module / 2f, backZ, 0f, Stage.Walls);
            // The same piece twice (a floor tile under both, a post on the shared line): keep one.
            Dedupe(list);
            list.Sort((a, b) => a.Stage.CompareTo(b.Stage));
            return list;
        }

        /// <summary>Adds <paramref name="part"/> turned by <paramref name="yaw"/> (0 or 180) and moved to (dx, dz).</summary>
        private static void Append(List<PieceSpec> list, List<PieceSpec> part, float dx, float dz, float yaw)
        {
            bool turn = Math.Abs(yaw - 180f) < 1f;
            foreach (PieceSpec p in part)
            {
                PieceSpec q = p;
                q.X = (turn ? -p.X : p.X) + dx;
                q.Z = (turn ? -p.Z : p.Z) + dz;
                q.Yaw = (p.Yaw + yaw) % 360f;
                list.Add(q);
            }
        }

        private static void Dedupe(List<PieceSpec> list)
        {
            for (int i = 0; i < list.Count; i++)
            {
                for (int j = list.Count - 1; j > i; j--)
                {
                    PieceSpec a = list[i], b = list[j];
                    if (a.Prefab == b.Prefab && Math.Abs(a.X - b.X) < 0.2f && Math.Abs(a.Y - b.Y) < 0.2f && Math.Abs(a.Z - b.Z) < 0.2f)
                    {
                        list.RemoveAt(j);
                    }
                }
            }
        }

        private const int RoundSides = 12;

        /// <summary>
        /// A round hut on levelled ground: twelve plank walls on a circle (one is the door, facing -Z), a cone of
        /// 45° roof planks rising inwards from the wall tops, open at the top over the fire.
        /// </summary>
        private static List<PieceSpec> RoundHut(HouseStyle st, GroundBelow ground)
        {
            var list = new List<PieceSpec>();
            // A 2 m wall is the chord of 1/12 of the circle.
            float radius = Module / 2f / (float)Math.Sin(Math.PI / RoundSides);
            float apothem = radius * (float)Math.Cos(Math.PI / RoundSides);
            string wall = st.Walls == WallStyle.Logs ? "wood_wall_log" : "woodwall";
            for (int i = 0; i < RoundSides; i++)
            {
                // Side 0 is centred on -Z, the front.
                double a = -Math.PI / 2 + i * 2 * Math.PI / RoundSides;
                float x = apothem * (float)Math.Cos(a), z = apothem * (float)Math.Sin(a);
                float yaw = (float)(Math.Atan2(-Math.Cos(a), -Math.Sin(a)) * 180.0 / Math.PI);
                float g = Math.Min(0f, ground(x, z));
                if (i == 0)
                {
                    Add(list, "wood_door", x, g + Module / 2f, z, yaw, Stage.Walls);
                    continue;
                }
                if (wall == "woodwall")
                {
                    Add(list, wall, x, g + Module / 2f, z, yaw, Stage.Walls);
                }
                else
                {
                    for (int k = 0; k < 4; k++)
                    {
                        Add(list, wall, x, g + 0.25f + k * 0.5f, z, yaw, Stage.Walls);
                    }
                }
                // Posts at the corners, so each wall rests on its neighbours too.
                double c = a - Math.PI / RoundSides;
                Add(list, "wood_pole2", radius * (float)Math.Cos(c), g + Module / 2f, radius * (float)Math.Sin(c), 0f, Stage.Walls);
            }
            // The cone: one 45° plank per side, from the wall top 2 m inwards, rising 2 m; the middle stays open.
            for (int i = 0; i < RoundSides; i++)
            {
                double a = -Math.PI / 2 + i * 2 * Math.PI / RoundSides;
                float r = apothem - Module / 2f;
                // A roof plank at yaw 0 rises towards -Z; turn it so it rises towards the centre.
                float yaw = (float)(Math.Atan2(Math.Cos(a), Math.Sin(a)) * 180.0 / Math.PI);
                Add(list, "wood_roof_45", r * (float)Math.Cos(a), Eave + 1f, r * (float)Math.Sin(a), yaw, Stage.Roof);
            }
            Add(list, "fire_pit", 0f, 0f, 0f, 0f, Stage.Furniture);
            Add(list, "bed", -2.2f, 0f, 0.2f, 0f, Stage.Furniture);
            Add(list, "bed", 2.2f, 0f, 0.2f, 0f, Stage.Furniture);
            Add(list, "piece_chest_wood", 0f, 0f, apothem - 0.8f, 180f, Stage.Furniture);
            if (st.Torches)
            {
                Add(list, "piece_groundtorch_wood", -1.4f, 0f, -apothem - 0.6f, 0f, Stage.Furniture);
                Add(list, "piece_groundtorch_wood", 1.4f, 0f, -apothem - 0.6f, 0f, Stage.Furniture);
            }
            list.Sort((a, b) => a.Stage.CompareTo(b.Stage));
            return list;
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
            if (st.Shape == HouseShape.Round)
            {
                return RoundHut(st, ground);
            }
            if (st.Shape == HouseShape.L)
            {
                return LHouse(st, ground, rng);
            }
            var list = new List<PieceSpec>();
            float halfW = st.Width * Module / 2f;
            float halfD = st.Depth * Module / 2f;
            bool upper = st.Floors > 1;
            float eave = Eave * st.Floors;

            Floor(list, st.Width, st.Depth, ground);
            if (st.Purpose == Purpose.Open)
            {
                Posts(list, st.Width, st.Depth, halfW, halfD);
            }
            else
            {
                Walls(list, st, halfW, halfD);
            }
            if (upper)
            {
                UpperStorey(list, st, halfW, halfD);
            }
            if (st.Roof == RoofStyle.Shed)
            {
                ShedRoof(list, st, halfW, halfD, eave);
            }
            else
            {
                GableRoof(list, st, halfW, halfD, eave);
            }
            if (upper)
            {
                TwoStoreyFurniture(list, st, halfW, halfD, rng);
            }
            else if (st.Purpose == Purpose.Home)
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
        private static void GableRoof(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, float Eave)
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
        private static void ShedRoof(List<PieceSpec> list, HouseStyle st, float halfW, float halfD, float Eave)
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
