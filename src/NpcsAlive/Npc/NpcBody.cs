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
    }

    /// <summary>Body built on a vanilla humanoid creature whose own AI is replaced by ours (see MonsterAIPatch).</summary>
    internal sealed class CreatureBody : INpcBody
    {
        /// <summary>Steps where pathfinding found no path and the body walked straight instead.</summary>
        public static long PathFailures;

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
            Vector3 delta = target - _ai.transform.position;
            delta.y = 0f;
            if (delta.magnitude <= range)
            {
                _ai.StopMoving();
                return true;
            }
            // Run to far targets, walk the last metres so the body does not overshoot.
            bool run = delta.magnitude > range + Config.RunDistance.Value;
            _ai.MoveTo(dt, target, range, run);
            if (!_ai.m_lastFindPathResult)
            {
                // No navmesh path yet (tiles are built on demand, so the first requests fail): walk straight.
                PathFailures++;
                _ai.MoveTowards(delta.normalized, run);
            }
            return false;
        }

        public void Face(Vector3 point) => _ai.LookAt(point);

        public void Stop() => _ai.StopMoving();
    }
}
