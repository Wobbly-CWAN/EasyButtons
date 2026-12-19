using System;
using System.Runtime.CompilerServices;
using BepInEx;
using ModdingToolkit;

[assembly: InternalsVisibleTo("EasyButtonsSelfTest")]

namespace EasyButtons
{
    /// <summary>
    /// Press the red buttons with the game's own interact key (F, or Y on a pad) instead of grabbing them with your arms.
    /// The button the key would press gets an outline, for that player only. No settings: it's on whenever it's installed.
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
            On = true;
            ModWorld.Loaded += _ => Buttons.Prune();
            if (!ModInteract.HighlightAvailable) Log.LogWarning("The outline can't be drawn on this game version. F still presses the buttons.");
        }
    }
}
