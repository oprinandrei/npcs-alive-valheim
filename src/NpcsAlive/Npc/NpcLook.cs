using System.Collections.Generic;
using HarmonyLib;
using NpcsAlive.Village;
using UnityEngine;

namespace NpcsAlive.Npc
{
    /// <summary>
    /// Makes NPCs look like living people. The default body, FallenWarrior, has the player's meshes, skeleton and
    /// animations but an undead skin, glow and smoke. The server picks each NPC's body type, hair, colours and
    /// clothes once and saves them in the vanilla fields every game reads (<see cref="Apply"/>); each game running
    /// the mod also swaps in the player's skin and removes the effects (<see cref="MakeHuman"/>). Without the mod,
    /// a player sees the same people with the FallenWarrior's skin.
    /// </summary>
    internal static class NpcLook
    {
        /// <summary>True while the server instantiates a new NPC, whose ZDO is not marked as one yet.</summary>
        public static bool Spawning;

        private static readonly Color[] HairColors =
        {
            new Color(0.90f, 0.68f, 0.40f), // blond
            new Color(0.70f, 0.48f, 0.27f), // dark blond
            new Color(0.45f, 0.29f, 0.17f), // brown
            new Color(0.23f, 0.15f, 0.10f), // dark brown
            new Color(0.10f, 0.08f, 0.07f), // black
            new Color(0.65f, 0.28f, 0.12f), // red
            new Color(0.60f, 0.58f, 0.55f), // grey
        };

        private static readonly Color LightSkin = new Color(1f, 1f, 1f);
        private static readonly Color DarkSkin = new Color(0.55f, 0.42f, 0.35f);

        /// <summary>Server: gives the NPC its saved look, choosing one first if it has none. Needs its name.</summary>
        public static void Apply(CreatureBody body)
        {
            VisEquipment vis = body.Character.GetComponent<VisEquipment>();
            if (vis == null || !vis.m_isPlayer)
            {
                return;
            }
            ZDO zdo = body.Zdo;
            string clothes = zdo.GetString(NpcVars.Clothes, "");
            if (clothes.Length == 0)
            {
                bool female = NorwegianNames.IsFemale(zdo.GetString(NpcVars.Name, ""));
                // Written to the ZDO rather than through VisEquipment's setters, which skip a value equal to their
                // own field; the random look the creature gave itself in Awake is replaced.
                zdo.Set(ZDOVars.s_modelIndex, female ? 1 : 0);
                if (vis.m_hairPrefabCount > 0)
                {
                    zdo.Set(ZDOVars.s_hairItem, (vis.m_hairPrefabPrefix + Random.Range(1, vis.m_hairPrefabCount + 1)).GetStableHashCode());
                }
                bool beard = !female && vis.m_beardPrefabCount > 0 && Random.value < Config.BeardChance.Value;
                zdo.Set(ZDOVars.s_beardItem, beard ? (vis.m_beardPrefabPrefix + Random.Range(1, vis.m_beardPrefabCount + 1)).GetStableHashCode() : 0);
                // Stops the creature from giving itself a beard on the next load.
                zdo.Set(ZDOVars.s_noBeard, !beard);
                zdo.Set(ZDOVars.s_hairColor, Utils.ColorToVec3(HairColors[Random.Range(0, HairColors.Length)] * Random.Range(0.85f, 1.1f)));
                // Squared: mostly light skin, some darker.
                float dark = Random.value * Random.value;
                zdo.Set(ZDOVars.s_skinColor, Utils.ColorToVec3(Color.Lerp(LightSkin, DarkSkin, dark)));
                clothes = Pick(female ? Config.FemaleClothes.Value : Config.MaleClothes.Value) + "," + Pick(Config.LegClothes.Value);
                zdo.Set(NpcVars.Clothes, clothes);
            }
            // Creatures do not save their inventory, so clothes are put on again after each load, like the tools.
            foreach (string item in clothes.Split(','))
            {
                if (item.Length > 0 && !body.Wear(item))
                {
                    Jotunn.Logger.LogError($"[npc {zdo.m_uid}] could not wear '{item}'");
                }
            }
        }

        private static string Pick(string list)
        {
            var items = new List<string>();
            foreach (string s in list.Split(','))
            {
                if (s.Trim().Length > 0)
                {
                    items.Add(s.Trim());
                }
            }
            return items.Count > 0 ? items[Random.Range(0, items.Count)] : "";
        }

        /// <summary>Every game: the player's skin instead of the undead one, no glow or smoke, solid to other characters.</summary>
        private static void MakeHuman(VisEquipment vis)
        {
            // The look is saved; without this, the creature picks a new body type each time it loads.
            vis.m_randomModelIndex = false;
            GameObject playerPrefab = ZNetScene.instance.GetPrefab("Player");
            VisEquipment player = playerPrefab != null ? playerPrefab.GetComponent<VisEquipment>() : null;
            if (player == null || vis.m_bodyModel == null)
            {
                return;
            }
            vis.m_models = player.m_models;
            vis.m_bodyModel.sharedMaterials = player.m_bodyModel.sharedMaterials;
            vis.m_overrideHairMaterial = player.m_overrideHairMaterial;
            vis.m_disableHairShadows = player.m_disableHairShadows;
            foreach (ParticleSystem p in vis.GetComponentsInChildren<ParticleSystem>(true))
            {
                p.gameObject.SetActive(false);
            }
            foreach (Light l in vis.GetComponentsInChildren<Light>(true))
            {
                l.gameObject.SetActive(false);
            }
            // FallenWarrior is on the ghost layer, which other characters walk through.
            vis.gameObject.layer = LayerMask.NameToLayer("character");
        }

        /// <summary>Before Awake, which reads the materials and body types swapped here.</summary>
        [HarmonyPatch(typeof(VisEquipment), nameof(VisEquipment.Awake))]
        private static class VisEquipmentAwakePatch
        {
            private static void Prefix(VisEquipment __instance)
            {
                if (__instance.m_isPlayer && ZNetScene.instance != null
                    && (Spawning || NpcCheck.IsNpc(__instance.GetComponent<ZNetView>())))
                {
                    MakeHuman(__instance);
                }
            }
        }

        /// <summary>NPCs do not speak the creature's lines.</summary>
        [HarmonyPatch(typeof(NpcTalk), nameof(NpcTalk.Start))]
        private static class NpcTalkStartPatch
        {
            private static bool Prefix(NpcTalk __instance)
            {
                if (!NpcCheck.IsNpc(__instance.GetComponent<ZNetView>()))
                {
                    return true;
                }
                __instance.enabled = false;
                return false;
            }
        }
    }
}
