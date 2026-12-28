using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using HawkNetworking;
using ModdingToolkit;
using UnityEngine;

namespace EasyButtons
{
    /// <summary>
    /// Hooks every red button (<c>TouchInteractButton</c> and its subclasses) up to the game's interact key through
    /// <see cref="ModInteract"/>, and presses it the way a hand's grab would.
    /// </summary>
    internal static class Buttons
    {
        /// <summary>
        /// How close, along the ground, the player's hips must be to the button's collider (the toolkit's PriorityRange).
        /// Inside it, the button beats everything else the interact key could use, a car's door included; further to the
        /// side, the game's own pick is back. A setting since 1.2.0; the default was 0.6 in 1.0.0 and 0.8 from 1.0.1. Standing
        /// right at a button measured 0.51; one 0.8 m step aside from a car's button measured 0.83, so the car now needs more than that.
        /// </summary>
        internal static float Reach => ReachSetting == null ? DefaultReach : Mathf.Clamp(ReachSetting.Value, MinReach, MaxReach);
        internal const float DefaultReach = 1.2f, MinReach = 0.6f, MaxReach = 3f;

        /// <summary>The player's button distance, on the mod's settings page.</summary>
        internal static ConfigEntry<float> ReachSetting { get; private set; }

        /// <summary>The outline colour: the game's own selection yellow, the fill of a selected button in its menus.</summary>
        internal static readonly Color Highlight = new Color32(247, 192, 0, 255);

        private static readonly Dictionary<int, ModInteractable> Added = new Dictionary<int, ModInteractable>();
        private static readonly Dictionary<int, TouchInteractButton> Hooked = new Dictionary<int, TouchInteractButton>();
        private static ManualLogSource _log;
        // The CEO office button (Game.dll, on the button's own GameObject). Null if a build lacks it.
        private static Type _ceoButton;
        private static ModChannel _channel;

        /// <summary>
        /// Test switch (EasyButtonsNetTest): a client sends every press as the button's own RPC, as it does to a host without
        /// the press channel, so the host's RPC guard is exercised. Never set by the mod itself.
        /// </summary>
        internal static bool ForceRpcFallback;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Init(ManualLogSource log)
        {
            _log = log;
            const string off = "Easy Buttons is off: the red button's code changed on this game version. Grab the buttons as in the normal game.";
            // The button's private state, as its own grab handler (TouchInteractButton.OnPlayerArmGrab) sets it, is plain C#
            // below (the SDK's IgnoresAccessChecksTo on Steam, the interop's properties on Game Pass). A build without one of
            // those members fails here, when this method is compiled, and the mod switches itself off.
            try { ButtonState(null); }
            catch (Exception e) { log.LogError($"{off} ({e.GetType().Name}: {e.Message})"); return false; }
            // From the game's assembly, where it is: AccessTools.TypeByName scans every assembly, and on Game Pass that logs a
            // warning with a stack trace for Il2Cppmscorlib's types.
            _ceoButton = typeof(TouchInteractButton).Assembly.GetType("CEOOfficeButton", false);
            // A client's press arrives as the button's ClientButtonPressed RPC: hold it to what a grab on the host checks.
            if (!ModRpc.Guard<TouchInteractButton>("ClientButtonPressed", OnClientPress)) { log.LogError(off); return false; }
            ReachSetting = Plugin.Instance.Config.Bind("Buttons", "Distance", DefaultReach, new ConfigDescription(
                "How close you have to be to a red button for the interact key to press it, in metres.", new AcceptableValueRange<float>(MinReach, MaxReach)));
            ReachSetting.SettingChanged += (_, __) => ModSafe.Run(Plugin.Instance, "button distance setting", () => Plugin.Instance.StartCoroutine(Rehook()));
            _channel = Net.Channel(Plugin.Instance, "press");
            if (_channel != null) _channel.Received += OnPressMessage;
            return true;
        }

        /// <summary>Touches every private member of the button the mod uses, so a build that lacks one fails in Init.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void ButtonState(TouchInteractButton b)
        {
            if (b == null) return;
            _ = b.lastPresserController;
            _ = b.timeSinceLastGrab;
            _ = b.bButtonLocallyDisabled;
            _ = b.RPC_CLIENT_BUTTON_PRESSED;
        }

        /// <summary>Forgets buttons whose handle ended (the button was destroyed). Called when a world has loaded, so the old one is gone.</summary>
        internal static void Prune()
        {
            foreach (var kv in Added.Where(kv => !kv.Value.Active).ToList())
            {
                kv.Value.Dispose();   // the toolkit ends it too when the target goes; a second Dispose is harmless
                Added.Remove(kv.Key);
                Hooked.Remove(kv.Key);
            }
        }

        /// <summary>
        /// The distance changed. A handle's range is fixed when it's added, so every button is hooked up again: the old
        /// components go at the end of this frame, the new ones come in the next.
        /// </summary>
        private static IEnumerator Rehook()
        {
            Prune();
            foreach (var h in Added.Values) h.Dispose();
            yield return null;
            foreach (var b in Hooked.Values.ToList())
                if (b) ModSafe.Run(Plugin.Instance, "button distance", () => Attach(b));
        }

        /// <summary>The handle of a button, for the self-test. Null when the mod didn't add one.</summary>
        internal static ModInteractable For(TouchInteractButton button) =>
            button && Added.TryGetValue(button.GetInstanceID(), out var h) && h.Active ? h : null;

        // Every button hooks up its grab here, on the host and on clients, once per object. Subclasses call this base method.
        [HarmonyPatch(typeof(TouchInteractButton), nameof(TouchInteractButton.NetworkStart))]
        private static class NetworkStartPatch
        {
            private static void Postfix(TouchInteractButton __instance)
            {
                if (!Plugin.On) return;
                try { Attach(__instance); }
                catch (Exception e) { _log.LogOnce("attach", $"A red button couldn't be hooked up: {e.GetType().Name}: {e.Message}"); }
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Attach(TouchInteractButton button)
        {
            // The lookup the button itself does in NetworkStart, so this covers exactly the buttons the game hooks up.
            var grab = button.GetComponentInChildren<GrabInteract>();
            if (!grab) return;
            int id = button.GetInstanceID();
            if (Added.TryGetValue(id, out var old) && old.Active) return;
            if (Added.Count > 1024) Prune();
            var h = ModInteract.Add(Plugin.Instance, "red button", grab.gameObject,
                player => Press(button, player),
                new ModInteractOptions { CanUse = _ => CanPress(button, grab), PriorityRange = Reach, HighlightColor = Highlight });
            Added[id] = h;
            Hooked[id] = button;
            DriverDoors.Attach(button);
            if (h.Error != null) _log.LogOnce("add:" + h.Error, $"A red button: {h.Error}", LogLevel.Debug);
        }

        /// <summary>What a real grab checks, plus the missions' dud buttons.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CanPress(TouchInteractButton button, GrabInteract grab)
        {
            if (!button || !grab || !button.isActiveAndEnabled) return false;
            // Missions switch a button's effects off this way when it shouldn't do anything yet; a press would look broken.
            if (button.bButtonLocallyDisabled) return false;
            // The CEO office button acts on who pressed it, and only a host with Easy Buttons can tell that for a client's
            // press (OnClientPress). On any other host F would only animate it, so a client grabs that one as before.
            if (_ceoButton != null && button.networkObject != null && !button.networkObject.IsServer()
                && button.GetComponent("CEOOfficeButton") && !Net.HostHasMod(MyPluginInfo.PLUGIN_GUID)) return false;
            // Enabled, and not pressed in the last 2 s. Press stamps that time on this machine too, so a client can't press
            // faster than a hand could, and two quick taps never toggle an on/off button straight back.
            return grab.IsGrabbable();
        }

        /// <summary>The driver's door key: the same press, held to the same checks as F.</summary>
        internal static void PressFromSeat(TouchInteractButton button, ModPlayer player)
        {
            if (!Plugin.On || !button || player == null) return;
            if (CanPress(button, button.GetComponentInChildren<GrabInteract>())) Press(button, player);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Press(TouchInteractButton button, ModPlayer player)
        {
            if (!button) return;
            button.timeSinceLastGrab = Time.time;
            var no = button.networkObject;
            if (no == null || no.IsServer())
            {
                // What the hand's grab does here (TouchInteractButton.OnPlayerArmGrab), without the hand: remember who pressed
                // (the CEO office button focuses that player's camera), then press. On the host ButtonPressed also tells
                // everyone else.
                button.lastPresserController = player?.GameController as PlayerController;
                button.ButtonPressed();
                return;
            }
            // When the host also has this channel, send the local player id so split-screen P2+ presses aren't attributed to P1.
            if (_channel != null && _channel.HostHasChannel == PeerState.Present && player != null && !ForceRpcFallback)
            {
                using (var ms = new MemoryStream())
                using (var bw = new BinaryWriter(ms))
                {
                    bw.Write((byte)1);
                    bw.Write(no.GetNetworkID());
                    bw.Write(player.LocalPlayerId);
                    bw.Write(HierarchyPath(button.transform));
                    _channel.SendToHost(ms.ToArray());
                }
                return;
            }
            // Fallback for vanilla hosts or older Easy Buttons hosts without the press channel.
            ModRpc.Send(button, button.RPC_CLIENT_BUTTON_PRESSED, ModRpcTarget.Server);
        }

        private static string HierarchyPath(Transform t)
        {
            if (!t) return "";
            var parts = new List<string>();
            for (; t; t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void OnPressMessage(ModPeer from, byte[] data)
        {
            if (!Plugin.On || !Net.IsAuthority || from == null || data == null || data.Length < 10) return;
            try
            {
                using (var br = new BinaryReader(new MemoryStream(data)))
                {
                    if (br.ReadByte() != 1) return;
                    uint netId = br.ReadUInt32();
                    int localId = br.ReadInt32();
                    string path = br.ReadString();
                    TouchInteractButton target = null;
                    foreach (var b in UnityEngine.Object.FindObjectsOfType<TouchInteractButton>())
                    {
                        if (!b || b.networkObject == null || b.networkObject.GetNetworkID() != netId) continue;
                        if (HierarchyPath(b.transform) == path) { target = b; break; }
                        if (target == null) target = b;
                    }
                    if (!target || !target.IsButtonEnabled() || Time.time - target.timeSinceLastGrab < 2f) return;
                    target.timeSinceLastGrab = Time.time;
                    PlayerController pc = null;
                    foreach (var p in Net.Players)
                        if (p.ConnectionId == from.ConnectionId && p.LocalPlayerId == localId && p.GameController is PlayerController c && c)
                        { pc = c; break; }
                    if (!pc)
                        foreach (var p in Net.Players)
                            if (p.ConnectionId == from.ConnectionId && p.GameController is PlayerController c && c)
                            { pc = c; break; }
                    target.lastPresserController = pc;
                    target.ButtonPressed();
                }
            }
            catch (Exception e) { _log.LogOnce("channel press", $"A client's press: {e.GetType().Name}: {e.Message}"); }
        }

        // On the host this message only ever comes from a client with Easy Buttons: the game itself sends it from the host to
        // the others, never to the host. Hold it to what a grab on the host checks: the button is on and its 2 s are up. And
        // record who pressed, as a grab does (the CEO office button needs it). A vanilla host runs the press without either.
        // A guard (ModRpc), not a Harmony patch: the handler takes the 8-byte HawkRPCInfo, which Game Pass's detour corrupts.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool OnClientPress(TouchInteractButton button, ModRpcCall call)
        {
            if (!Plugin.On || !button) return true;
            try
            {
                var no = button.networkObject;
                if (no == null || !no.IsServer()) return true;
                if (!button.IsButtonEnabled() || Time.time - button.timeSinceLastGrab < 2f) return false;
                button.timeSinceLastGrab = Time.time;
                button.lastPresserController = PresserOf(call.GameSender as HawkConnection);
            }
            catch (Exception e) { _log.LogOnce("client press", $"A client's press: {e.GetType().Name}: {e.Message}"); }
            return true;
        }

        /// <summary>The player a client's machine plays as (its first, when it plays split-screen).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static PlayerController PresserOf(HawkConnection sender)
        {
            if (sender == null) return null;
            foreach (var p in Net.Players)
                if (p.GameController is PlayerController pc && pc && pc.networkObject != null && pc.networkObject.GetOwner() == sender) return pc;
            return null;
        }
    }
}
