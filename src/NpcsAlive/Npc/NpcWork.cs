using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// NPC-only speed-up for testing (na_speed): NPC work timers (hits, hammering, levelling, decisions) run
    /// <see cref="Multiplier"/> times faster and NPCs move faster, up to MaxMoveMultiplier. Nothing else in the
    /// world changes: the day, creatures and players keep normal speed. Not saved.
    /// </summary>
    internal static class NpcWork
    {
        public static float Multiplier { get; private set; } = 1f;

        public static float Move => Mathf.Min(Multiplier, Mathf.Max(1f, Config.MaxMoveMultiplier.Value));

        public static float Set(float x)
        {
            Multiplier = Mathf.Clamp(x, 0.1f, Mathf.Max(1f, Config.MaxWorkMultiplier.Value));
            return Multiplier;
        }

        private static Character s_base;

        /// <summary>Sets the body's speeds to the body prefab's, times the move multiplier.</summary>
        public static void ApplySpeed(Character c)
        {
            if (c == null)
            {
                return;
            }
            if (s_base == null)
            {
                GameObject prefab = ZNetScene.instance != null ? ZNetScene.instance.GetPrefab(Config.BodyPrefab.Value) : null;
                s_base = prefab != null ? prefab.GetComponent<Character>() : null;
                if (s_base == null)
                {
                    return;
                }
            }
            float m = Move;
            c.m_walkSpeed = s_base.m_walkSpeed * m;
            c.m_runSpeed = s_base.m_runSpeed * m;
            c.m_speed = s_base.m_speed * m;
            c.m_turnSpeed = s_base.m_turnSpeed * m;
            c.m_runTurnSpeed = s_base.m_runTurnSpeed * m;
        }
    }
}
