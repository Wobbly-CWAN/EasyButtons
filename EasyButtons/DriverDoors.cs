using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx.Configuration;
using HarmonyLib;
using ModdingToolkit;

namespace EasyButtons
{
    /// <summary>
    /// The driver opens and closes a vehicle's door from the seat. It presses the vehicle's own red button (through
    /// <see cref="Buttons.PressFromSeat"/>), so the door, the sound, the 2 s wait and online play are the button's. The key is
    /// the game's own "vehicle special" action with the game's hint beside the other driving controls, as in Helicopter
    /// Doors: C, or D-pad Left. The flying car and the space ships already use that one (fly, landing gear), so they get
    /// the next, V or D-pad Down.
    /// </summary>
    internal static class DriverDoors
    {
        internal const string Key = "Vehicle_Special_1", OtherKey = "Vehicle_Special_2";
        // Of two hints with the same button the game keeps the lowest order; hats share D-pad Left. The vehicle's own door
        // goes before a towed trailer's.
        private const int OwnOrder = -2, TrailerOrder = -1;

        internal sealed class Door
        {
            internal PlayerVehicle Vehicle;
            internal TouchInteractButton Button;
            internal string Action;
            internal ModHook Hook;
            // The local player at the wheel (of the vehicle, or of what tows it), whether or not the hint shows.
            internal PlayerController Driver;
            internal int Order;
        }

        private static readonly Dictionary<int, Door> Doors = new Dictionary<int, Door>();

        /// <summary>True once the members this needs were found. Off alone otherwise: F still presses the buttons.</summary>
        internal static bool On { get; private set; }

        /// <summary>The player's switch on the mod's settings page.</summary>
        internal static ConfigEntry<bool> Enabled { get; private set; }

        internal static void Init(Plugin mod)
        {
            try { Members(null, null, null); }
            catch (Exception e) { mod.LogSource.LogWarning($"The driver's door key is off on this game version ({e.GetType().Name}: {e.Message}). F still presses the buttons."); return; }
            On = true;
            Enabled = mod.Config.Bind("Driving", "DoorKey", true, "Open and close the vehicle's door or back with a key while driving: C, or D-pad Left on a controller (V, or D-pad Down, in the flying car and space ships).");
            Enabled.SettingChanged += (_, __) => ModSafe.Run(mod, "door key setting", Refresh);
            var trailers = ModPatches.Group(mod, "trailer doors", g =>
            {
                g.Harmony.Patch(g.Method(typeof(PlayerVehicleTrailerControl), "StartControling", typeof(PlayerController)), postfix: new HarmonyMethod(typeof(DriverDoors), nameof(StartPostfix)));
                g.Harmony.Patch(g.Method(typeof(PlayerVehicleTrailerControl), "StopControling", typeof(PlayerController)), postfix: new HarmonyMethod(typeof(DriverDoors), nameof(StopPostfix)));
            });
            if (!trailers.Active) mod.LogSource.LogWarning("The driver's door key doesn't reach towed trailers on this game version: " + trailers.Error);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Members(PlayerVehicle v, PlayerController pc, TouchInteractButton b)
        {
            if (v == null) return;
            _ = v.GetDriverPlayerController();
            _ = v.onPlayerDriverChanged;
            var hint = pc.GetPlayerControllerInputHint();
            hint.RemoveHint(b, Key);
            _ = b.onButtonPressed.GetPersistentMethodName(0);
        }

        /// <summary>
        /// Whether the button works a door: the prefab wires it to a door's ToggleDoor or Toggle (checked on every vehicle prefab
        /// of 1.2; the garbage truck's lift, PressGarbageTruckElevator, is the only other thing on a vehicle's button).
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool WorksDoor(TouchInteractButton b)
        {
            var e = b.onButtonPressed;
            for (int i = 0; e != null && i < e.GetPersistentEventCount(); i++)
            {
                string m = e.GetPersistentMethodName(i);
                if (m == "ToggleDoor" || m == "Toggle") return true;
            }
            return false;
        }

        /// <summary>A button was hooked up: when it's a vehicle's door button, the driver gets the key. One button per vehicle (two work the same door).</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void Attach(TouchInteractButton button)
        {
            if (!On) return;
            var v = button.GetComponentInParent<PlayerVehicle>();
            if (!v || !WorksDoor(button)) return;
            int id = v.GetInstanceID();
            if (Doors.TryGetValue(id, out var old) && old.Button) return;
            old?.Hook?.Dispose();
            bool taken = !v.GetComponent<PlayerVehicleRoad>() || v.GetComponent<PlayerVehicleFlyingCarMovement>();
            var d = new Door { Vehicle = v, Button = button, Action = taken ? OtherKey : Key };
            d.Hook = ModInterop.Hook(Plugin.Instance, v, "onPlayerDriverChanged",
                (Action<ActionEnterExitInteract, PlayerController, PlayerController>)((_, previous, current) => { Hide(d, previous); Show(d, current, OwnOrder); }));
            Doors[id] = d;
            Show(d, v.GetDriverPlayerController(), OwnOrder);
        }

        /// <summary>The door of a vehicle, or null (also for the self-test).</summary>
        internal static Door For(PlayerVehicle v) => v && Doors.TryGetValue(v.GetInstanceID(), out var d) && d.Button ? d : null;

        internal static void Prune()
        {
            foreach (var kv in Doors.Where(kv => !kv.Value.Vehicle || !kv.Value.Button).ToList())
            {
                kv.Value.Hook?.Dispose();
                Doors.Remove(kv.Key);
            }
        }

        // The hint's handle is the button: when it's destroyed the game drops the hint by itself.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Show(Door d, PlayerController driver, int order)
        {
            if (!driver || !driver.IsLocal() || !d.Button) return;
            d.Driver = driver;
            d.Order = order;
            if (!Enabled.Value) return;
            var hint = driver.GetPlayerControllerInputHint();
            if (!hint) return;
            // One text for both ways: only the host knows for sure whether each kind of door is open.
            Edition.AddHint(hint, d.Button, d.Action, "Open/close door", (data, player) =>
            {
                if (d.Button && driver && player.GetButtonDown(d.Action)) Buttons.PressFromSeat(d.Button, Net.PlayerFor(driver));
            }, order);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Hide(Door d, PlayerController driver)
        {
            if (!driver || !driver.IsLocal() || !d.Button) return;
            if (d.Driver == driver) d.Driver = null;
            var hint = driver.GetPlayerControllerInputHint();
            if (hint) hint.RemoveHint(d.Button, d.Action);
        }

        /// <summary>The setting changed: whoever is driving now gets or loses the key at once.</summary>
        private static void Refresh()
        {
            foreach (var d in Doors.Values)
            {
                var driver = d.Driver;
                if (!driver) continue;
                Hide(d, driver);
                Show(d, driver, d.Order);
            }
        }

        // A towed trailer has no driver of its own: the game tells it when a local player starts and stops driving what pulls it.
        private static void StartPostfix(PlayerVehicleTrailerControl __instance, PlayerController __0) =>
            ModSafe.Run(Plugin.Instance, "trailer door", () => { var d = For(__instance.GetComponent<PlayerVehicle>()); if (d != null) Show(d, __0, TrailerOrder); });

        private static void StopPostfix(PlayerVehicleTrailerControl __instance, PlayerController __0) =>
            ModSafe.Run(Plugin.Instance, "trailer door", () => { var d = For(__instance.GetComponent<PlayerVehicle>()); if (d != null) Hide(d, __0); });
    }
}
