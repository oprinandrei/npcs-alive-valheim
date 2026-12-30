using System.Collections.Generic;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// The standing trees (TreeBase) and fallen logs (TreeLog) the server has loaded, refreshed every few
    /// seconds from ZNetScene's instances, so NPCs do not each scan the scene.
    /// </summary>
    internal static class Trees
    {
        private const float RefreshSeconds = 5f;

        internal struct Entry
        {
            public MonoBehaviour Component;
            public int MinToolTier;
            public bool IsLog;
        }

        private static readonly List<Entry> s_entries = new List<Entry>();
        private static float s_nextRefresh;

        public static int Count => s_entries.Count;

        public static void RefreshIfDue()
        {
            if (Time.time < s_nextRefresh || ZNetScene.instance == null)
            {
                return;
            }
            s_nextRefresh = Time.time + RefreshSeconds;
            s_entries.Clear();
            foreach (ZNetView view in ZNetScene.instance.m_instances.Values)
            {
                if (view == null)
                {
                    continue;
                }
                TreeBase tree = view.GetComponent<TreeBase>();
                if (tree != null)
                {
                    s_entries.Add(new Entry { Component = tree, MinToolTier = tree.m_minToolTier, IsLog = false });
                    continue;
                }
                TreeLog log = view.GetComponent<TreeLog>();
                if (log != null)
                {
                    s_entries.Add(new Entry { Component = log, MinToolTier = log.m_minToolTier, IsLog = true });
                }
            }
        }

        /// <summary>
        /// The closest tree or log within <paramref name="radius"/> that a tool of <paramref name="toolTier"/> can cut,
        /// skipping those in <paramref name="skip"/> (by instance id).
        /// </summary>
        public static bool FindClosest(Vector3 from, float radius, int toolTier, Dictionary<int, float> skip, out Entry found, bool logsOnly = false)
        {
            found = default;
            float best = radius * radius;
            bool any = false;
            foreach (Entry e in s_entries)
            {
                if (e.Component == null || (logsOnly && !e.IsLog) || (e.MinToolTier > toolTier && e.MinToolTier > 0))
                {
                    continue;
                }
                if (skip.TryGetValue(e.Component.GetInstanceID(), out float until) && Time.time < until)
                {
                    continue;
                }
                float d = (e.Component.transform.position - from).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    found = e;
                    any = true;
                }
            }
            return any;
        }
    }
}
