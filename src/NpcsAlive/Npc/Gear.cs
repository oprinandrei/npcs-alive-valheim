using System.Collections.Generic;
using NpcsAlive.Brain;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>What an NPC can own one of. Tools first: that is also the order it improves them in.</summary>
    internal enum GearSlot
    {
        Axe,
        Pickaxe,
        Chest,
        Legs,
        Helmet,
        Shoulder,
    }

    /// <summary>
    /// The equipment an NPC owns (crafted, looted or taken from a chest) and the looted equipment it is carrying to the
    /// stockpile. Real items, saved on the NPC's ZDO in vanilla's inventory format, so quality, wear and maker are
    /// kept. A slot it owns nothing for falls back to the starter tools and clothes from the settings.
    /// </summary>
    internal sealed class Gear
    {
        private const string GearVar = "na_gear";
        private const string LootVar = "na_loot";
        private const int SlotCount = 6;

        private readonly ZDO _zdo;
        private readonly Humanoid _humanoid;
        private readonly ItemDrop.ItemData[] _owned = new ItemDrop.ItemData[SlotCount];

        /// <summary>Looted equipment on its way to the stockpile. Call <see cref="SaveLoot"/> after changing it.</summary>
        public Inventory Loot { get; } = NewInventory();

        public Gear(ZDO zdo, Humanoid humanoid)
        {
            _zdo = zdo;
            _humanoid = humanoid;
        }

        private static Inventory NewInventory() => new Inventory("NpcsAlive", null, 8, 8);

        /// <summary>Creatures do not save their inventory: puts the saved gear back on after each load.</summary>
        public void Restore()
        {
            Read(_zdo, LootVar, Loot);
            Inventory saved = NewInventory();
            Read(_zdo, GearVar, saved);
            foreach (ItemDrop.ItemData item in new List<ItemDrop.ItemData>(saved.GetAllItems()))
            {
                item.m_equipped = false;
                if (TrySlot(item, out GearSlot slot) && _humanoid.GetInventory().AddItem(item))
                {
                    _owned[(int)slot] = item;
                    WearIfClothing(slot, item);
                }
            }
        }

        /// <summary>The item owned for a slot, or null while the starter one is used.</summary>
        public ItemDrop.ItemData Owned(GearSlot slot) => _owned[(int)slot];

        /// <summary>How good the NPC's current item for a slot is; see <see cref="Score"/>.</summary>
        public float CurrentScore(GearSlot slot)
        {
            ItemDrop.ItemData item = Current(slot);
            return item != null ? Score(slot, item, item.m_quality) : 0f;
        }

        public int ToolTier(GearSlot slot)
        {
            ItemDrop.ItemData item = Current(slot);
            return item != null ? item.m_shared.m_toolTier : 0;
        }

        private ItemDrop.ItemData Current(GearSlot slot)
        {
            if (_owned[(int)slot] != null)
            {
                return _owned[(int)slot];
            }
            switch (slot)
            {
                case GearSlot.Axe: return PrefabItem(Config.AxePrefab.Value);
                case GearSlot.Pickaxe: return PrefabItem(Config.PickaxePrefab.Value);
                case GearSlot.Chest: return _humanoid.m_chestItem;
                case GearSlot.Legs: return _humanoid.m_legItem;
                case GearSlot.Helmet: return _humanoid.m_helmetItem;
                default: return _humanoid.m_shoulderItem;
            }
        }

        private static ItemDrop.ItemData PrefabItem(string prefab)
        {
            GameObject go = ZNetScene.instance.GetPrefab(prefab);
            ItemDrop drop = go != null ? go.GetComponent<ItemDrop>() : null;
            return drop != null ? drop.m_itemData : null;
        }

        /// <summary>The slot an item belongs in, if NPCs use such items at all.</summary>
        public static bool TrySlot(ItemDrop.ItemData item, out GearSlot slot)
        {
            slot = default;
            ItemDrop.ItemData.SharedData s = item.m_shared;
            switch (s.m_itemType)
            {
                case ItemDrop.ItemData.ItemType.Chest: slot = GearSlot.Chest; return true;
                case ItemDrop.ItemData.ItemType.Legs: slot = GearSlot.Legs; return true;
                case ItemDrop.ItemData.ItemType.Helmet: slot = GearSlot.Helmet; return true;
                case ItemDrop.ItemData.ItemType.Shoulder: slot = GearSlot.Shoulder; return true;
            }
            if (s.m_skillType == Skills.SkillType.Pickaxes && s.m_damages.m_pickaxe > 0f)
            {
                slot = GearSlot.Pickaxe;
                return true;
            }
            // One-handed only: battleaxes are weapons that happen to chop.
            if (s.m_skillType == Skills.SkillType.Axes && s.m_damages.m_chop > 0f
                && s.m_itemType == ItemDrop.ItemData.ItemType.OneHandedWeapon)
            {
                slot = GearSlot.Axe;
                return true;
            }
            return false;
        }

        /// <summary>Tools: tool tier first, then chop or pickaxe damage. Clothing: armour.</summary>
        public static float Score(GearSlot slot, ItemDrop.ItemData item, int quality)
        {
            switch (slot)
            {
                case GearSlot.Axe: return item.m_shared.m_toolTier * 10000f + item.GetDamage(quality, Game.m_worldLevel).m_chop;
                case GearSlot.Pickaxe: return item.m_shared.m_toolTier * 10000f + item.GetDamage(quality, Game.m_worldLevel).m_pickaxe;
                default: return item.GetArmor(quality, Game.m_worldLevel);
            }
        }

        /// <summary>Whether the NPC would rather use this item than what it has.</summary>
        public bool IsBetter(ItemDrop.ItemData item, out GearSlot slot)
        {
            return TrySlot(item, out slot) && Crafting.IsSlotEnabled(slot) && !IsBroken(item)
                && Score(slot, item, item.m_quality) > CurrentScore(slot) + 0.01f;
        }

        private static bool IsBroken(ItemDrop.ItemData item) => item.m_shared.m_useDurability && item.m_durability <= 0f;

        /// <summary>Equipment is carried as real items; everything else by name and count.</summary>
        public static bool IsEquipment(ItemDrop.ItemData item) => item.m_shared.m_maxStackSize <= 1 && item.IsEquipable();

        /// <summary>
        /// Takes over an item that is in no inventory: uses it when it is better than the current one, else adds it to
        /// the loot. Returns false when there was no room. <paramref name="used"/> tells which of the two happened.
        /// </summary>
        public bool Take(ItemDrop.ItemData item, out bool used)
        {
            used = false;
            item.m_equipped = false;
            if (IsBetter(item, out GearSlot slot) && _humanoid.GetInventory().AddItem(item))
            {
                used = true;
                Use(slot, item);
                return true;
            }
            if (!Loot.AddItem(item))
            {
                return false;
            }
            SaveLoot();
            return true;
        }

        /// <summary>Makes a new item, as crafting does, and uses it. False when the body has no room for it.</summary>
        public bool Make(GearSlot slot, string prefab, int quality, string maker)
        {
            ItemDrop.ItemData item = _humanoid.GetInventory().AddItem(prefab, 1, quality, 0, maker.GetStableHashCode(), maker, false);
            if (item == null)
            {
                return false;
            }
            Use(slot, item);
            return true;
        }

        /// <summary>Raises the quality of the owned item, which vanilla crafting also repairs.</summary>
        public void Upgrade(GearSlot slot, int quality)
        {
            ItemDrop.ItemData item = _owned[(int)slot];
            item.m_quality = quality;
            item.m_durability = item.GetMaxDurability();
            SaveGear();
        }

        /// <summary>Starts using an item already in the body's inventory; the one it replaces goes to the stockpile.</summary>
        private void Use(GearSlot slot, ItemDrop.ItemData item)
        {
            ItemDrop.ItemData old = _owned[(int)slot];
            _owned[(int)slot] = item;
            if (old != null)
            {
                _humanoid.UnequipItem(old, false);
                _humanoid.GetInventory().RemoveItem(old);
                old.m_equipped = false;
                if (!Loot.AddItem(old))
                {
                    ItemDrop.DropItem(old, 1, _humanoid.transform.position + Vector3.up, Quaternion.identity);
                }
                SaveLoot();
            }
            WearIfClothing(slot, item);
            SaveGear();
        }

        private void WearIfClothing(GearSlot slot, ItemDrop.ItemData item)
        {
            // Tools are equipped when a job needs them.
            if (slot != GearSlot.Axe && slot != GearSlot.Pickaxe && !_humanoid.EquipItem(item, false))
            {
                Jotunn.Logger.LogError($"[npc {_zdo.m_uid}] could not wear '{Name(item)}'");
            }
        }

        /// <summary>Total armour worn. Vanilla only counts armour for players, so the damage patch applies it.</summary>
        public static float Armor(Humanoid h)
        {
            float a = 0f;
            foreach (ItemDrop.ItemData item in new[] { h.m_chestItem, h.m_legItem, h.m_helmetItem, h.m_shoulderItem })
            {
                a += item != null ? item.GetArmor() : 0f;
            }
            return a;
        }

        private void SaveGear()
        {
            Inventory inv = NewInventory();
            foreach (ItemDrop.ItemData item in _owned)
            {
                if (item != null)
                {
                    // A clone: adding an item to an inventory changes its grid position.
                    inv.AddItem(item.Clone());
                }
            }
            Write(_zdo, GearVar, inv);
        }

        public void SaveLoot() => Write(_zdo, LootVar, Loot);

        private static void Write(ZDO zdo, string field, Inventory inv)
        {
            var pkg = new ZPackage();
            inv.Save(pkg);
            zdo.Set(field, pkg.GetArray());
        }

        private static void Read(ZDO zdo, string field, Inventory inv)
        {
            byte[] data = zdo.GetByteArray(field, null);
            if (data != null && data.Length > 0)
            {
                inv.Load(new ZPackage(data));
            }
        }

        public static string Name(ItemDrop.ItemData item) => item.m_dropPrefab != null ? item.m_dropPrefab.name : item.m_shared.m_name;

        /// <summary>
        /// Drops everything a dying NPC owns or carries, as a player's death leaves their things behind. The starter tools
        /// and clothes came from nowhere and are not dropped. Reads the ZDO, so it works for every role.
        /// </summary>
        public static int DropBelongings(ZDO zdo, Vector3 pos)
        {
            int n = 0;
            foreach (KeyValuePair<string, int> kv in GathererBrain.ParseTargets(zdo.GetString(NpcVars.Carried, "")))
            {
                GameObject prefab = ZNetScene.instance.GetPrefab(kv.Key);
                ItemDrop drop = prefab != null ? prefab.GetComponent<ItemDrop>() : null;
                if (drop != null && kv.Value > 0)
                {
                    Stockpile.DropOnGround(pos, prefab, drop, kv.Value);
                    n += kv.Value;
                }
            }
            foreach (string field in new[] { GearVar, LootVar })
            {
                Inventory inv = NewInventory();
                Read(zdo, field, inv);
                foreach (ItemDrop.ItemData item in inv.GetAllItems())
                {
                    item.m_equipped = false;
                    Stockpile.DropOnGround(pos, item);
                    n++;
                }
                zdo.Set(field, new byte[0]);
            }
            zdo.Set(NpcVars.Carried, "");
            return n;
        }
    }
}
