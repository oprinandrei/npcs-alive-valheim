using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NpcsAlive.Npc;
using UnityEngine;

namespace NpcsAlive
{
    /// <summary>
    /// Console commands typed in the game client (F5). They run on the server, so the player's game needs the
    /// mod too: the client sends the command and its position, the server replies with text.
    /// </summary>
    internal static class Commands
    {
        private const string CmdRpc = "NpcsAlive_Cmd";
        private const string ReplyRpc = "NpcsAlive_Reply";

        public static void AddConsoleCommands()
        {
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_spawn", "na_spawn [n] [gatherer|builder|crafter] | na_spawn reset - spawn n NPCs here (default 1 gatherer); this zone becomes an anchor; negative n removes that many of the role, nearest first; reset replaces every NPC of this anchor with a fresh one of the same role"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_stats", "na_stats - NPC count, update time and memory on the server"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_speed",
                "na_speed [x] - NPCs work x times faster (1 = normal, up to MaxWorkMultiplier); the rest of the world keeps normal speed; no x shows it"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_clear", "na_clear - delete all test NPCs and anchors"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_village",
                "na_village | na_village preview village | preview [count] | preview stairs | preview clear - village plan for this zone; debug previews"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_anchors",
                "na_anchors | na_anchors add | na_anchors remove [number] - list anchors with their NPCs; make this zone one; remove one without NPCs (default the nearest)"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_move",
                "na_move [n] [gatherer|builder|crafter] - move the n nearest NPCs (default all) here with all they own; this zone becomes their anchor"));
        }

        public static void RegisterRpcs()
        {
            ZRoutedRpc.instance.Register<string, Vector3>(CmdRpc, OnCommand);
            ZRoutedRpc.instance.Register<string>(ReplyRpc, OnReply);
        }

        public static void Reply(long target, string text)
        {
            if (target == 0L || target == ZDOMan.GetSessionID())
            {
                Jotunn.Logger.LogInfo("[cmd] " + text);
                return;
            }
            Jotunn.Logger.LogInfo($"[cmd] reply to {target}: {text.Length} chars");
            ZRoutedRpc.instance.InvokeRoutedRPC(target, ReplyRpc, text);
        }

        private static void OnReply(long sender, string text)
        {
            // Logged before printing, so the log shows how far a reply got if printing fails.
            Jotunn.Logger.LogInfo($"[reply] received {text.Length} chars: {text}");
            if (Console.instance == null)
            {
                return;
            }
            // Short lines: one long line is the only difference between na_stats and the other replies.
            foreach (string line in Wrap(text, 80))
            {
                Console.instance.Print("[NPCs Alive] " + line);
            }
            Jotunn.Logger.LogInfo("[reply] printed");
        }

        private static IEnumerable<string> Wrap(string text, int width)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string word in text.Split(' '))
            {
                if (sb.Length > 0 && sb.Length + 1 + word.Length > width)
                {
                    yield return sb.ToString();
                    sb.Clear();
                }
                if (sb.Length > 0)
                {
                    sb.Append(' ');
                }
                sb.Append(word);
            }
            if (sb.Length > 0)
            {
                yield return sb.ToString();
            }
        }

        private static void OnCommand(long sender, string line, Vector3 pos)
        {
            if (!ZNet.instance.IsServer())
            {
                return;
            }
            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            string host = peer?.m_socket?.GetHostName() ?? "local";
            if (Config.RequireAdmin.Value && peer != null && !ZNet.instance.IsAdmin(host))
            {
                Reply(sender, "Denied: not an admin on the server.");
                return;
            }
            Jotunn.Logger.LogInfo($"[cmd] {line} from {host} at {Simulation.Anchors.Fmt(pos)}");
            // Extra spaces, such as a trailing one, are not arguments.
            string[] args = line.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            NpcManager mgr = NpcManager.Instance;
            switch (args[0])
            {
                case "na_spawn":
                    if (args.Length == 2 && args[1] == "reset")
                    {
                        Dictionary<string, int> reset = mgr.ResetAnchor(pos, sender);
                        Reply(sender, reset == null
                            ? "This zone is no anchor: stand in a zone where NPCs live (see na_anchors)."
                            : reset.Count == 0
                                ? "No NPCs live at this anchor."
                                : $"Deleted the NPCs of this anchor; spawning {NpcManager.RolesText(reset)} fresh at its centre once it is loaded.");
                        break;
                    }
                    int n = 1;
                    string role = Gatherer.RoleName;
                    for (int a = 1; a < args.Length; a++)
                    {
                        if (IsRole(args[a]))
                        {
                            role = args[a];
                        }
                        else if (!int.TryParse(args[a], out n))
                        {
                            Reply(sender, "Usage: na_spawn [n] [gatherer|builder|crafter] | na_spawn reset");
                            return;
                        }
                    }
                    if (n < 0)
                    {
                        int removed = mgr.Remove(pos, -n, role);
                        Reply(sender, $"Removed {removed} {role}{(removed == 1 ? "" : "s")} (nearest first); NPCs now {mgr.CountAll()}");
                        break;
                    }
                    n = Mathf.Clamp(n, 1, Config.MaxSpawnPerCommand.Value);
                    mgr.RequestSpawn(pos, n, sender, role);
                    Reply(sender, $"Spawning {n} {role}{(n > 1 ? "s" : "")} once the zone is loaded on the server.");
                    break;
                case "na_stats":
                    Reply(sender, mgr.StatsLine());
                    break;
                case "na_speed":
                    if (args.Length > 1)
                    {
                        string v = args[1].TrimStart('x', 'X');
                        if (!float.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float speed) || speed <= 0f)
                        {
                            Reply(sender, "Usage: na_speed [x], e.g. na_speed 4 (1 = normal)");
                            break;
                        }
                        NpcWork.Set(speed);
                        Jotunn.Logger.LogInfo($"[speed] NPC work x{NpcWork.Multiplier:0.##}, movement x{NpcWork.Move:0.##}");
                    }
                    Reply(sender, $"NPC work x{NpcWork.Multiplier:0.##}, movement x{NpcWork.Move:0.##} (max x{Config.MaxWorkMultiplier.Value:0.##} and x{Config.MaxMoveMultiplier.Value:0.##}); the world keeps normal speed. Resets to x1 when the server restarts.");
                    break;
                case "na_clear":
                    Reply(sender, $"Deleted {mgr.ClearAll()} NPCs and all anchors.");
                    break;
                case "na_village":
                    if (args.Length == 1)
                    {
                        VillageProgress vp = VillageProgress.For(pos);
                        Reply(sender, VillageSite.Summary(vp.Plan) + " " + vp.ProgressText() + " To place it all now: na_village preview village");
                    }
                    else if (args.Length >= 3 && args[1] == "preview" && (args[2] == "village" || args[2] == "upgraded"))
                    {
                        Reply(sender, VillageSite.PreviewVillage(pos, args[2] == "upgraded"));
                    }
                    else if (args.Length >= 3 && args[1] == "preview" && args[2] == "clear")
                    {
                        Reply(sender, $"Removed {VillageBuild.ClearPreview()} preview pieces.");
                    }
                    else if (args.Length >= 3 && args[1] == "preview" && args[2] == "stairs")
                    {
                        Reply(sender, VillageBuild.PreviewStairs(pos));
                    }
                    else if (args.Length >= 2 && args[1] == "preview")
                    {
                        int count = 4;
                        if (args.Length > 2 && !int.TryParse(args[2], out count))
                        {
                            Reply(sender, "Usage: na_village preview [count 1-10] | na_village preview clear");
                            return;
                        }
                        Reply(sender, VillageBuild.PreviewHouses(pos, Mathf.Clamp(count, 1, 10)));
                    }
                    else
                    {
                        Reply(sender, "Usage: na_village preview [count 1-10] | na_village preview clear");
                    }
                    break;
                case "na_move":
                    int moving = 0;
                    string who = null;
                    for (int a = 1; a < args.Length; a++)
                    {
                        if (IsRole(args[a]))
                        {
                            who = args[a];
                        }
                        else if (!int.TryParse(args[a], out moving) || moving < 1)
                        {
                            Reply(sender, "Usage: na_move [n] [gatherer|builder|crafter]");
                            return;
                        }
                    }
                    int moved = mgr.RequestMove(pos, moving, who, sender);
                    Reply(sender, moved == 0
                        ? $"No {who ?? "NPC"}s to move: none live outside this zone."
                        : $"Moving {moved} NPCs here once the zone is loaded on the server. Their old chests and buildings stay behind.");
                    break;
                case "na_anchors":
                    OnAnchors(sender, args, pos);
                    break;
            }
        }

        private static bool IsRole(string s) => s == Gatherer.RoleName || s == Builder.RoleName || s == Crafter.RoleName;

        private static void OnAnchors(long sender, string[] args, Vector3 pos)
        {
            IReadOnlyList<Vector3> points = Simulation.Anchors.Points;
            if (args.Length == 1)
            {
                var lines = new List<string>();
                for (int i = 0; i < points.Count; i++)
                {
                    lines.Add($"#{i + 1} {Simulation.Anchors.Fmt(points[i])} {Vector3.Distance(points[i], pos):0} m, {NpcManager.Instance.Residents(points[i])} NPCs");
                }
                Reply(sender, lines.Count == 0 ? "No anchors." : string.Join("; ", lines));
                return;
            }
            if (args[1] == "add" && args.Length == 2)
            {
                Reply(sender, Simulation.Anchors.Add(pos)
                    ? "This zone is now an anchor. It is only saved once NPCs live here (na_spawn or na_move)."
                    : "This zone already is an anchor.");
                return;
            }
            int number = 0;
            if (args[1] != "remove" || args.Length > 3 || (args.Length == 3 && !int.TryParse(args[2], out number)))
            {
                Reply(sender, "Usage: na_anchors | na_anchors add | na_anchors remove [number]");
                return;
            }
            int index = args.Length == 3 ? number - 1 : Simulation.Anchors.Nearest(pos);
            if (index < 0 || index >= points.Count)
            {
                Reply(sender, points.Count == 0 ? "No anchors." : $"No anchor #{number}; there are {points.Count}.");
                return;
            }
            Vector3 anchor = points[index];
            int residents = NpcManager.Instance.Residents(anchor);
            if (residents > 0)
            {
                Reply(sender, $"Anchor #{index + 1} at {Simulation.Anchors.Fmt(anchor)} has {residents} NPCs. Move them with na_move from their new place, or remove them with na_spawn -n [role], then try again.");
                return;
            }
            Simulation.Anchors.RemoveAt(index);
            Reply(sender, $"Removed anchor #{index + 1} at {Simulation.Anchors.Fmt(anchor)}. Buildings and chests there stay.");
        }

        private sealed class ServerCommand : ConsoleCommand
        {
            private readonly string _name;
            private readonly string _help;

            public ServerCommand(string name, string help)
            {
                _name = name;
                _help = help;
            }

            public override string Name => _name;
            public override string Help => _help;

            public override void Run(string[] args)
            {
                if (Player.m_localPlayer == null || ZRoutedRpc.instance == null)
                {
                    Console.instance.Print("Join a world first.");
                    return;
                }
                string line = args.Length == 0 ? _name : _name + " " + string.Join(" ", args);
                Jotunn.Logger.LogInfo($"[cmd] sending {line}");
                ZRoutedRpc.instance.InvokeRoutedRPC(CmdRpc, line, Player.m_localPlayer.transform.position);
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Start))]
        private static class GameStartPatch
        {
            private static void Postfix() => RegisterRpcs();
        }
    }
}
