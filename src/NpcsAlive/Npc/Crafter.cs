using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Crafter role: makes tools and clothes for the whole village, and keeps some items in stock (CrafterStock). A
    /// gatherer whose gear checks look for the village's orders instead of its own (see <see cref="Crafting.FindOrder"/>),
    /// so it gathers what it lacks in between. While the village has no usable workbench, it builds the planned one.
    /// </summary>
    internal sealed class Crafter : INpcRole
    {
        public const string RoleName = "crafter";
        private const string BenchBuilding = "workbench";
        private const float CheckSeconds = 3f;

        private readonly INpcBody _body;
        private readonly Vector3 _home;
        private readonly Vector3 _stockpile;
        /// <summary>Exactly one of the two runs the body.</summary>
        private Gatherer _gatherer;
        private Builder _bench;
        private bool _wantBench;
        /// <summary>The first check waits until the pieces around a just loaded NPC have loaded too.</summary>
        private float _checkTimer = 10f;

        public Crafter(INpcBody body)
        {
            _body = body;
            Id = body.Zdo.m_uid;
            Name = body.Zdo.GetString(NpcVars.Name, "");
            _home = body.Zdo.GetVec3(NpcVars.Home, body.Position);
            _stockpile = Stockpile.PointFor(_home);
            _gatherer = new Gatherer(body, true);
        }

        public INpcBody Body => _body;
        public ZDOID Id { get; }
        public string Name { get; }
        public string Role => RoleName;
        public string JobText => _bench != null ? "Bench " + _bench.JobText : _gatherer.JobText;
        public int CarriedCount => _bench != null ? _bench.CarriedCount : _gatherer.CarriedCount;

        public void FixedTick(float dt)
        {
            _checkTimer -= dt;
            if (_checkTimer <= 0f)
            {
                _checkTimer = CheckSeconds;
                _wantBench = !Crafting.HasWorkbench(_stockpile) && VillageProgress.For(_home).HasUnbuilt(BenchBuilding);
            }
            if (_bench != null && !_wantBench)
            {
                // What the builder still carries is on the ZDO, so the gatherer delivers it.
                _bench.Release();
                _bench = null;
                _gatherer = new Gatherer(_body, true);
                Jotunn.Logger.LogInfo($"[npc {Id} {Name} crafter] the workbench stands; ready to craft");
            }
            else if (_gatherer != null && _wantBench && _gatherer.HandsFree())
            {
                _gatherer.Release();
                _gatherer = null;
                _bench = new Builder(_body, BenchBuilding);
                Jotunn.Logger.LogInfo($"[npc {Id} {Name} crafter] no usable workbench in the village; building the planned one");
            }
            if (_bench != null)
            {
                _bench.FixedTick(dt);
            }
            else
            {
                _gatherer.FixedTick(dt);
            }
        }

        public void Release()
        {
            _bench?.Release();
            _gatherer?.Release();
        }
    }
}
