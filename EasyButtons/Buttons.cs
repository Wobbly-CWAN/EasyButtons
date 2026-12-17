using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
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
        /// Inside it, the button beats everything else the interact key could use, a car's door included; one step to the
        /// side, the game's own pick is back. 0.6 m in 1.0.0 meant bumping into the button (owner, playing), so 0.8. Standing
        /// right at one measured 0.51; one step (0.8 m) aside from a car's button measured 0.83, just outside.
        /// </summary>
        internal const float Reach = 0.8f;

        /// <summary>The outline colour: the game's own selection yellow, the fill of a selected button in its menus.</summary>
        internal static readonly Color Highlight = new Color32(247, 192, 0, 255);

        // The button's private state, as its own grab handler (TouchInteractButton.OnPlayerArmGrab) sets it.
        private static AccessTools.FieldRef<TouchInteractButton, PlayerController> _presser;
        private static AccessTools.FieldRef<TouchInteractButton, float> _lastGrab;
        private static AccessTools.FieldRef<TouchInteractButton, bool> _locallyDisabled;
        private static AccessTools.FieldRef<TouchInteractButton, byte> _pressRpc;

        private static readonly Dictionary<int, ModInteractable> Added = new Dictionary<int, ModInteractable>();
        private static ManualLogSource _log;
        // The CEO office button (Game.dll, on the button's own GameObject). Null if a build lacks it.
        private static Type _ceoButton;
        private static ModChannel _channel;

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool Init(ManualLogSource log)
        {
            _log = log;
            _presser = Field<PlayerController>("lastPresserController");
            _lastGrab = Field<float>("timeSinceLastGrab");
            _locallyDisabled = Field<bool>("bButtonLocallyDisabled");
            _pressRpc = Field<byte>("RPC_CLIENT_BUTTON_PRESSED");
            _ceoButton = AccessTools.TypeByName("CEOOfficeButton");
            if (_presser != null && _lastGrab != null && _locallyDisabled != null && _pressRpc != null)
            {
                _channel = Net.Channel(Plugin.Instance, "press");
                if (_channel != null) _channel.Received += OnPressMessage;
                return true;
            }
            log.LogError("Easy Buttons is off: the red button's code changed on this game version. Grab the buttons as in the normal game.");
            return false;
        }

        private static AccessTools.FieldRef<TouchInteractButton, T> Field<T>(string name)
        {
            var f = AccessTools.Field(typeof(TouchInteractButton), name);
            if (f == null || f.FieldType != typeof(T)) { _log.LogError($"TouchInteractButton.{name} ({typeof(T).Name}) is missing"); return null; }
            return AccessTools.FieldRefAccess<TouchInteractButton, T>(f);
        }

        /// <summary>Forgets buttons whose handle ended (the button was destroyed). Called when a world has loaded, so the old one is gone.</summary>
        internal static void Prune()
        {
            foreach (var kv in Added.Where(kv => !kv.Value.Active).ToList())
            {
                kv.Value.Dispose();   // the toolkit ends it too when the target goes; a second Dispose is harmless
                Added.Remove(kv.Key);
            }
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
            if (h.Error != null) _log.LogOnce("add:" + h.Error, $"A red button: {h.Error}", LogLevel.Debug);
        }

        /// <summary>What a real grab checks, plus the missions' dud buttons.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool CanPress(TouchInteractButton button, GrabInteract grab)
        {
            if (!button || !grab || !button.isActiveAndEnabled) return false;
            // Missions switch a button's effects off this way when it shouldn't do anything yet; a press would look broken.
            if (_locallyDisabled(button)) return false;
            // The CEO office button acts on who pressed it, and only a host with Easy Buttons can tell that for a client's
            // press (ClientPressPatch). On any other host F would only animate it, so a client grabs that one as before.
            if (_ceoButton != null && button.networkObject != null && !button.networkObject.IsServer()
                && button.GetComponent(_ceoButton) && !Net.HostHasMod(MyPluginInfo.PLUGIN_GUID)) return false;
            // Enabled, and not pressed in the last 2 s. Press stamps that time on this machine too, so a client can't press
            // faster than a hand could, and two quick taps never toggle an on/off button straight back.
            return grab.IsGrabbable();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Press(TouchInteractButton button, ModPlayer player)
        {
            if (!button) return;
            _lastGrab(button) = Time.time;
            var no = button.networkObject;
            if (no == null || no.IsServer())
            {
                // What the hand's grab does here (TouchInteractButton.OnPlayerArmGrab), without the hand: remember who pressed
                // (the CEO office button focuses that player's camera), then press. On the host ButtonPressed also tells
                // everyone else.
                _presser(button) = player?.GameController as PlayerController;
                button.ButtonPressed();
                return;
            }
            // When the host also has this channel, send the local player id so split-screen P2+ presses aren't attributed to P1.
            if (_channel != null && _channel.HostHasChannel == PeerState.Present && player != null)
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
            no.SendRPC(_pressRpc(button), RPCRecievers.Server, new object[0]);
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
                    if (!target || !target.IsButtonEnabled() || Time.time - _lastGrab(target) < 2f) return;
                    _lastGrab(target) = Time.time;
                    PlayerController pc = null;
                    foreach (var p in Net.Players)
                        if (p.ConnectionId == from.ConnectionId && p.LocalPlayerId == localId && p.GameController is PlayerController c && c)
                        { pc = c; break; }
                    if (!pc)
                        foreach (var p in Net.Players)
                            if (p.ConnectionId == from.ConnectionId && p.GameController is PlayerController c && c)
                            { pc = c; break; }
                    _presser(target) = pc;
                    target.ButtonPressed();
                }
            }
            catch (Exception e) { _log.LogOnce("channel press", $"A client's press: {e.GetType().Name}: {e.Message}"); }
        }

        // On the host this message only ever comes from a client with Easy Buttons: the game itself sends it from the host to
        // the others, never to the host. Hold it to what a grab on the host checks: the button is on and its 2 s are up. And
        // record who pressed, as a grab does (the CEO office button needs it). A vanilla host runs the press without either.
        [HarmonyPatch(typeof(TouchInteractButton), "ClientButtonPressed")]
        private static class ClientPressPatch
        {
            private static bool Prefix(TouchInteractButton __instance, HawkRPCInfo __1)
            {
                if (!Plugin.On) return true;
                try
                {
                    var no = __instance.networkObject;
                    if (no == null || !no.IsServer()) return true;
                    if (!__instance.IsButtonEnabled() || Time.time - _lastGrab(__instance) < 2f) return false;
                    _lastGrab(__instance) = Time.time;
#pragma warning disable Harmony003 // a false alarm: this only reads the sender, it doesn't assign to the parameter
                    _presser(__instance) = PresserOf(__1.sender);
#pragma warning restore Harmony003
                }
                catch (Exception e) { _log.LogOnce("client press", $"A client's press: {e.GetType().Name}: {e.Message}"); }
                return true;
            }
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
