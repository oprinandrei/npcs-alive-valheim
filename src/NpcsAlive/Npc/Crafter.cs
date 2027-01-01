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
        private ChestJob _chestJob;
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
        public string JobText => _bench != null ? "Bench " + _bench.JobText : _chestJob != null ? _chestJob.JobText : _gatherer.JobText;
        public int CarriedCount => _bench != null ? _bench.CarriedCount : _chestJob != null ? 0 : _gatherer.CarriedCount;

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
            if (_chestJob == null && _bench == null && _gatherer != null && _checkTimer == CheckSeconds && _gatherer.HandsFree())
            {
                // The chests are full: one more chest, or, with no spot left for one, a storage room for the builders.
                ChestJob job = ChestJob.Find(_body, _stockpile);
                if (job != null)
                {
                    _gatherer.Release();
                    _gatherer = null;
                    _chestJob = job;
                    Jotunn.Logger.LogInfo($"[npc {Id} {Name} crafter] the chests are full; {job.Describe()}");
                }
                else
                {
                    Stockpile.CheckSpace(_stockpile);
                }
            }
            if (_chestJob != null)
            {
                if (_chestJob.Tick(dt) != ChestJob.Result.Running)
                {
                    Jotunn.Logger.LogInfo($"[npc {Id} {Name} crafter] {_chestJob.Outcome}");
                    _chestJob = null;
                    // Leftovers are on the ZDO: the gatherer delivers them.
                    _gatherer = new Gatherer(_body, true);
                }
                return;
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
            _chestJob?.Release();
            _gatherer?.Release();
        }
    }
}
