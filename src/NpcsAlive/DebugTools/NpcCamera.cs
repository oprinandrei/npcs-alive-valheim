using System.Collections.Generic;
using HarmonyLib;
using Jotunn.Entities;
using Jotunn.Managers;
using NpcsAlive.Npc;
using UnityEngine;

namespace NpcsAlive.DebugTools
{
    /// <summary>
    /// Debug camera, on the client: follows one NPC, wherever it is. Left and right arrows switch NPC, the mouse orbits,
    /// the wheel or up and down zoom. While watching, the client's reference position is the NPC's, so the server sends that area and the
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
            public string Name;
            public string Role;
            public string Job;
        }

        private readonly List<Entry> _npcs = new List<Entry>();
        private bool _watching;
        private bool _releasing;
        private int _index;
        private ZDOID _current = ZDOID.None;
        private float _listTimer;
        private float _distance = 8f;
        private float _yaw;
        private float _pitch = 25f;
        private Vector3 _smoothFocus;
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
                pkg.Write(zdo.GetString(NpcVars.Name, ""));
                pkg.Write(NpcManager.RoleTitle(zdo.GetString(NpcVars.Role, Gatherer.RoleName)));
                pkg.Write(NpcManager.Instance.JobOf(zdo) ?? "");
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
                cam._npcs.Add(new Entry
                {
                    Id = pkg.ReadZDOID(), Position = pkg.ReadVector3(), Name = pkg.ReadString(), Role = pkg.ReadString(), Job = pkg.ReadString(),
                });
            }
            // Stay on the same NPC when the list changes order or size.
            int found = cam._npcs.FindIndex(e => e.Id == cam._current);
            cam._index = found >= 0 ? found : Mathf.Clamp(cam._index, 0, Mathf.Max(0, cam._npcs.Count - 1));
            if (cam._npcs.Count > 0)
            {
                cam._current = cam._npcs[cam._index].Id;
            }
        }

        private void Begin(Player player)
        {
            _watching = true;
            _releasing = false;
            _frozenAt = player.transform.position;
            _focus = _frozenAt;
            _camPos = GameCamera.instance != null ? GameCamera.instance.transform.position : _focus;
            // Start looking the way the game camera was.
            _yaw = GameCamera.instance != null ? GameCamera.instance.transform.eulerAngles.y : 0f;
            _smoothFocus = _focus;
            _listTimer = 0f;
            Freeze(player, true);
            Print("Watching NPCs: left/right arrow or click to switch, mouse to look around, wheel or up/down to zoom, na_watch to stop.");
        }

        private void End(Player player)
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
                // Right arrow or right click: next NPC; left arrow or left click: previous.
                if (ZInput.GetKeyDown(KeyCode.RightArrow) || ZInput.GetKeyDown(KeyCode.Mouse1))
                {
                    Switch(1);
                }
                if (ZInput.GetKeyDown(KeyCode.LeftArrow) || ZInput.GetKeyDown(KeyCode.Mouse0))
                {
                    Switch(-1);
                }
                // Mouse orbits around the NPC, the wheel zooms, as with the game's own camera.
                Vector2 mouse = ZInput.GetMouseDelta() * PlayerController.m_mouseSens;
                _yaw += mouse.x;
                _pitch = Mathf.Clamp(_pitch + (PlayerController.m_invertMouse ? mouse.y : -mouse.y), -10f, 85f);
                float wheel = ZInput.GetMouseScrollWheel();
                if (wheel != 0f)
                {
                    _distance = Mathf.Clamp(_distance * (wheel > 0f ? 0.85f : 1f / 0.85f), 2f, 60f);
                }
                if (ZInput.GetKey(KeyCode.UpArrow))
                {
                    _distance = Mathf.Max(2f, _distance - 10f * Time.unscaledDeltaTime);
                }
                if (ZInput.GetKey(KeyCode.DownArrow))
                {
                    _distance = Mathf.Min(60f, _distance + 10f * Time.unscaledDeltaTime);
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
            Message($"{(e.Name.Length > 0 ? e.Name : "NPC")} ({e.Role})  ({_index + 1}/{_npcs.Count}, {e.Id})");
            // Jump rather than glide across the map.
            _smoothFocus = e.Position;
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
            _focus = target;
            // Follows the NPC smoothly; the orbit (mouse) and zoom (wheel) apply at once.
            if ((_smoothFocus - target).sqrMagnitude > 50f * 50f)
            {
                _smoothFocus = target;
            }
            float t = 1f - Mathf.Exp(-6f * Time.unscaledDeltaTime);
            _smoothFocus = Vector3.Lerp(_smoothFocus, target, t);
            Vector3 look = _smoothFocus + Vector3.up * 1.2f;
            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            _camPos = look - rot * Vector3.forward * _distance;
            // Not below the ground.
            float ground = ZoneSystem.instance.GetGroundHeight(_camPos) + 0.5f;
            if (_camPos.y < ground)
            {
                _camPos.y = ground;
            }
            _labelAt = target + Vector3.up * 2.3f;
            _hasLabelAt = true;
            cam.position = _camPos;
            cam.rotation = Quaternion.LookRotation(look - _camPos);
        }

        private GUIStyle _labelStyle;
        private Vector3 _labelAt;
        private bool _hasLabelAt;

        /// <summary>While watching: the NPC's name, role and job above its head, whatever the distance.</summary>
        private void OnGUI()
        {
            if (!_watching || !_hasLabelAt || _npcs.Count == 0 || Event.current.type != EventType.Repaint)
            {
                return;
            }
            Camera cam = Utils.GetMainCamera();
            if (cam == null)
            {
                return;
            }
            Vector3 screen = cam.WorldToScreenPoint(_labelAt);
            if (screen.z <= 0f)
            {
                return;
            }
            Entry e = _npcs[Mathf.Clamp(_index, 0, _npcs.Count - 1)];
            if (_labelStyle == null)
            {
                _labelStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.LowerCenter, fontSize = 18, richText = true };
            }
            string job = e.Job.Length > 0 ? e.Job : "not loaded on the server";
            string text = $"<b>{(e.Name.Length > 0 ? e.Name : "NPC")}</b>\n{e.Role}: {job}";
            var rect = new Rect(screen.x - 250f, Screen.height - screen.y - 60f, 500f, 60f);
            // A dark copy behind it, readable on snow and sky.
            Color color = GUI.color;
            GUI.color = Color.black;
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, _labelStyle);
            GUI.color = color;
            GUI.Label(rect, $"<color=#ffe8a0>{text}</color>", _labelStyle);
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
            public override string Help => "na_watch - camera follows an NPC; left/right arrow or click to switch, mouse to look around, wheel or up/down to zoom; again to stop";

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
                    cam.End(player);
                }
                else
                {
                    cam.Begin(player);
                }
            }
        }

        /// <summary>
        /// While watching, the player's character takes no input: clicks switch NPC instead of attacking or blocking,
        /// and the mouse turns the camera, not the character.
        /// </summary>
        [HarmonyPatch(typeof(PlayerController), "TakeInput")]
        private static class PlayerInputPatch
        {
            private static bool Prefix(ref bool __result)
            {
                if (Instance != null && Instance._watching)
                {
                    __result = false;
                    return false;
                }
                return true;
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

        /// <summary>While watching, no vanilla (white) name and health bar over NPCs: the watched one has its own label.</summary>
        [HarmonyPatch(typeof(EnemyHud), "TestShow")]
        private static class EnemyHudPatch
        {
            private static void Postfix(Character c, ref bool __result)
            {
                if (__result && Instance != null && Instance._watching && c != null && c.m_nview != null && c.m_nview.IsValid()
                    && c.m_nview.GetZDO().GetBool(NpcVars.IsNpc))
                {
                    __result = false;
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
