using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Levels ground on the server with the vanilla hoe's "level ground" operation: the same terrain change a
    /// player makes, saved in the world by the zone's terrain, so it needs nothing of its own to persist.
    /// </summary>
    internal static class Terrain
    {
        private static GameObject s_level;
        private static bool s_looked;

        /// <summary>The hoe's level-ground piece: a TerrainOp that smooths to its height and paints dirt. Null if none.</summary>
        public static GameObject LevelPrefab
        {
            get
            {
                if (s_looked)
                {
                    return s_level;
                }
                s_looked = true;
                GameObject hoe = ObjectDB.instance != null ? ObjectDB.instance.GetItemPrefab(Config.LevelToolPrefab.Value) : null;
                PieceTable table = hoe != null ? hoe.GetComponent<ItemDrop>().m_itemData.m_shared.m_buildPieces : null;
                if (table != null)
                {
                    foreach (GameObject p in table.m_pieces)
                    {
                        // Vanilla's "level ground" (mud_road_v2) smooths towards its own height: up to 1 m per spot.
                        if (p != null && p.TryGetComponent(out TerrainOp op) && op.m_settings.m_smooth && !op.m_settings.m_raise
                            && op.m_settings.m_paintType == TerrainModifier.PaintType.Dirt)
                        {
                            s_level = p;
                            break;
                        }
                    }
                }
                Jotunn.Logger.LogInfo(s_level != null
                    ? $"[village] levelling with {Config.LevelToolPrefab.Value} piece {s_level.name}, radius {s_level.GetComponent<TerrainOp>().m_settings.m_smoothRadius}"
                    : $"[village] no level-ground piece found on '{Config.LevelToolPrefab.Value}'; buildings go on posts");
                return s_level;
            }
        }

        /// <summary>Levels the ground around <paramref name="point"/> to its height. False if it cannot.</summary>
        public static bool Level(Vector3 point)
        {
            GameObject prefab = LevelPrefab;
            if (prefab == null)
            {
                return false;
            }
            // TerrainOp applies itself to the loaded heightmaps in Awake and destroys itself.
            Object.Instantiate(prefab, point, Quaternion.identity);
            return true;
        }
    }
}
