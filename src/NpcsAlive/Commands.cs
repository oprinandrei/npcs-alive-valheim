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
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_spawn", "na_spawn [n] [gatherer|builder] - spawn n NPCs here (default 1 gatherer); this zone becomes an anchor; negative n removes that many of the role, nearest first"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_stats", "na_stats - NPC count, update time and memory on the server"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_clear", "na_clear - delete all test NPCs and anchors"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_village",
                "na_village | na_village preview village | preview [count] | preview stairs | preview clear - village plan for this zone; debug previews"));
            CommandManager.Instance.AddConsoleCommand(new ServerCommand("na_anchors", "na_anchors - list anchors and your distance to each"));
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
                    int n = 1;
                    string role = Gatherer.RoleName;
                    for (int a = 1; a < args.Length; a++)
                    {
                        if (args[a] == Gatherer.RoleName || args[a] == Builder.RoleName)
                        {
                            role = args[a];
                        }
                        else if (!int.TryParse(args[a], out n))
                        {
                            Reply(sender, "Usage: na_spawn [n] [gatherer|builder]");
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
                case "na_anchors":
                    var lines = new List<string>();
                    foreach (Vector3 a in Simulation.Anchors.Points)
                    {
                        lines.Add($"{Simulation.Anchors.Fmt(a)} {Vector3.Distance(a, pos):0} m");
                    }
                    Reply(sender, lines.Count == 0 ? "No anchors." : string.Join("; ", lines));
                    break;
            }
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
