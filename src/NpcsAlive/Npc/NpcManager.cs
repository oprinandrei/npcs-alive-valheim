using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using HarmonyLib;
using NpcsAlive.Simulation;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// The one place that runs all NPCs on the server: finds saved NPCs at start, spawns new ones, measures update
    /// time and memory. NPC logic runs from MonsterAI.UpdateAI (see the patch below), timed here.
    /// </summary>
    internal sealed class NpcManager : MonoBehaviour
    {
        public static NpcManager Instance { get; private set; }

        private readonly Dictionary<MonsterAI, INpcRole> _npcs = new Dictionary<MonsterAI, INpcRole>();
        private readonly HashSet<MonsterAI> _notNpcs = new HashSet<MonsterAI>();
        private readonly List<(Vector3 pos, long requester, string role)> _pendingSpawns = new List<(Vector3, long, string)>();
        private readonly List<(ZDOID id, Vector3 pos, long requester)> _pendingMoves = new List<(ZDOID, Vector3, long)>();
        private readonly Stopwatch _sw = new Stopwatch();
        private readonly List<double> _npcMsPerFrame = new List<double>();
        private readonly List<double> _frameMs = new List<double>();
        /// <summary>Names of all saved NPCs, so new ones get a different one.</summary>
        private readonly HashSet<string> _names = new HashSet<string>(System.StringComparer.OrdinalIgnoreCase);
        private readonly System.Random _nameRng = new System.Random();
        private bool _scanned;
        private float _statsTimer;
        private float _pruneTimer;

        public long Hits;
        public long TreesFelled;
        public long LogsCut;
        public long StuckCount;
        public long PiecesBuilt;
        public long PiecesFailed;
        public long MaterialsWaiting;
        public long Repairs;
        public long GroundLevelled;
        public long RoadSteps;
        public long PiecesRemoved;
        public long DoorsOpened;
        public long DoorSqueezes;
        public long ChestsMade;
        public long StorageRoomsAsked;
        public long ChoresDone;
        public long Deaths;
        public long ItemsPicked;
        public long ItemsDelivered;
        public long ImpactsIgnored;
        public long RocksMined;
        public long PickablesTaken;
        public long ItemsInChests;
        public long ChestsPlaced;
        public long ChestsLooted;
        public long GearTaken;
        public long GearCrafted;
        public long GearUpgraded;
        public long MadeForVillage;

        private Dictionary<string, int> _stockTargets;
        private string _stockTargetsConfig;

        /// <summary>How many of a resource a stockpile aims to hold (StockTargets, else DefaultStockTarget).</summary>
        public int StockTarget(string resource)
        {
            if (_stockTargetsConfig != Config.StockTargets.Value)
            {
                _stockTargetsConfig = Config.StockTargets.Value;
                _stockTargets = Brain.GathererBrain.ParseTargets(_stockTargetsConfig);
            }
            int target = _stockTargets.TryGetValue(resource, out int n) ? n : Config.DefaultStockTarget.Value;
            // The village's agreed plan: what is left to build raises the target, so gatherers bring it first.
            return target + Mathf.Min(VillageProgress.RemainingNeed(resource), Config.CarryCapacity.Value * 10);
        }

        public int Count => _npcs.Count;

        private void Awake()
        {
            Instance = this;
        }

        private static bool IsServer => ZNet.instance != null && ZNet.instance.IsServer();

        /// <summary>The NPC behind <paramref name="ai"/>, or null for ordinary creatures and on clients.</summary>
        public INpcRole Get(MonsterAI ai)
        {
            if (_npcs.TryGetValue(ai, out INpcRole v))
            {
                return v;
            }
            if (!IsServer || _notNpcs.Contains(ai) || ai.m_nview == null || !ai.m_nview.IsValid())
            {
                return null;
            }
            if (!ai.m_nview.GetZDO().GetBool(NpcVars.IsNpc))
            {
                _notNpcs.Add(ai);
                return null;
            }
            EnsureName(ai.m_nview.GetZDO());
            var body = new CreatureBody(ai);
            NpcLook.Apply(body);
            // After the clothes: armour the NPC owns goes over them.
            body.Gear.Restore();
            switch (body.Zdo.GetString(NpcVars.Role, Gatherer.RoleName))
            {
                case Builder.RoleName: v = new Builder(body); break;
                case Crafter.RoleName: v = new Crafter(body); break;
                default: v = new Gatherer(body); break;
            }
            // Villagers walk through one another: a crowd at a chest or in a doorway cannot wedge them.
            Collider mine = ai.m_character != null ? ai.m_character.m_collider : null;
            if (mine != null)
            {
                foreach (MonsterAI other in _npcs.Keys)
                {
                    Collider theirs = other != null && other.m_character != null ? other.m_character.m_collider : null;
                    if (theirs != null)
                    {
                        Physics.IgnoreCollision(mine, theirs, true);
                    }
                }
            }
            _npcs.Add(ai, v);
            Jotunn.Logger.LogInfo($"[npc {v.Id} {v.Name}] {v.Role} active at {Anchors.Fmt(ai.transform.position)}; npcs={_npcs.Count}");
            return v;
        }

        /// <summary>The loaded NPCs whose home is the village around a stockpile.</summary>
        public List<INpcRole> Villagers(Vector3 stockpile)
        {
            Vector2s zone = ZoneSystem.GetZone(stockpile);
            var list = new List<INpcRole>();
            foreach (INpcRole v in _npcs.Values)
            {
                if (v.Body.IsValid && ZoneSystem.GetZone(v.Body.Zdo.GetVec3(NpcVars.Home, v.Body.Position)) == zone)
                {
                    list.Add(v);
                }
            }
            return list;
        }

        public bool HasRole(Vector3 stockpile, string role) => Villagers(stockpile).Exists(v => v.Role == role);

        private readonly Dictionary<INpcRole, NpcRoutine> _routines = new Dictionary<INpcRole, NpcRoutine>();

        public string RoutineText(INpcRole v) => _routines.TryGetValue(v, out NpcRoutine r) ? r.Text : null;

        private void ReleaseRoutine(INpcRole v)
        {
            if (_routines.TryGetValue(v, out NpcRoutine r))
            {
                r.Release();
                _routines.Remove(v);
            }
        }

        public void TimedTick(INpcRole v, float dt)
        {
            _sw.Start();
            // na_speed: NPC work and movement only.
            NpcWork.ApplySpeed(v.Body.Character);
            float wdt = dt * NpcWork.Multiplier;
            if (!_routines.TryGetValue(v, out NpcRoutine routine))
            {
                _routines[v] = routine = new NpcRoutine(v);
            }
            // Sleeping at night or sitting while idle pauses the role's work.
            if (!routine.Tick(wdt))
            {
                v.FixedTick(wdt);
            }
            _sw.Stop();
        }

        private void Update()
        {
            if (!IsServer || ZoneSystem.instance == null || !ZoneSystem.instance.LocationsGenerated)
            {
                return;
            }
            if (!_scanned)
            {
                _scanned = true;
                RestoreAnchors();
                PlanTest();
            }

            _npcMsPerFrame.Add(_sw.Elapsed.TotalMilliseconds);
            _frameMs.Add(Time.unscaledDeltaTime * 1000.0);
            _sw.Reset();

            ProcessPendingSpawns();
            ProcessPendingMoves();
            WorldScan.RefreshIfDue();
            VillageBuild.Tick();

            _pruneTimer += Time.unscaledDeltaTime;
            if (_pruneTimer > 10f)
            {
                _pruneTimer = 0f;
                Prune();
            }
            _statsTimer += Time.unscaledDeltaTime;
            if (_statsTimer >= Config.StatsLogIntervalSeconds.Value)
            {
                _statsTimer = 0f;
                Jotunn.Logger.LogInfo("[stats] " + StatsLine());
                _npcMsPerFrame.Clear();
                _frameMs.Clear();
            }
        }

        /// <summary>Debug: logs the village plan at PlanTestAt, to compare plans across restarts.</summary>
        private static void PlanTest()
        {
            string[] xz = Config.PlanTestAt.Value.Split(',');
            if (xz.Length != 2 || !float.TryParse(xz[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float x)
                || !float.TryParse(xz[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float z))
            {
                return;
            }
            _ = Terrain.LevelPrefab;
            var sw = Stopwatch.StartNew();
            Village.VillagePlan plan = VillageSite.PlanAt(new Vector3(x, 0f, z));
            Jotunn.Logger.LogInfo($"[village] plan test in {sw.ElapsedMilliseconds} ms: {VillageSite.Summary(plan)}");
            foreach (Village.PlannedBuilding b in plan.Buildings)
            {
                Jotunn.Logger.LogInfo($"[village] plan test {b.Name}: {b.Style}, floor {b.Y:0.0}, yaw {b.Yaw:0}");
            }
        }

        /// <summary>Anchors are not saved separately: each saved NPC's home makes its zone an anchor again.</summary>
        private void RestoreAnchors()
        {
            int found = 0;
            foreach (ZDO zdo in FindNpcZdos())
            {
                found++;
                Anchors.Add(zdo.GetVec3(NpcVars.Home, zdo.GetPosition()));
                string name = zdo.GetString(NpcVars.Name, "");
                if (name.Length > 0)
                {
                    _names.Add(name);
                }
            }
            Jotunn.Logger.LogInfo($"[npc] restored {found} saved NPCs; anchors={Anchors.Points.Count}");
        }

        internal static List<ZDO> FindNpcZdos()
        {
            int hash = Config.BodyPrefab.Value.GetStableHashCode();
            var list = new List<ZDO>();
            foreach (ZDO zdo in ZDOMan.instance.m_objectsByID.Values)
            {
                if (zdo.GetPrefab() == hash && zdo.GetBool(NpcVars.IsNpc))
                {
                    list.Add(zdo);
                }
            }
            return list;
        }

        public void RequestSpawn(Vector3 pos, int count, long requester, string role = Gatherer.RoleName)
        {
            Anchors.Add(pos);
            for (int i = 0; i < count; i++)
            {
                Vector2 off = Random.insideUnitCircle * 3f;
                _pendingSpawns.Add((pos + new Vector3(off.x, 0f, off.y), requester, role));
            }
        }

        /// <summary>Spawns once the anchor's zone is loaded on the server, so the ground exists under the NPC.</summary>
        private void ProcessPendingSpawns()
        {
            for (int i = _pendingSpawns.Count - 1; i >= 0; i--)
            {
                (Vector3 pos, long requester, string role) = _pendingSpawns[i];
                // The whole anchor area must be loaded, or the server destroys the new NPC again until it is.
                if (!ZoneSystem.instance.IsZoneLoaded(pos) || !Anchors.IsAreaLoadedAt(pos))
                {
                    continue;
                }
                _pendingSpawns.RemoveAt(i);
                GameObject prefab = ZNetScene.instance.GetPrefab(Config.BodyPrefab.Value);
                if (prefab == null)
                {
                    Jotunn.Logger.LogError($"[npc] body prefab '{Config.BodyPrefab.Value}' not found");
                    continue;
                }
                pos.y = StandHeight(pos);
                GameObject go;
                NpcLook.Spawning = true;
                try
                {
                    go = Instantiate(prefab, pos + Vector3.up * 0.2f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                }
                finally
                {
                    NpcLook.Spawning = false;
                }
                ZDO zdo = go.GetComponent<ZNetView>().GetZDO();
                zdo.Set(NpcVars.IsNpc, true);
                zdo.Set(NpcVars.Home, pos);
                zdo.Set(NpcVars.Role, role);
                // Creates the NPC now, so the tool is equipped at spawn rather than on its first AI update.
                Get(go.GetComponent<MonsterAI>());
                Jotunn.Logger.LogInfo($"[npc {zdo.m_uid} {zdo.GetString(NpcVars.Name, "")}] spawned at {Anchors.Fmt(pos)}");
                if (_pendingSpawns.Count == 0)
                {
                    Commands.Reply(requester, $"Spawned; NPCs now {CountAll()}");
                }
            }
        }

        /// <summary>
        /// Gives the <paramref name="count"/> NPCs nearest to <paramref name="pos"/> (all when 0) a new home there, once
        /// the area has loaded; returns how many. Only of <paramref name="role"/> when given. NPCs that already live in
        /// that zone are left out.
        /// </summary>
        public int RequestMove(Vector3 pos, int count, string role, long requester)
        {
            Vector2s zone = ZoneSystem.GetZone(pos);
            List<ZDO> zdos = FindNpcZdos().FindAll(z => ZoneSystem.GetZone(HomeOf(z)) != zone
                && (role == null || z.GetString(NpcVars.Role, Gatherer.RoleName) == role));
            zdos.Sort((a, b) => WorldScan.FlatSqr(a.GetPosition(), pos).CompareTo(WorldScan.FlatSqr(b.GetPosition(), pos)));
            if (count > 0 && zdos.Count > count)
            {
                zdos.RemoveRange(count, zdos.Count - count);
            }
            if (zdos.Count > 0)
            {
                Anchors.Add(pos);
            }
            foreach (ZDO zdo in zdos)
            {
                _pendingMoves.RemoveAll(m => m.id == zdo.m_uid);
                Vector2 off = Random.insideUnitCircle * 3f;
                _pendingMoves.Add((zdo.m_uid, pos + new Vector3(off.x, 0f, off.y), requester));
            }
            return zdos.Count;
        }

        /// <summary>
        /// Where a new or moved NPC stands: on a floor at ground level, but on the ground under a roof, such as the
        /// workbench shelter at the village centre, never on top of it.
        /// </summary>
        private static float StandHeight(Vector3 pos)
        {
            float ground = ZoneSystem.instance.GetGroundHeight(pos);
            return ZoneSystem.instance.GetSolidHeight(pos, out float solid) && solid > ground && solid - ground < 1f ? solid : ground;
        }

        private static Vector3 HomeOf(ZDO zdo) => zdo.GetVec3(NpcVars.Home, zdo.GetPosition());

        private void ProcessPendingMoves()
        {
            var left = new HashSet<Vector2s>();
            for (int i = _pendingMoves.Count - 1; i >= 0; i--)
            {
                (ZDOID id, Vector3 pos, long requester) = _pendingMoves[i];
                if (!ZoneSystem.instance.IsZoneLoaded(pos) || !Anchors.IsAreaLoadedAt(pos))
                {
                    continue;
                }
                _pendingMoves.RemoveAt(i);
                ZDO zdo = ZDOMan.instance.GetZDO(id);
                if (zdo != null)
                {
                    left.Add(ZoneSystem.GetZone(HomeOf(zdo)));
                    Relocate(zdo, pos);
                }
                if (_pendingMoves.Count == 0)
                {
                    Commands.Reply(requester, "The NPCs have arrived.");
                }
            }
            foreach (Vector2s zone in left)
            {
                // Nobody lives there any more: no reason to keep simulating it.
                int index = Anchors.Nearest(ZoneSystem.GetZonePos(zone));
                if (index >= 0 && ZoneSystem.GetZone(Anchors.Points[index]) == zone && Residents(Anchors.Points[index]) == 0)
                {
                    Anchors.RemoveAt(index);
                }
            }
        }

        /// <summary>
        /// Moves an NPC with all it carries and owns. A loaded one is unloaded first, as vanilla does when nobody is near;
        /// the server then creates it again at the new place with a fresh role for the new home.
        /// </summary>
        private void Relocate(ZDO zdo, Vector3 pos)
        {
            pos.y = StandHeight(pos);
            ZNetView view = ZNetScene.instance.FindInstance(zdo);
            if (view != null)
            {
                MonsterAI ai = view.GetComponent<MonsterAI>();
                if (ai != null && _npcs.TryGetValue(ai, out INpcRole v))
                {
                    v.Release();
                    ReleaseRoutine(v);
                    _npcs.Remove(ai);
                }
                view.ResetZDO();
                Destroy(view.gameObject);
                ZNetScene.instance.m_instances.Remove(zdo);
            }
            zdo.SetOwner(ZDOMan.GetSessionID());
            zdo.Set(NpcVars.Home, pos);
            zdo.SetPosition(pos + Vector3.up * 0.2f);
            Jotunn.Logger.LogInfo($"[npc {zdo.m_uid} {zdo.GetString(NpcVars.Name, "")}] moved to {Anchors.Fmt(pos)}");
        }

        /// <summary>NPCs, loaded or not, that live at an anchor, and those still to come.</summary>
        public int Residents(Vector3 anchor)
        {
            Vector2s zone = ZoneSystem.GetZone(anchor);
            int n = FindNpcZdos().FindAll(z => ZoneSystem.GetZone(HomeOf(z)) == zone).Count;
            n += _pendingSpawns.FindAll(s => ZoneSystem.GetZone(s.pos) == zone).Count;
            return n + _pendingMoves.FindAll(m => ZoneSystem.GetZone(m.pos) == zone).Count;
        }

        /// <summary>
        /// Gives an NPC a unique Norwegian name if it has none (new, or saved before names existed). The name, with
        /// the role, is also the vanilla hover name, so every player sees it above the NPC, even without the mod.
        /// </summary>
        private void EnsureName(ZDO zdo)
        {
            string name = zdo.GetString(NpcVars.Name, "");
            if (name.Length == 0)
            {
                name = Village.NorwegianNames.Generate(_nameRng, _names);
                zdo.Set(NpcVars.Name, name);
            }
            _names.Add(name);
            string hover = HoverName(zdo);
            if (zdo.GetString(ZDOVars.s_overrideHoverName, "") != hover)
            {
                zdo.Set(ZDOVars.s_overrideHoverName, hover);
            }
        }

        /// <summary>The name with the role, as players see it when hovering the NPC: "Ingrid Haugen (Builder)".</summary>
        public static string HoverName(ZDO zdo)
        {
            string name = zdo.GetString(NpcVars.Name, "");
            string role = RoleTitle(zdo.GetString(NpcVars.Role, Gatherer.RoleName));
            return name.Length > 0 ? $"{name} ({role})" : role;
        }

        public static string RoleTitle(string role) => role.Length > 0 ? char.ToUpperInvariant(role[0]) + role.Substring(1) : role;

        /// <summary>What a loaded NPC is doing, as in na_stats; null when it is not loaded on the server.</summary>
        public string JobOf(ZDO zdo)
        {
            ZNetView view = ZNetScene.instance.FindInstance(zdo);
            MonsterAI ai = view != null ? view.GetComponent<MonsterAI>() : null;
            if (ai == null || !_npcs.TryGetValue(ai, out INpcRole v))
            {
                return null;
            }
            return RoutineText(v) ?? v.JobText;
        }

        public int CountAll() => FindNpcZdos().Count;

        /// <summary>
        /// Destroys up to <paramref name="count"/> NPCs of <paramref name="role"/>, nearest to <paramref name="pos"/>
        /// first, loaded or not. Anchors stay.
        /// </summary>
        public int Remove(Vector3 pos, int count, string role)
        {
            var zdos = FindNpcZdos().FindAll(z => z.GetString(NpcVars.Role, Gatherer.RoleName) == role);
            zdos.Sort((a, b) => WorldScan.FlatSqr(a.GetPosition(), pos).CompareTo(WorldScan.FlatSqr(b.GetPosition(), pos)));
            int n = 0;
            foreach (ZDO zdo in zdos)
            {
                if (n >= count)
                {
                    break;
                }
                n++;
                DestroyNpc(zdo);
            }
            // Destroyed bodies drop out of the active list on the next prune.
            return n;
        }

        private void DestroyNpc(ZDO zdo)
        {
            _names.Remove(zdo.GetString(NpcVars.Name, ""));
            WorldScan.ReleaseAll(zdo.m_uid);
            zdo.SetOwner(ZDOMan.GetSessionID());
            ZNetView view = ZNetScene.instance.FindInstance(zdo);
            if (view != null)
            {
                ZNetScene.instance.Destroy(view.gameObject);
            }
            else
            {
                ZDOMan.instance.DestroyZDO(zdo);
            }
        }

        /// <summary>
        /// Deletes every NPC that lives at the anchor of <paramref name="pos"/>'s zone, loaded or not, and spawns
        /// the same number of each role fresh at the anchor point. Returns the roles and counts, or null when the
        /// zone is no anchor.
        /// </summary>
        public Dictionary<string, int> ResetAnchor(Vector3 pos, long requester)
        {
            Vector2s zone = ZoneSystem.GetZone(pos);
            int index = Anchors.Nearest(pos);
            if (index < 0 || ZoneSystem.GetZone(Anchors.Points[index]) != zone)
            {
                return null;
            }
            Vector3 anchor = Anchors.Points[index];
            var roles = new Dictionary<string, int>();
            void Count(string role) => roles[role] = roles.TryGetValue(role, out int c) ? c + 1 : 1;
            foreach (ZDO zdo in FindNpcZdos().FindAll(z => ZoneSystem.GetZone(HomeOf(z)) == zone))
            {
                Count(zdo.GetString(NpcVars.Role, Gatherer.RoleName));
                DestroyNpc(zdo);
            }
            // NPCs still on their way here are replaced too; those moving away keep going.
            foreach (var s in _pendingSpawns.FindAll(s => ZoneSystem.GetZone(s.pos) == zone))
            {
                Count(s.role);
            }
            _pendingSpawns.RemoveAll(s => ZoneSystem.GetZone(s.pos) == zone);
            foreach (var m in _pendingMoves.FindAll(m => ZoneSystem.GetZone(m.pos) == zone))
            {
                ZDO zdo = ZDOMan.instance.GetZDO(m.id);
                if (zdo != null)
                {
                    Count(zdo.GetString(NpcVars.Role, Gatherer.RoleName));
                    DestroyNpc(zdo);
                }
            }
            _pendingMoves.RemoveAll(m => ZoneSystem.GetZone(m.pos) == zone);
            foreach (KeyValuePair<string, int> r in roles)
            {
                RequestSpawn(anchor, r.Value, requester, r.Key);
            }
            Jotunn.Logger.LogInfo($"[npc] reset anchor {Anchors.Fmt(anchor)}: {RolesText(roles)}");
            return roles;
        }

        public static string RolesText(Dictionary<string, int> roles)
        {
            var parts = new List<string>();
            foreach (KeyValuePair<string, int> r in roles)
            {
                parts.Add($"{r.Value} {r.Key}{(r.Value == 1 ? "" : "s")}");
            }
            return parts.Count == 0 ? "none" : string.Join(", ", parts);
        }

        /// <summary>Destroys every test NPC, loaded or not, and all anchors.</summary>
        public int ClearAll()
        {
            _pendingSpawns.Clear();
            _pendingMoves.Clear();
            foreach (INpcRole v in _npcs.Values)
            {
                v.Release();
            }
            var zdos = FindNpcZdos();
            foreach (ZDO zdo in zdos)
            {
                ZNetView view = ZNetScene.instance.FindInstance(zdo);
                if (view != null)
                {
                    zdo.SetOwner(ZDOMan.GetSessionID());
                    ZNetScene.instance.Destroy(view.gameObject);
                }
                else
                {
                    zdo.SetOwner(ZDOMan.GetSessionID());
                    ZDOMan.instance.DestroyZDO(zdo);
                }
            }
            _npcs.Clear();
            _notNpcs.Clear();
            Anchors.Clear();
            _names.Clear();
            return zdos.Count;
        }

        private void Prune()
        {
            var dead = new List<MonsterAI>();
            foreach (var kv in _npcs)
            {
                if (kv.Key == null || !kv.Value.Body.IsValid)
                {
                    dead.Add(kv.Key);
                }
            }
            foreach (MonsterAI ai in dead)
            {
                if (_npcs.TryGetValue(ai, out INpcRole g))
                {
                    g.Release();
                    ReleaseRoutine(g);
                }
                _npcs.Remove(ai);
            }
            _notNpcs.RemoveWhere(ai => ai == null);
            if (dead.Count > 0)
            {
                Jotunn.Logger.LogInfo($"[npc] {dead.Count} unloaded or destroyed; active={_npcs.Count}");
            }
        }

        public string StatsLine()
        {
            int notServerOwned = 0;
            int carried = 0;
            long me = ZDOMan.GetSessionID();
            foreach (var v in _npcs.Values)
            {
                carried += v.CarriedCount;
                if (v.Body.IsValid && v.Body.Zdo.GetOwner() != me)
                {
                    notServerOwned++;
                }
            }
            var sb = new StringBuilder();
            sb.Append($"work=x{NpcWork.Multiplier:0.##} npcs={_npcs.Count} saved={CountAll()} anchors={Anchors.Points.Count} ");
            sb.Append($"npcUpdateMs med={Percentile(_npcMsPerFrame, 0.5):0.000} p99={Percentile(_npcMsPerFrame, 0.99):0.000} ");
            sb.Append($"frameMs med={Percentile(_frameMs, 0.5):0.0} p99={Percentile(_frameMs, 0.99):0.0} frames={_frameMs.Count} ");
            sb.Append($"heapMB={System.GC.GetTotalMemory(false) / 1048576.0:0} rssMB={Process.GetCurrentProcess().WorkingSet64 / 1048576.0:0} ");
            sb.Append($"instances={ZNetScene.instance.m_instances.Count} trees={WorldScan.Count(WorldScan.Kind.Tree)} logs={WorldScan.Count(WorldScan.Kind.Log)} rocks={WorldScan.Count(WorldScan.Kind.Rock)} pickables={WorldScan.Count(WorldScan.Kind.Pickable)} items={WorldScan.Count(WorldScan.Kind.Item)} chests={WorldScan.Chests.Count} hits={Hits} felled={TreesFelled} logsCut={LogsCut} mined={RocksMined} taken={PickablesTaken} picked={ItemsPicked} carried={carried} delivered={ItemsDelivered} inChests={ItemsInChests} chestsPlaced={ChestsPlaced} chestsMade={ChestsMade} storageAsked={StorageRoomsAsked} lootChests={WorldScan.Count(WorldScan.Kind.LootChest)} looted={ChestsLooted} gearTaken={GearTaken} crafted={GearCrafted} upgraded={GearUpgraded} madeForVillage={MadeForVillage} jobs={JobCounts()} stuck={StuckCount} builders={CountRole(Builder.RoleName)} crafters={CountRole(Crafter.RoleName)} piecesBuilt={PiecesBuilt} piecesFailed={PiecesFailed} materialsWaiting={MaterialsWaiting} repairs={Repairs} levelled={GroundLevelled} roads={RoadSteps} piecesRemoved={PiecesRemoved} doorsOpened={DoorsOpened} doorSqueezes={DoorSqueezes} hops={CreatureBody.Hops} elevated={Elevated()} chores={ChoresDone} sleeping={NpcRoutine.SleepingCount} sitting={NpcRoutine.SittingCount} deaths={Deaths} impactsIgnored={ImpactsIgnored} pathFails={CreatureBody.PathFailures} notServerOwned={notServerOwned}");
            return sb.ToString();
        }

        /// <summary>Loaded NPCs standing over 1.5 m above the ground outside a building, as on a roof.</summary>
        private int Elevated()
        {
            int n = 0;
            foreach (INpcRole g in _npcs.Values)
            {
                if (g.Body.IsValid)
                {
                    Vector3 p = g.Body.Position;
                    if (p.y - ZoneSystem.instance.GetGroundHeight(p) > 1.5f && !Interactables.Indoors(p))
                    {
                        n++;
                    }
                }
            }
            return n;
        }

        private int CountRole(string role)
        {
            int n = 0;
            foreach (INpcRole g in _npcs.Values)
            {
                if (g.Role == role)
                {
                    n++;
                }
            }
            return n;
        }

        /// <summary>What the loaded NPCs are doing, as "Fell:2/Mine:1".</summary>
        private string JobCounts()
        {
            var counts = new SortedDictionary<string, int>();
            foreach (INpcRole g in _npcs.Values)
            {
                string k = (g is Builder ? "B" : g is Crafter ? "C" : "") + (RoutineText(g) ?? g.JobText.Split(' ')[0]);
                counts.TryGetValue(k, out int n);
                counts[k] = n + 1;
            }
            var sb = new StringBuilder();
            foreach (var kv in counts)
            {
                sb.Append(sb.Length > 0 ? "/" : "").Append(kv.Key).Append(':').Append(kv.Value);
            }
            return sb.Length > 0 ? sb.ToString() : "-";
        }

        private static double Percentile(List<double> values, double p)
        {
            if (values.Count == 0)
            {
                return 0;
            }
            var sorted = new List<double>(values);
            sorted.Sort();
            return sorted[Mathf.Clamp((int)(p * (sorted.Count - 1)), 0, sorted.Count - 1)];
        }
    }

    /// <summary>On the server, runs our NPC logic instead of the creature's own AI for NPCs it owns.</summary>
    [HarmonyPatch(typeof(MonsterAI), nameof(MonsterAI.UpdateAI))]
    internal static class MonsterAIPatch
    {
        private static bool Prefix(MonsterAI __instance, float dt, ref bool __result)
        {
            NpcManager mgr = NpcManager.Instance;
            if (mgr == null)
            {
                return true;
            }
            INpcRole v = mgr.Get(__instance);
            if (v == null || !__instance.m_nview.IsOwner())
            {
                return true;
            }
            mgr.TimedTick(v, dt);
            __result = true;
            return false;
        }
    }
}
