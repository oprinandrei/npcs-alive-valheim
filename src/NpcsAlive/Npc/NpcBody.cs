using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// What the NPC logic needs from the in-game body. Milestone 0 uses a vanilla skeleton; later phases swap in
    /// a human-looking body by adding another implementation, without touching the logic.
    /// </summary>
    internal interface INpcBody
    {
        bool IsValid { get; }
        ZDO Zdo { get; }
        Vector3 Position { get; }

        /// <summary>Steps towards <paramref name="target"/>; call every fixed update. Returns true when there.</summary>
        bool MoveTo(float dt, Vector3 target);

        void Stop();
    }

    /// <summary>Body built on a vanilla creature prefab whose own AI is replaced by ours (see MonsterAIPatch).</summary>
    internal sealed class CreatureBody : INpcBody
    {
        private const float ArriveDistance = 0.75f;

        /// <summary>Times pathfinding found no path and the body walked straight instead.</summary>
        public static long PathFailures;

        private readonly MonsterAI _ai;

        public CreatureBody(MonsterAI ai)
        {
            _ai = ai;
        }

        public bool IsValid => _ai != null && _ai.m_nview != null && _ai.m_nview.IsValid();
        public ZDO Zdo => _ai.m_nview.GetZDO();
        public Vector3 Position => _ai.transform.position;

        public bool MoveTo(float dt, Vector3 target)
        {
            Vector3 delta = target - _ai.transform.position;
            delta.y = 0f;
            if (delta.magnitude < ArriveDistance)
            {
                _ai.StopMoving();
                return true;
            }
            _ai.MoveTo(dt, target, ArriveDistance, false);
            if (!_ai.m_lastFindPathResult)
            {
                // No navmesh path (for example the navmesh is not built on the server): walk straight.
                PathFailures++;
                _ai.MoveTowards(delta.normalized, false);
            }
            return false;
        }

        public void Stop() => _ai.StopMoving();
    }
}
