using HarmonyLib;

namespace NpcsAlive.Npc
{
    internal static class NpcCheck
    {
        /// <summary>Whether <paramref name="view"/> is one of our NPCs; works on the server and on clients.</summary>
        public static bool IsNpc(ZNetView view)
        {
            return view != null && view.IsValid() && view.GetZDO().GetBool(NpcVars.IsNpc);
        }
    }

    /// <summary>
    /// NPCs do not get the creature's default weapons and armour: the server gives them their tool instead.
    /// Without this, Humanoid.Start equips a sword and shield one frame after the axe, and the next decision
    /// swaps them back, so players' games see the equipment change several times right after a spawn.
    /// </summary>
    [HarmonyPatch(typeof(Humanoid), nameof(Humanoid.GiveDefaultItems))]
    internal static class GiveDefaultItemsPatch
    {
        private static bool Prefix(Humanoid __instance)
        {
            return !NpcCheck.IsNpc(__instance.m_nview);
        }
    }

    /// <summary>
    /// Logs every hit an NPC takes on the server (to find out what kills them) and, if configured, ignores
    /// impacts: falling trees and rolling logs, which hit the NPC that just cut them. Applies worn armour, which
    /// vanilla does only for players.
    /// </summary>
    [HarmonyPatch(typeof(Character), nameof(Character.RPC_Damage))]
    internal static class NpcDamagePatch
    {
        private static bool Prefix(Character __instance, HitData hit)
        {
            ZNetView view = __instance.m_nview;
            if (!view.IsOwner() || !NpcCheck.IsNpc(view))
            {
                return true;
            }
            Character attacker = hit.GetAttacker();
            // Falling trees hit as Tree, rolling logs as Impact.
            bool ignore = (hit.m_hitType == HitData.HitType.Tree || hit.m_hitType == HitData.HitType.Impact) && Config.IgnoreImpactDamage.Value;
            float armor = !ignore && __instance is Humanoid h ? Gear.Armor(h) : 0f;
            Jotunn.Logger.LogInfo(
                $"[npc {view.GetZDO().m_uid}] hit: {hit.m_hitType} {hit.GetTotalDamage():0.0} dmg from " +
                $"{(attacker != null ? attacker.name : "nothing")}, health {__instance.GetHealth():0.0}/{__instance.GetMaxHealth():0}, armor {armor:0}" +
                (ignore ? " (ignored)" : ""));
            if (ignore)
            {
                NpcManager.Instance.ImpactsIgnored++;
            }
            else if (armor > 0f)
            {
                hit.ApplyArmor(armor);
            }
            return !ignore;
        }
    }

    [HarmonyPatch(typeof(Character), nameof(Character.OnDeath))]
    internal static class NpcDeathPatch
    {
        private static void Prefix(Character __instance)
        {
            ZNetView view = __instance.m_nview;
            if (view != null && view.IsOwner() && NpcCheck.IsNpc(view))
            {
                NpcManager.Instance.Deaths++;
                Jotunn.Logger.LogWarning($"[npc {view.GetZDO().m_uid} {view.GetZDO().GetString(NpcVars.Name, "")}] died at {Simulation.Anchors.Fmt(__instance.transform.position)}");
                if (Config.DropOnDeath.Value)
                {
                    int dropped = Gear.DropBelongings(view.GetZDO(), __instance.transform.position);
                    Jotunn.Logger.LogInfo($"[npc {view.GetZDO().m_uid}] left {dropped} items behind");
                }
            }
        }
    }
}
