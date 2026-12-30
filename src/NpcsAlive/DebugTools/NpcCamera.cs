using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NpcsAlive.Npc;
using UnityEngine;

namespace NpcsAlive.DebugTools
{
    /// <summary>
    /// Debug camera, on the client: follows one NPC, wherever it is. Left and right arrows switch NPC, up and down
    /// zoom. While watching, the client's reference position is the NPC's, so the server sends that area and the
    /// client loads it; the player is frozen in place meanwhile, because the ground under it unloads.
    /// </summary>
    internal sealed class NpcCamera : MonoBehaviour
    {
        private const string ListRequestRpc = "NpcsAlive_NpcListRequest";
        private const string ListRpc = "NpcsAlive_NpcList";
        private const float ListRefreshSeconds = 1f;

        public static NpcCamera Instance { get; private set; }

        private struct Entry
        {
            public ZDOID Id;
            public Vector3 Position;
        }

        private readonly List<Entry> _npcs = new List<Entry>();
        private bool _watching;
        private bool _releasing;
        private int _index;
        private ZDOID _current = ZDOID.None;
        private float _listTimer;
        private float _distance = 8f;
        private Vector3 _camPos;
        private Vector3 _focus;
        private Vector3 _frozenAt;

        public bool Watching => _watching;

        /// <summary>Where the camera looks; the client's reference position while watching.</summary>
        public Vector3 Focus => _focus;

        private void Awake()
        {
            Instance = this;
        }

        public static void AddConsoleCommand()
        {
            CommandManager.Instance.AddConsoleCommand(new WatchCommand());
        }

        public static void RegisterRpcs()
        {
            ZRoutedRpc.instance.Register<int>(ListRequestRpc, OnListRequest);
            ZRoutedRpc.instance.Register<ZPackage>(ListRpc, OnList);
        }

        /// <summary>Server: sends every saved NPC's id and position to the client that asked.</summary>
        private static void OnListRequest(long sender, int unused)
        {
            if (!ZNet.instance.IsServer() || NpcManager.Instance == null)
            {
                return;
            }
            List<ZDO> zdos = NpcManager.FindNpcZdos();
            zdos.Sort((a, b) => a.m_uid.ID.CompareTo(b.m_uid.ID));
            var pkg = new ZPackage();
            pkg.Write(zdos.Count);
            foreach (ZDO zdo in zdos)
            {
                pkg.Write(zdo.m_uid);
                pkg.Write(zdo.GetPosition());
            }
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, ListRpc, pkg);
        }

        private static void OnList(long sender, ZPackage pkg)
        {
            NpcCamera cam = Instance;
            if (cam == null)
            {
                return;
            }
            cam._npcs.Clear();
            int n = pkg.ReadInt();
            for (int i = 0; i < n; i++)
            {
                cam._npcs.Add(new Entry { Id = pkg.ReadZDOID(), Position = pkg.ReadVector3() });
            }
            // Stay on the same NPC when the list changes order or size.
            int found = cam._npcs.FindIndex(e => e.Id == cam._current);
            cam._index = found >= 0 ? found : Mathf.Clamp(cam._index, 0, Mathf.Max(0, cam._npcs.Count - 1));
            if (cam._npcs.Count > 0)
            {
                cam._current = cam._npcs[cam._index].Id;
            }
        }

        private void Start(Player player)
        {
            _watching = true;
            _releasing = false;
            _frozenAt = player.transform.position;
            _focus = _frozenAt;
            _camPos = GameCamera.instance != null ? GameCamera.instance.transform.position : _focus;
            _listTimer = 0f;
            Freeze(player, true);
            Print("Watching NPCs: left/right arrow to switch, up/down to zoom, na_watch to stop.");
        }

        private void Stop(Player player)
        {
            _watching = false;
            // The player stays frozen until the ground under it has loaded again.
            _releasing = player != null;
            Print("Stopped watching.");
        }

        private static void Freeze(Player player, bool on)
        {
            Rigidbody body = player.m_body;
            if (body != null)
            {
                body.linearVelocity = Vector3.zero;
                body.isKinematic = on;
            }
        }

        private void Update()
        {
            Player player = Player.m_localPlayer;
            if (_watching && (player == null || ZNet.instance == null))
            {
                _watching = false;
                _npcs.Clear();
                return;
            }
            if (_releasing)
            {
                if (player == null)
                {
                    _releasing = false;
                }
                else
                {
                    player.transform.position = _frozenAt;
                    if (ZoneSystem.instance.IsZoneLoaded(_frozenAt))
                    {
                        Freeze(player, false);
                        _releasing = false;
                    }
                }
            }
            if (!_watching)
            {
                return;
            }
            // Keep the player where it was: the ground under it is not loaded while watching.
            player.transform.position = _frozenAt;

            _listTimer -= Time.unscaledDeltaTime;
            if (_listTimer <= 0f)
            {
                _listTimer = ListRefreshSeconds;
                ZRoutedRpc.instance.InvokeRoutedRPC(ListRequestRpc, 0);
            }
            if (!Console.IsVisible() && !Chat.instance.HasFocus())
            {
                if (ZInput.GetKeyDown(KeyCode.RightArrow))
                {
                    Switch(1);
                }
                if (ZInput.GetKeyDown(KeyCode.LeftArrow))
                {
                    Switch(-1);
                }
                if (ZInput.GetKey(KeyCode.UpArrow))
                {
                    _distance = Mathf.Max(2f, _distance - 10f * Time.unscaledDeltaTime);
                }
                if (ZInput.GetKey(KeyCode.DownArrow))
                {
                    _distance = Mathf.Min(40f, _distance + 10f * Time.unscaledDeltaTime);
                }
            }
        }

        private void Switch(int step)
        {
            if (_npcs.Count == 0)
            {
                Print("No NPCs yet.");
                return;
            }
            _index = ((_index + step) % _npcs.Count + _npcs.Count) % _npcs.Count;
            _current = _npcs[_index].Id;
            Entry e = _npcs[_index];
            Message($"NPC {_index + 1}/{_npcs.Count}  {e.Id}  at {Simulation.Anchors.Fmt(e.Position)}");
            // Jump rather than glide across the map.
            _camPos = e.Position + Vector3.up * 3f - Vector3.forward * _distance;
        }

        /// <summary>Places the camera behind the watched NPC. Runs after the game's own camera update.</summary>
        public void UpdateCamera(Transform cam)
        {
            if (!_watching || _npcs.Count == 0)
            {
                return;
            }
            Entry e = _npcs[Mathf.Clamp(_index, 0, _npcs.Count - 1)];
            // The loaded body moves smoothly; the server's list only once a second.
            ZDO zdo = ZDOMan.instance.GetZDO(e.Id);
            ZNetView view = zdo != null ? ZNetScene.instance.FindInstance(zdo) : null;
            Vector3 target = view != null ? view.transform.position : e.Position;
            Vector3 forward = view != null ? view.transform.forward : Vector3.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f)
            {
                forward = Vector3.forward;
            }
            _focus = target;
            Vector3 wanted = target + Vector3.up * (1.5f + _distance * 0.4f) - forward.normalized * _distance;
            float t = 1f - Mathf.Exp(-4f * Time.unscaledDeltaTime);
            _camPos = Vector3.Lerp(_camPos, wanted, t);
            cam.position = _camPos;
            cam.rotation = Quaternion.LookRotation(target + Vector3.up * 1.2f - _camPos);
        }

        private static void Print(string text)
        {
            if (Console.instance != null)
            {
                Console.instance.Print("[NPCs Alive] " + text);
            }
        }

        private static void Message(string text)
        {
            if (MessageHud.instance != null)
            {
                MessageHud.instance.ShowMessage(MessageHud.MessageType.TopLeft, text);
            }
        }

        private sealed class WatchCommand : ConsoleCommand
        {
            public override string Name => "na_watch";
            public override string Help => "na_watch - camera follows an NPC; left/right arrow to switch, up/down to zoom; again to stop";

            public override void Run(string[] args)
            {
                Player player = Player.m_localPlayer;
                NpcCamera cam = Instance;
                if (player == null || ZRoutedRpc.instance == null || cam == null)
                {
                    Console.instance.Print("Join a world first.");
                    return;
                }
                if (cam._watching)
                {
                    cam.Stop(player);
                }
                else
                {
                    cam.Start(player);
                }
            }
        }

        [HarmonyPatch(typeof(GameCamera), "LateUpdate")]
        private static class CameraPatch
        {
            private static void Postfix(GameCamera __instance)
            {
                if (Instance != null)
                {
                    Instance.UpdateCamera(__instance.transform);
                }
            }
        }

        /// <summary>While watching, the area around the NPC is loaded instead of the area around the player.</summary>
        [HarmonyPatch(typeof(ZNet), nameof(ZNet.SetReferencePosition))]
        private static class ReferencePositionPatch
        {
            private static void Prefix(ref Vector3 pos)
            {
                if (Instance != null && Instance._watching && ZNet.instance != null && !ZNet.instance.IsServer())
                {
                    pos = Instance._focus;
                }
            }
        }

        [HarmonyPatch(typeof(Game), nameof(Game.Start))]
        private static class GameStartPatch
        {
            private static void Postfix() => RegisterRpcs();
        }
    }
}
