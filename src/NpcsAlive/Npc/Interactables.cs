using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Loaded pieces NPCs can use: doors, fires, cooking stations, beds and chairs. Rebuilt every few seconds from
    /// vanilla's list of building pieces, so it costs nothing per NPC.
    /// </summary>
    internal static class Interactables
    {
        private const float RefreshSeconds = 3f;
        private static float s_next;

        public static readonly List<Door> Doors = new List<Door>();
        public static readonly List<Fireplace> Fires = new List<Fireplace>();
        public static readonly List<CookingStation> Cooking = new List<CookingStation>();
        public static readonly List<Bed> Beds = new List<Bed>();
        public static readonly List<Chair> Chairs = new List<Chair>();

        public static void RefreshIfDue()
        {
            if (Time.time < s_next)
            {
                return;
            }
            s_next = Time.time + RefreshSeconds;
            Doors.Clear();
            Fires.Clear();
            Cooking.Clear();
            Beds.Clear();
            Chairs.Clear();
            foreach (WearNTear w in WearNTear.s_allInstances)
            {
                if (w == null)
                {
                    continue;
                }
                GameObject go = w.gameObject;
                if (go.TryGetComponent(out Door d))
                {
                    Doors.Add(d);
                }
                else if (go.TryGetComponent(out Bed b))
                {
                    Beds.Add(b);
                }
                else if (go.TryGetComponent(out CookingStation c))
                {
                    Cooking.Add(c);
                }
                else if (go.TryGetComponent(out Fireplace f))
                {
                    Fires.Add(f);
                }
                else
                {
                    Chair ch = go.GetComponentInChildren<Chair>();
                    if (ch != null)
                    {
                        Chairs.Add(ch);
                    }
                }
            }
        }

        public static bool Valid(Component c)
        {
            if (c == null)
            {
                return false;
            }
            ZNetView nview = c.GetComponentInParent<ZNetView>();
            return nview != null && nview.IsValid();
        }

        /// <summary>
        /// A door the straight way from <paramref name="from"/> to <paramref name="to"/> goes through: the two points are
        /// on different sides of it and the way passes within 2 m of it. The nearest such door within 12 m, or null.
        /// </summary>
        public static Door DoorBetween(Vector3 from, Vector3 to, out float side)
        {
            RefreshIfDue();
            Door best = null;
            float bestD = 12f * 12f;
            side = 0f;
            foreach (Door d in Doors)
            {
                if (!Valid(d) || d.m_keyItem != null)
                {
                    continue;
                }
                Vector3 p = d.transform.position;
                float dsq = WorldScan.FlatSqr(p, from);
                if (dsq > bestD)
                {
                    continue;
                }
                Vector3 n = d.transform.forward;
                n.y = 0f;
                n.Normalize();
                float a = Vector3.Dot(from - p, n), b = Vector3.Dot(to - p, n);
                if (a * b >= 0f || Mathf.Abs(Vector3.Dot(from - p, n)) < 0.2f)
                {
                    continue;
                }
                if (FlatDistanceToSegment(p, from, to) > 2f)
                {
                    continue;
                }
                bestD = dsq;
                best = d;
                side = Mathf.Sign(a);
            }
            return best;
        }

        /// <summary>
        /// When there is no path: the target (or the NPC) is likely inside a closed building. The door nearest the
        /// target within 8 m, to enter from the side away from the target; else the door nearest the NPC within 8 m,
        /// to leave from its side. <paramref name="side"/> is the side to walk up to, along the door's forward.
        /// </summary>
        public static Door DoorInto(Vector3 from, Vector3 to, out float side)
        {
            RefreshIfDue();
            side = 0f;
            Door d = Indoors(to) ? Nearest(to, 8f) : null;
            if (d != null)
            {
                side = -Mathf.Sign(Vector3.Dot(to - d.transform.position, Flat(d.transform.forward)));
                return d;
            }
            d = Indoors(from) ? Nearest(from, 8f) : null;
            if (d != null)
            {
                side = Mathf.Sign(Vector3.Dot(from - d.transform.position, Flat(d.transform.forward)));
            }
            return d;
        }

        /// <summary>
        /// After a path failure outdoors, such as at a closed palisade gate: the nearest door within 60 m of
        /// <paramref name="from"/> whose plane separates it from <paramref name="to"/>.
        /// </summary>
        public static Door GateBetween(Vector3 from, Vector3 to, out float side)
        {
            RefreshIfDue();
            side = 0f;
            Door best = null;
            float bestD = 60f * 60f;
            foreach (Door d in Doors)
            {
                if (!Valid(d) || d.m_keyItem != null)
                {
                    continue;
                }
                Vector3 p = d.transform.position;
                Vector3 n = Flat(d.transform.forward);
                float a = Vector3.Dot(from - p, n), b = Vector3.Dot(to - p, n);
                float dsq = WorldScan.FlatSqr(p, from);
                if (a * b < 0f && dsq < bestD && !Indoors(p + n * Mathf.Sign(a) * 1.5f))
                {
                    bestD = dsq;
                    best = d;
                    side = Mathf.Sign(a);
                }
            }
            return best;
        }

        private static int s_pieceMask;

        private static readonly Vector3[] s_sides = { Vector3.forward, Vector3.back, Vector3.left, Vector3.right };

        /// <summary>
        /// Inside a building: a piece within 8 m straight above, and walls within 10 m on at least three of the four
        /// sides. An open shelter (a roof on posts) does not count, as it needs no door.
        /// </summary>
        public static bool Indoors(Vector3 p)
        {
            if (s_pieceMask == 0)
            {
                s_pieceMask = LayerMask.GetMask("piece");
            }
            Vector3 o = p + Vector3.up * 1f;
            if (!Physics.Raycast(o, Vector3.up, 8f, s_pieceMask))
            {
                return false;
            }
            int walls = 0;
            foreach (Vector3 d in s_sides)
            {
                if (Physics.Raycast(o, d, 10f, s_pieceMask))
                {
                    walls++;
                }
            }
            return walls >= 3;
        }

        private static Door Nearest(Vector3 p, float r)
        {
            Door best = null;
            float bestD = r * r;
            foreach (Door d in Doors)
            {
                if (!Valid(d) || d.m_keyItem != null)
                {
                    continue;
                }
                float dsq = WorldScan.FlatSqr(d.transform.position, p);
                if (dsq < bestD && Mathf.Abs(d.transform.position.y - p.y) < 4f)
                {
                    bestD = dsq;
                    best = d;
                }
            }
            return best;
        }

        private static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.normalized;
        }

        public static bool IsOpen(Door d) => d.m_nview.GetZDO().GetInt(ZDOVars.s_state) != 0;

        /// <summary>Opens or closes a door as a player standing at <paramref name="user"/> would.</summary>
        public static void Use(Door d, Vector3 user)
        {
            Vector3 dir = (user - d.transform.position).normalized;
            d.m_nview.InvokeRPC("UseDoor", Vector3.Dot(d.transform.forward, dir) < 0f);
        }

        private static float FlatDistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            var p2 = new Vector2(p.x, p.z);
            var a2 = new Vector2(a.x, a.z);
            var b2 = new Vector2(b.x, b.z);
            Vector2 ab = b2 - a2;
            float t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p2 - a2, ab) / ab.sqrMagnitude) : 0f;
            return Vector2.Distance(p2, a2 + t * ab);
        }

        /// <summary>Someone (player or NPC) stands within <paramref name="r"/> of the point.</summary>
        public static bool Occupied(Vector3 p, float r, Character except = null)
        {
            foreach (Character c in Character.GetAllCharacters())
            {
                if (c != null && c != except && WorldScan.FlatSqr(c.transform.position, p) < r * r && Mathf.Abs(c.transform.position.y - p.y) < 2f)
                {
                    return true;
                }
            }
            return false;
        }
    
        /// <summary>For logs: " (indoors, 3.1 m above ground)", or "" on open ground.</summary>
        public static string Where(Vector3 p)
        {
            float above = p.y - ZoneSystem.instance.GetGroundHeight(p);
            var parts = new System.Collections.Generic.List<string>();
            if (Indoors(p))
            {
                parts.Add("indoors");
            }
            if (above > 0.7f)
            {
                parts.Add($"{above:0.0} m above ground");
            }
            return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
        }
    }
}
