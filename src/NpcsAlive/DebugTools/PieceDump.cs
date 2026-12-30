using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NpcsAlive.DebugTools
{
    /// <summary>
    /// Debug: logs every buildable piece prefab with its category, size, support material and recipe, once per
    /// server start when DumpPieces is on. Used to pick prefab names and sizes for the building generator.
    /// </summary>
    internal static class PieceDump
    {
        public static void Run()
        {
            int n = 0;
            foreach (GameObject prefab in ZNetScene.instance.m_prefabs)
            {
                if (prefab == null || !prefab.TryGetComponent(out Piece piece))
                {
                    continue;
                }
                n++;
                Bounds b = MeshBounds(prefab);
                var sb = new StringBuilder();
                sb.Append($"[piece] {prefab.name} cat={piece.m_category} size=({b.size.x:0.00},{b.size.y:0.00},{b.size.z:0.00}) ");
                sb.Append($"center=({b.center.x:0.00},{b.center.y:0.00},{b.center.z:0.00}) ");
                if (prefab.TryGetComponent(out WearNTear wnt))
                {
                    sb.Append($"mat={wnt.m_materialType} hp={wnt.m_health:0} supports={wnt.m_supports} ");
                }
                sb.Append($"ground={piece.m_groundPiece}/{piece.m_groundOnly} station={(piece.m_craftingStation != null ? piece.m_craftingStation.name : "-")} cost=");
                foreach (Piece.Requirement r in piece.m_resources)
                {
                    if (r.m_resItem != null)
                    {
                        sb.Append(r.m_resItem.name).Append(':').Append(r.m_amount).Append(' ');
                    }
                }
                sb.Append("comps=");
                foreach (Component c in prefab.GetComponents<Component>())
                {
                    string t = c.GetType().Name;
                    if (t != "Transform" && t != "ZNetView" && t != "Piece" && t != "WearNTear")
                    {
                        sb.Append(t).Append(',');
                    }
                }
                Jotunn.Logger.LogInfo(sb.ToString());
            }
            Jotunn.Logger.LogInfo($"[piece] {n} piece prefabs");
        }

        /// <summary>Local bounds of the prefab's meshes, relative to its root (the placement point).</summary>
        private static Bounds MeshBounds(GameObject prefab)
        {
            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (mf.sharedMesh == null)
                {
                    continue;
                }
                Bounds mb = mf.sharedMesh.bounds;
                Matrix4x4 m = toRoot * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = m.MultiplyPoint3x4(corner);
                    if (!any)
                    {
                        bounds = new Bounds(p, Vector3.zero);
                        any = true;
                    }
                    else
                    {
                        bounds.Encapsulate(p);
                    }
                }
            }
            return bounds;
        }

        [HarmonyPatch(typeof(ZNetScene), "Awake")]
        private static class ZNetSceneAwakePatch
        {
            private static void Postfix()
            {
                if (Config.DumpPieces.Value && ZNet.instance != null && ZNet.instance.IsServer())
                {
                    Run();
                }
            }
        }
    }
}
