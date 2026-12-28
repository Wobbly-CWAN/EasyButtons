using System;
using System.Runtime.CompilerServices;
using BepInEx;
using ModdingToolkit;

[assembly: InternalsVisibleTo("EasyButtonsSelfTest")]

namespace EasyButtons
{
    /// <summary>
    /// Press the red buttons with the game's own interact key (F, or Y on a pad) instead of grabbing them with your arms.
    /// The button the key would press gets an outline, for that player only. A driver works the vehicle's door from the seat
    /// (<see cref="DriverDoors"/>). The button distance and the door key are settings.
    /// </summary>
    [BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
    [BepInDependency(ModdingToolkitPlugin.PluginGuid, MyPluginInfo.TOOLKIT_MIN)]
    // Nobody else needs it: a client's press goes to the host through the button's own message, which any host runs.
    [ModNetwork(NetworkSide.Local)]
    [TestedGameVersions("0.9.6.5", "1.0.0.3", "1.1.0.0", "1.2.0.0")]
    public class Plugin : ToolkitMod
    {
        internal static Plugin Instance { get; private set; }

        /// <summary>True once everything the mod needs was found on this game version.</summary>
        internal static bool On { get; private set; }

        internal BepInEx.Logging.ManualLogSource LogSource => Log;

        private void Awake() => Instance = this;

        protected override void OnModLoaded()
        {
            const string grab = "Grab the buttons as in the normal game.";
            if (!PatchesActive) { Log.LogError("Easy Buttons is off: this game version lacks the button code it hooks. " + grab); return; }
            if (!ModInteract.Available) { Log.LogError("Easy Buttons is off: the toolkit can't add interactions on this game version. " + grab); return; }
            try
            {
                if (!Buttons.Init(Log)) return;
            }
            catch (Exception e)
            {
                Log.LogError($"Easy Buttons is off: {e.GetType().Name}: {e.Message}. {grab}");
                return;
            }
            DriverDoors.Init(this);
            On = true;
            ModSettings.AddPage(this, "Easy Buttons", BuildPage);
            ModWorld.Loaded += _ => { Buttons.Prune(); DriverDoors.Prune(); };
            if (!ModInteract.HighlightAvailable) Log.LogWarning("The outline can't be drawn on this game version. F still presses the buttons.");
        }

        private static void BuildPage(SettingsPage page)
        {
            page.Header("Buttons");
            page.Slider("Button distance (m)", Buttons.ReachSetting, Buttons.MinReach, Buttons.MaxReach);
            page.Note("How close you have to be for F (Y on a controller) to press a red button. The higher it is, the further you step away from a car's button before F gets you into the car.");
            if (!DriverDoors.On) return;
            page.Header("Driving");
            page.Toggle("Open and close doors while driving", DriverDoors.Enabled);
            page.Note("Press C (D-pad Left on a controller) in the driver's seat to open or close the vehicle's door or back. In the flying car and space ships it's V (D-pad Down).");
        }
    }
}
