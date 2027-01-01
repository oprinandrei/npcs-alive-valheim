using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// What the NPC logic needs from the in-game body. A vanilla creature with the player's model for
    /// now (see NpcLook); another kind of body is another implementation, without touching the logic.
    /// </summary>
    internal interface INpcBody
    {
        bool IsValid { get; }
        ZDO Zdo { get; }
        Vector3 Position { get; }

        /// <summary>The body's Character, used as the attacker of its hits.</summary>
        Character Character { get; }

        /// <summary>The equipped tool, or null.</summary>
        ItemDrop.ItemData Tool { get; }

        /// <summary>The equipment the NPC owns and the looted equipment it carries.</summary>
        Gear Gear { get; }

        /// <summary>Takes its own axe or pickaxe in hand, or the starter one while it owns none.</summary>
        bool EquipTool(GearSlot slot);

        /// <summary>Plays a crafting station's use animation; 0 stops it.</summary>
        void SetCraftingAnimation(int animation);

        /// <summary>Puts an item from its prefab name in the body's hands, replacing what it held; the old one stays in the inventory.</summary>
        bool Equip(string itemPrefab);

        /// <summary>Steps towards <paramref name="target"/>; call every fixed update. Returns true when within <paramref name="range"/>.</summary>
        bool MoveTo(float dt, Vector3 target, float range);

        void Face(Vector3 point);

        void Stop();

        /// <summary>Lies down or sits at a bed's or chair's point with the player's pose ("attach_bed", "attach_chair").</summary>
        void Attach(Transform point, string animation);

        void Detach();

        bool Attached { get; }

        /// <summary>Keeps an attached body at its point; call every fixed update while attached.</summary>
        void HoldAttached();
    }

    /// <summary>Body built on a vanilla humanoid creature whose own AI is replaced by ours (see MonsterAIPatch).</summary>
    internal sealed class CreatureBody : INpcBody
    {
        /// <summary>Steps where pathfinding found no path and the body walked straight instead.</summary>
        public static long PathFailures;
        /// <summary>Jumps down from a roof or a ledge, or up to a target the navmesh cannot reach.</summary>
        public static long Hops;

        private readonly MonsterAI _ai;
        private readonly Humanoid _humanoid;
        private readonly bool _hasCraftingAnimation;
        private int _craftingAnimation;

        public CreatureBody(MonsterAI ai)
        {
            _ai = ai;
            _humanoid = ai.GetComponent<Humanoid>();
            Gear = new Gear(ai.m_nview.GetZDO(), _humanoid);
            Animator animator = _humanoid.m_zanim != null ? _humanoid.m_zanim.m_animator : null;
            if (animator != null)
            {
                foreach (AnimatorControllerParameter p in animator.parameters)
                {
                    _hasCraftingAnimation |= p.name == "crafting";
                }
            }
            if (ai.m_pathAgentType == Pathfinding.AgentType.Humanoid)
            {
                // FallenWarrior swims; NPCs walk round water instead.
                ai.m_pathAgentType = Pathfinding.AgentType.HumanoidNoSwim;
                ai.m_avoidWater = true;
            }
        }

        public bool IsValid => _ai != null && _ai.m_nview != null && _ai.m_nview.IsValid();
        public ZDO Zdo => _ai.m_nview.GetZDO();
        public Vector3 Position => _ai.transform.position;
        public Character Character => _ai.m_character;
        public ItemDrop.ItemData Tool => _humanoid != null ? _humanoid.GetCurrentWeapon() : null;

        public Gear Gear { get; }

        public void SetCraftingAnimation(int animation)
        {
            if (_hasCraftingAnimation && _craftingAnimation != animation)
            {
                _craftingAnimation = animation;
                _humanoid.m_zanim.SetInt("crafting", animation);
            }
        }

        public bool EquipTool(GearSlot slot)
        {
            ItemDrop.ItemData item = Gear.Owned(slot);
            if (item == null)
            {
                return Equip(slot == GearSlot.Axe ? Config.AxePrefab.Value : Config.PickaxePrefab.Value);
            }
            ItemDrop.ItemData current = _humanoid.m_rightItem;
            if (current == item)
            {
                return true;
            }
            if (current != null)
            {
                _humanoid.UnequipItem(current, false);
            }
            return _humanoid.EquipItem(item, false);
        }

        public bool Equip(string itemPrefab)
        {
            if (_humanoid == null)
            {
                return false;
            }
            ItemDrop.ItemData current = _humanoid.m_rightItem;
            if (current != null && current.m_dropPrefab != null && current.m_dropPrefab.name == itemPrefab)
            {
                return true;
            }
            ItemDrop.ItemData item = GetItem(itemPrefab);
            if (item == null)
            {
                return false;
            }
            if (current != null)
            {
                _humanoid.UnequipItem(current, false);
            }
            // No equip effect: bodies with the player's model would play it at every tool change.
            return _humanoid.EquipItem(item, false);
        }

        /// <summary>Puts on a piece of clothing or armour from its prefab name.</summary>
        public bool Wear(string itemPrefab)
        {
            ItemDrop.ItemData item = _humanoid != null ? GetItem(itemPrefab) : null;
            return item != null && (_humanoid.IsItemEquiped(item) || _humanoid.EquipItem(item, false));
        }

        /// <summary>The copy already in the inventory, so switching tools does not pile up new ones, else a new one.</summary>
        private ItemDrop.ItemData GetItem(string itemPrefab)
        {
            Inventory inv = _humanoid.GetInventory();
            foreach (ItemDrop.ItemData it in inv.GetAllItems())
            {
                if (it.m_dropPrefab != null && it.m_dropPrefab.name == itemPrefab)
                {
                    return it;
                }
            }
            return inv.AddItem(itemPrefab, 1, 1, 0, 0L, "", false);
        }

        public bool MoveTo(float dt, Vector3 target, float range)
        {
            if (Attached)
            {
                Detach();
            }
            CloseBehind();
            if (_door == null && Time.time >= _nextDoorCheck && Config.UseDoors.Value)
            {
                _nextDoorCheck = Time.time + 0.5f;
                _door = Interactables.DoorBetween(_ai.transform.position, target, out _doorSide);
                if (_door == null && (WorldScan.FlatSqr(target, _lastDoorTarget) > 0.25f || Time.time - _lastDoorAt > 20f)
                    && WorldScan.FlatSqr(target, _ai.transform.position) < 40f * 40f
                    && Interactables.Indoors(target) != Interactables.Indoors(_ai.transform.position))
                {
                    // Into or out of a building: pathfinding does not go through closed doors, so go by its door.
                    _door = Interactables.DoorInto(_ai.transform.position, target, out _doorSide);
                    if (_door != null)
                    {
                        _lastDoorTarget = target;
                        _lastDoorAt = Time.time;
                        Jotunn.Logger.LogInfo($"[door] {Zdo.GetString(NpcVars.Name, "")} goes by {_door.name.Replace("(Clone)", "")} at {Simulation.Anchors.Fmt(_door.transform.position)} to {Simulation.Anchors.Fmt(target)}");
                    }
                }
                if (_door == null && Time.time - _pathFailedAt < 1f
                    && (WorldScan.FlatSqr(target, _lastDoorTarget) > 0.25f || Time.time - _lastDoorAt > 20f))
                {
                    // No path outdoors: a closed gate in a wall, such as the palisade's.
                    _door = Interactables.GateBetween(_ai.transform.position, target, out _doorSide);
                    if (_door != null)
                    {
                        _lastDoorTarget = target;
                        _lastDoorAt = Time.time;
                        Jotunn.Logger.LogInfo($"[door] {Zdo.GetString(NpcVars.Name, "")} goes by {_door.name.Replace("(Clone)", "")} at {Simulation.Anchors.Fmt(_door.transform.position)} to {Simulation.Anchors.Fmt(target)}");
                    }
                }
                if (_door != null)
                {
                    StartDoor();
                }
            }
            if (NpcHop.Busy(_ai.gameObject))
            {
                return false;
            }
            if (_door != null && ThroughDoor(dt))
            {
                return false;
            }
            if (Walk(dt, target, range))
            {
                return true;
            }
            TryHop(target, range);
            return false;
        }

        private Vector3 _progressPos;
        private float _progressAt;
        private float _lastHopAt = -100f;

        /// <summary>
        /// The navmesh has no link between a roof or ledge and the ground, nor up to a floor without stairs. An NPC
        /// that makes no headway for 3 s while it stands well above the ground, or below a target that is up high,
        /// jumps to the nearest navmesh point down there or up there, as a player would jump or climb.
        /// </summary>
        private void TryHop(Vector3 target, float range)
        {
            Vector3 pos = _ai.transform.position;
            if ((pos - _progressPos).sqrMagnitude > 0.5f * 0.5f)
            {
                _progressPos = pos;
                _progressAt = Time.time;
                return;
            }
            if (Time.time - _progressAt < 3f || Time.time - _lastHopAt < 4f)
            {
                return;
            }
            _progressAt = Time.time;
            Vector3 flat = target - pos;
            flat.y = 0f;
            float dist = flat.magnitude;
            Vector3 dir = dist > 0.01f ? flat / dist : _ai.transform.forward;
            float ground = ZoneSystem.instance.GetGroundHeight(pos);
            Vector3 to;
            string what;
            if (pos.y - ground > 1.5f && (target.y < pos.y - 1f || Time.time - _pathFailedAt < 3f || dist > 15f))
            {
                // Down: the ground in the target's direction, past the eaves, else anywhere close.
                if (!GroundPoint(pos + dir * 3f, out to) && !GroundPoint(pos, out to))
                {
                    return;
                }
                what = "jumps down";
            }
            else if (target.y - pos.y > 1.5f && dist < range + 6f)
            {
                // Up: a navmesh point next to the target, such as a floor or platform without stairs.
                if (!Pathfinding.instance.FindValidPoint(out to, target, 2f, _ai.m_pathAgentType) || to.y - pos.y > 8f)
                {
                    return;
                }
                what = "climbs up";
            }
            else if (NextCorner(pos, out to))
            {
                // Wedged on flat ground, such as between furniture and posts: on to the path's next corner.
                what = "hops free";
            }
            else
            {
                return;
            }
            if (WorldScan.FlatSqr(to, pos) > 10f * 10f || (what != "hops free" && Mathf.Abs(to.y - pos.y) < 1f))
            {
                return;
            }
            _lastHopAt = Time.time;
            Hops++;
            _ai.StopMoving();
            NpcHop.Start(_ai.gameObject, to);
            Jotunn.Logger.LogInfo($"[climb] {Zdo.GetString(NpcVars.Name, "")} {what} from {Simulation.Anchors.Fmt(pos)} to {Simulation.Anchors.Fmt(to)}, on its way to {Simulation.Anchors.Fmt(target)}");
        }

        /// <summary>The first corner of the body's current path 1 to 4 m away.</summary>
        private bool NextCorner(Vector3 pos, out Vector3 corner)
        {
            foreach (Vector3 c in _ai.m_path)
            {
                float d = Vector3.Distance(c, pos);
                if (d > 4f)
                {
                    break;
                }
                if (d > 1f)
                {
                    corner = c;
                    return true;
                }
            }
            corner = pos;
            return false;
        }

        /// <summary>A navmesh point at ground level near <paramref name="p"/>, not on a piece.</summary>
        private bool GroundPoint(Vector3 p, out Vector3 point)
        {
            float ground = ZoneSystem.instance.GetGroundHeight(p);
            if (Pathfinding.instance.FindValidPoint(out point, new Vector3(p.x, ground, p.z), 3f, _ai.m_pathAgentType)
                && point.y - ground < 0.8f)
            {
                return true;
            }
            point = p;
            return false;
        }

        private Door _door;
        private float _pathFailedAt = -10f, _lastDoorAt = -100f;
        /// <summary>The target a door was last chosen for after a path failure, so the same door is not tried in a loop.</summary>
        private Vector3 _lastDoorTarget = Vector3.positiveInfinity;
        private float _doorSide;
        private int _doorStage;
        private float _doorUntil, _doorWait, _nextDoorCheck;
        private bool _opened;
        /// <summary>A door this NPC opened and closes once it is a few metres past it.</summary>
        private Door _closeDoor;

        private Collider[] _ignored;

        /// <summary>
        /// Starts going through <see cref="_door"/>. Its colliders stop blocking this NPC until it is through, as
        /// for a player in a bed or chair: an open door leaf, or the frame, would wedge it in the doorway.
        /// </summary>
        private void StartDoor()
        {
            _doorStage = 0;
            _doorUntil = Time.time + 15f;
            _opened = false;
            Collider mine = _ai.m_character.m_collider;
            _ignored = _door.GetComponentsInChildren<Collider>();
            foreach (Collider c in _ignored)
            {
                if (c != null && mine != null)
                {
                    Physics.IgnoreCollision(mine, c, true);
                }
            }
        }

        private void EndDoor()
        {
            Collider mine = _ai.m_character.m_collider;
            if (_ignored != null && mine != null)
            {
                foreach (Collider c in _ignored)
                {
                    if (c != null)
                    {
                        Physics.IgnoreCollision(mine, c, false);
                    }
                }
            }
            _ignored = null;
            _door = null;
        }

        /// <summary>
        /// Goes through <see cref="_door"/>: to a point in front of it, opens it if closed, then to a point behind it.
        /// False once through (or on giving up), so the walk to the target goes on.
        /// </summary>
        private bool ThroughDoor(float dt)
        {
            if (!Interactables.Valid(_door) || Time.time > _doorUntil)
            {
                if (_door != null)
                {
                    Vector3 dp = _door.transform.position, dn = _door.transform.forward;
                    Jotunn.Logger.LogInfo($"[door] {Zdo.GetString(NpcVars.Name, "")} gave up at stage {_doorStage}: at {Simulation.Anchors.Fmt(_ai.transform.position)}, door {Simulation.Anchors.Fmt(dp)} forward ({dn.x:0.00},{dn.z:0.00}) side {_doorSide} open {Interactables.IsOpen(_door)}, rot {_door.transform.eulerAngles.y:0}");
                }
                EndDoor();
                _nextDoorCheck = Time.time + 5f;
                return false;
            }
            Vector3 p = _door.transform.position;
            Vector3 n = _door.transform.forward;
            n.y = 0f;
            n.Normalize();
            switch (_doorStage)
            {
                case 0:
                    if (Mathf.Abs(Vector3.Dot(_ai.transform.position - p, n)) < 1.0f && Interactables.IsOpen(_door))
                    {
                        // Already in the open doorway: straight through.
                        _doorStage = 2;
                        return true;
                    }
                    Vector3 before = p + n * _doorSide * 1.3f;
                    before.y = _ai.transform.position.y;
                    if (Walk(dt, before, 0.6f))
                    {
                        if (!Interactables.IsOpen(_door))
                        {
                            Interactables.Use(_door, _ai.transform.position);
                            _opened = true;
                            NpcManager.Instance.DoorsOpened++;
                            _doorWait = Time.time + 0.7f;
                        }
                        _doorStage = 1;
                    }
                    return true;
                case 1:
                    _ai.StopMoving();
                    LookAt(p);
                    if (Time.time >= _doorWait)
                    {
                        _doorStage = 2;
                    }
                    return true;
                default:
                    Vector3 after = p - n * _doorSide * 1.6f;
                    after.y = _ai.transform.position.y;
                    if (_doorStage == 2)
                    {
                        _doorStage = 3;
                        _doorWait = Time.time + 4f;
                    }
                    if (Time.time > _doorWait && Interactables.IsOpen(_door))
                    {
                        // Something in the doorway still holds it: step through, as a player squeezing past.
                        after.y = ZoneSystem.instance.GetGroundHeight(after);
                        _ai.transform.position = after;
                        NpcManager.Instance.DoorSqueezes++;
                    }
                    if (Walk(dt, after, 0.6f) || Time.time > _doorWait)
                    {
                        if (_opened)
                        {
                            _closeDoor = _door;
                        }
                        EndDoor();
                        _nextDoorCheck = Time.time + 1.5f;
                        return false;
                    }
                    return true;
            }
        }

        private void CloseBehind()
        {
            if (_closeDoor == null)
            {
                return;
            }
            if (!Interactables.Valid(_closeDoor))
            {
                _closeDoor = null;
                return;
            }
            Vector3 p = _closeDoor.transform.position;
            if (WorldScan.FlatSqr(_ai.transform.position, p) < 2.5f * 2.5f)
            {
                return;
            }
            // Left open while someone stands in the doorway.
            if (Interactables.IsOpen(_closeDoor) && !Interactables.Occupied(p, 1.8f))
            {
                Interactables.Use(_closeDoor, _ai.transform.position);
            }
            _closeDoor = null;
        }

        private void LookAt(Vector3 p) => _ai.LookAt(p);

        private bool Walk(float dt, Vector3 target, float range)
        {
            Vector3 delta = target - _ai.transform.position;
            delta.y = 0f;
            // Run, except for the last RunDistance metres (0 by default: run all the way).
            bool run = delta.magnitude > range + Config.RunDistance.Value;
            // Vanilla's MoveTo stops by itself within 1 m when running (0.5 m walking): a smaller range would
            // leave the body standing there, never arrived.
            range = Mathf.Max(range, (run ? 1f : 0.5f) + 0.05f);
            if (delta.magnitude <= range)
            {
                _ai.StopMoving();
                return true;
            }
            _ai.MoveTo(dt, target, range, run);
            if (!_ai.m_lastFindPathResult)
            {
                // No navmesh path yet (tiles are built on demand, so the first requests fail): walk straight.
                PathFailures++;
                _pathFailedAt = Time.time;
                _ai.MoveTowards(delta.normalized, run);
            }
            return false;
        }

        public void Face(Vector3 point) => _ai.LookAt(point);

        public void Stop() => _ai.StopMoving();

        private Transform _attachPoint;
        private string _attachAnimation;

        public bool Attached => _attachPoint != null;

        public void Attach(Transform point, string animation)
        {
            if (point == null)
            {
                return;
            }
            if (_attachPoint != null && _attachAnimation != animation)
            {
                Detach();
            }
            _ai.StopMoving();
            if (_attachPoint == null && HasAnimatorBool(animation))
            {
                _humanoid.m_zanim.SetBool(animation, true);
            }
            _attachPoint = point;
            _attachAnimation = animation;
            HoldAttached();
        }

        /// <summary>As the player's UpdateAttach: kept at the point every tick, without gravity.</summary>
        public void HoldAttached()
        {
            if (_attachPoint == null)
            {
                return;
            }
            Character c = _ai.m_character;
            c.transform.position = _attachPoint.position;
            c.transform.rotation = _attachPoint.rotation;
            if (c.m_body != null)
            {
                c.m_body.useGravity = false;
                c.m_body.linearVelocity = Vector3.zero;
                c.m_body.angularVelocity = Vector3.zero;
            }
        }

        public void Detach()
        {
            if (_attachPoint == null)
            {
                return;
            }
            if (HasAnimatorBool(_attachAnimation))
            {
                _humanoid.m_zanim.SetBool(_attachAnimation, false);
            }
            Character c = _ai.m_character;
            // Step off: half a metre up and out in front of the bed or chair.
            c.transform.position = _attachPoint.position + Vector3.up * 0.5f + _attachPoint.forward * 0.8f;
            if (c.m_body != null)
            {
                c.m_body.useGravity = true;
            }
            _attachPoint = null;
            _attachAnimation = null;
        }

        private readonly System.Collections.Generic.Dictionary<string, bool> _bools = new System.Collections.Generic.Dictionary<string, bool>();

        private bool HasAnimatorBool(string name)
        {
            if (name == null || _humanoid == null || _humanoid.m_zanim == null || _humanoid.m_zanim.m_animator == null)
            {
                return false;
            }
            if (!_bools.TryGetValue(name, out bool has))
            {
                foreach (AnimatorControllerParameter p in _humanoid.m_zanim.m_animator.parameters)
                {
                    has |= p.name == name && p.type == AnimatorControllerParameterType.Bool;
                }
                _bools[name] = has;
            }
            return has;
        }
    }
}
