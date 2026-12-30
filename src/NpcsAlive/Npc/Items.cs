using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Loose items on the ground that NPCs collect (Wood by default), refreshed every few seconds from
    /// ZNetScene's instances.
    /// </summary>
    internal static class Items
    {
        private const float RefreshSeconds = 2f;

        private static readonly List<ItemDrop> s_items = new List<ItemDrop>();
        private static readonly HashSet<string> s_wanted = new HashSet<string>();
        private static string s_wantedConfig;
        private static float s_nextRefresh;

        public static int Count => s_items.Count;

        /// <summary>Prefab name of an item, without Unity's "(Clone)".</summary>
        public static string PrefabName(GameObject go)
        {
            string name = go.name;
            int i = name.IndexOf('(');
            return (i > 0 ? name.Substring(0, i) : name).Trim();
        }

        public static void RefreshIfDue()
        {
            if (Time.time < s_nextRefresh || ZNetScene.instance == null)
            {
                return;
            }
            s_nextRefresh = Time.time + RefreshSeconds;
            if (s_wantedConfig != Config.PickupItems.Value)
            {
                s_wantedConfig = Config.PickupItems.Value;
                s_wanted.Clear();
                foreach (string n in s_wantedConfig.Split(','))
                {
                    if (n.Trim().Length > 0)
                    {
                        s_wanted.Add(n.Trim());
                    }
                }
            }
            s_items.Clear();
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null)
                {
                    continue;
                }
                ItemDrop item = view.GetComponent<ItemDrop>();
                if (item != null && s_wanted.Contains(PrefabName(item.gameObject)))
                {
                    s_items.Add(item);
                }
            }
        }

        /// <summary>
        /// The closest wanted item within <paramref name="radius"/> of <paramref name="from"/> that the server owns,
        /// ignoring items within <paramref name="excludeRadius"/> of <paramref name="exclude"/> (the stockpile).
        /// </summary>
        public static ItemDrop FindClosest(Vector3 from, float radius, Vector3 exclude, float excludeRadius)
        {
            ItemDrop best = null;
            float bestD = radius * radius;
            float ex = excludeRadius * excludeRadius;
            foreach (ItemDrop item in s_items)
            {
                if (item == null || item.m_nview == null || !item.m_nview.IsValid() || !item.m_nview.IsOwner())
                {
                    continue;
                }
                Vector3 p = item.transform.position;
                if (FlatSqr(p, exclude) < ex)
                {
                    continue;
                }
                float d = (p - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = item;
                }
            }
            return best;
        }

        private static float FlatSqr(Vector3 a, Vector3 b)
        {
            float x = a.x - b.x;
            float z = a.z - b.z;
            return x * x + z * z;
        }
    }
}
