// EasyButtonsNetTest: Easy Buttons' checks between two machines, on the testing kit's network mode (SelfTestPlugin.Net).
// Test only, never released. Cases EB-01..EB-03, EB-05..EB-10, EB-12, EB-13 and the run preamble PRE-1 and PRE-3 of
// scratch/toolkit-work/net-test-plan.md. The mod is reached by name (reflection): Buttons.For, Buttons.CanPress,
// Buttons.Press, so this plugin also loads where the mod is absent (a host without it, pairing D).
//
// One plugin serves every pairing. It looks at who has what:
//   host has EB, client runs this test (and has EB)   pairing A: EB-05..EB-10 (and EB-09 again after a Space round trip)
//   host has the toolkit and this test, no EB         pairing D: EB-12 (the host side watches the button too)
//   host has EB, client doesn't run this test         pairing C: EB-13 (host presses; the client's NetPartner observer logs)
//   host without this test (vanilla, NetPartner)      pairing E: the client runs ClientCases: EB-01..EB-03
// [EBNet] Only = EB-05,EB-06 runs just those cases (on the driver's cfg). [EBNet] CeoSpot = x,y,z is a spot near the CEO
// office button (the button must be loaded on both machines for EB-03 and EB-07; without it those cases look for a loaded one
// and SKIP when there is none).
//
// [EBNet] RpcFallback = true (set it on both machines): the client's Easy Buttons sends every press as the button's own RPC
// (ClientButtonPressed), as it does to a host without the press channel, so the host's ModRpc guard handles each press. The
// host watches that RPC with a guard of its own; EB-05 checks the press arrived that way, and EB-07 expects the fallback's
// attribution (a client's split-screen presses count as its player 1, as before the press channel).
//
// Check names: "<case> <machine>: <what is expected>", the observed value in the detail.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.Events;

namespace EasyButtonsNetTest
{
    [BepInPlugin("cwan.easybuttons.nettest", "EasyButtons NetTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    // Soft: a machine without the mod still runs the test (pairing D), and a mod that failed to load shows as a FAIL.
    [BepInDependency("cwan.easybuttons", BepInDependency.DependencyFlags.SoftDependency)]
    [ModNetwork(NetworkSide.Everyone)]
    public class EbNetTest : SelfTestPlugin
    {
        private const string EbGuid = "cwan.easybuttons";
        private static readonly string[] FourGuids = { "cwan.cheatsmenu", "cwan.multiplehouses", "cwan.playableareaexpansion", EbGuid };

        private readonly ConfigEntry<string> _only, _ceoSpot;
        private readonly ConfigEntry<float> _settle;
        private readonly ConfigEntry<bool> _space, _rpcFallback;
        private static LogCapture _log;

        protected override bool AutoPatch => false;
        protected override float SectionLimit => 600f;
        protected override float NetCaseLimit => 3000f;
        protected override string NetName => "EB";

        public EbNetTest()
        {
            _only = BindConfig("EBNet", "Only", "", "Run only these cases, comma-separated (EB-05,EB-06); empty runs every case of the pairing.");
            _ceoSpot = BindConfig("EBNet", "CeoSpot", "", "x,y,z of a spot near the CEO office button, where the host moves the client for EB-03 and EB-07 (empty: use a button that is loaded already).");
            _space = BindConfig("EBNet", "Space", false, "Also run the Space round trip (EB-09 after Space). Off by default: enable it only on the last test of a session, since a failed trip back leaves the session in Space.");
            _rpcFallback = BindConfig("EBNet", "RpcFallback", false, "Set on both machines: the client sends every press as the button's ClientButtonPressed RPC (the fallback for a host without the press channel), so the host's RPC guard handles it.");
            _settle = BindConfig("EBNet", "SettleSeconds", 5f, "Client-only runs (pairing E): seconds to wait before the cases, for the NetPartner's staging to finish.");
            // The runner reads BepInEx's header in this cfg, which BepInEx writes only when a bind adds a key: save it when the runner's cfg already holds every key.
            Config.Save();
        }

        protected override string SkipSection(string what)
        {
            var want = (_only.Value ?? "").Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            if (want.Count == 0 || !what.StartsWith("EB-")) return null;
            return want.Any(w => what.StartsWith(w, StringComparison.OrdinalIgnoreCase)) ? null : "not in [EBNet] Only";
        }

        // ================================================================== the mod, by name

        private static bool HasEb => PluginLoaded(EbGuid);
        private static Type ButtonsType => AccessTools.TypeByName("EasyButtons.Buttons");
        private static Type PluginType => AccessTools.TypeByName("EasyButtons.Plugin");

        private static bool EbOn
        {
            get { var p = PluginType == null ? null : AccessTools.Property(PluginType, "On"); return p != null && (bool)p.GetValue(null, null); }
        }

        private static ModInteractable For(TouchInteractButton b)
        {
            var m = ButtonsType == null ? null : AccessTools.Method(ButtonsType, "For");
            return m == null ? null : m.Invoke(null, new object[] { b }) as ModInteractable;
        }

        private static bool CanPress(TouchInteractButton b)
        {
            var m = ButtonsType == null ? null : AccessTools.Method(ButtonsType, "CanPress");
            return m != null && (bool)m.Invoke(null, new object[] { b, b.GetComponentInChildren<GrabInteract>() });
        }

        private static void Press(TouchInteractButton b, ModPlayer who)
        {
            var m = AccessTools.Method(ButtonsType, "Press");
            if (m == null) throw new MissingMethodException("EasyButtons.Buttons.Press");
            m.Invoke(null, new object[] { b, who });
        }

        // The button's private state, plain C# (IgnoresAccessChecksTo on Steam, the interop's properties on Game Pass), each in
        // its own method: a build without the member reads as "unknown" (false, NaN, toggles), as the old lookups by name did.
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool LocallyRaw(TouchInteractButton b) => b.bButtonLocallyDisabled;
        [MethodImpl(MethodImplOptions.NoInlining)] private static float StampRaw(TouchInteractButton b) => b.timeSinceLastGrab;
        [MethodImpl(MethodImplOptions.NoInlining)] private static bool SetFlags(TouchButtonSet set) => set.bToggleWhenPressed && set.bAllowPlayersToPressWhenOff;
        private static bool Toggles(TouchButtonSet set) { try { return SetFlags(set); } catch (MissingMemberException) { return true; } }
        private const string CeoName = "CEOOfficeButton";
        private static bool HasCeoType => AccessTools.TypeByName(CeoName) != null;

        // ================================================================== buttons

        private static uint IdOf(TouchInteractButton b) => b.networkObject != null ? (uint)b.networkObject.GetNetworkID() : 0u;
        private static TouchInteractButton ById(uint id) =>
            UnityEngine.Object.FindObjectsOfType<TouchInteractButton>()
                .Where(b => b.networkObject != null && IdOf(b) == id)
                .OrderBy(b => Path(b.transform))
                .FirstOrDefault();
        private static bool IsCeo(TouchInteractButton b) => HasCeoType && b.GetComponent(CeoName) != null;
        private static bool Locally(TouchInteractButton b) { try { return LocallyRaw(b); } catch (MissingMemberException) { return false; } }
        private static float Stamp(TouchInteractButton b) { try { return StampRaw(b); } catch (MissingMemberException) { return float.NaN; } }
        private static string Path(Transform t, int n = 3) { var p = new List<string>(); for (int i = 0; t && i < n; i++, t = t.parent) p.Add(t.name); p.Reverse(); return string.Join("/", p); }

        /// <summary>A pressable button: not a bundle, not in a vehicle, not the CEO office button; if a TouchButtonSet, must toggle and allow press when off.</summary>
        private static bool IsTestable(TouchInteractButton b)
        {
            if (!b || b is TouchButtonSetBundleSystem || b.GetComponentInParent<PlayerVehicle>() || IsCeo(b) || b.networkObject == null) return false;
            if (b is TouchButtonSet set && !Toggles(set)) return false;
            return true;
        }

        /// <summary>One that this machine can press with Easy Buttons right now (with the mod loaded), preferring TouchButtonSet and unique-netId buttons, then nearest to <paramref name="from"/>.</summary>
        private static TouchInteractButton PickButton(Vector3 from, bool needMod)
        {
            var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>();
            var counts = all.Where(b => b.networkObject != null).GroupBy(IdOf).ToDictionary(g => g.Key, g => g.Count());
            return all
                .Where(b => IsTestable(b) && b.GetComponentInChildren<GrabInteract>() && (!needMod || (For(b) != null && CanPress(b))) && ById(IdOf(b)) == b)
                .OrderByDescending(b => b is TouchButtonSet)
                .ThenByDescending(b => counts.TryGetValue(IdOf(b), out var c) && c == 1)
                .ThenBy(b => Vector3.Distance(b.transform.position, from)).FirstOrDefault();
        }

        private static Vector3 HomeOf(PlayerController pc) => CharacterPosition(pc);

        private static TouchInteractButton FindCeo()
        {
            if (!HasCeoType) return null;
            return UnityEngine.Object.FindObjectsOfType<TouchInteractButton>().FirstOrDefault(b => b && b.GetComponent(CeoName));
        }

        private Vector3? CeoSpot()
        {
            var n = (_ceoSpot.Value ?? "").Split(',').Select(x => float.TryParse(x.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) ? f : float.NaN).ToArray();
            return n.Length == 3 && n.All(f => !float.IsNaN(f)) ? new Vector3(n[0], n[1], n[2]) : (Vector3?)null;
        }

        private static string Fx(float v) => v.ToString("R", CultureInfo.InvariantCulture);
        private static float Px(string s) => float.Parse(s, CultureInfo.InvariantCulture);

        private static ModPlayer Mine(int index) => Net.Players.Where(p => p.IsLocal).OrderBy(p => p.LocalIndex).ElementAtOrDefault(index);

        // ---- log lines
        private static int Errors(int from) => _log == null ? 0 : _log.Since(from).Count(l => l.StartsWith("[Error", StringComparison.Ordinal) && l.IndexOf("[selftest]", StringComparison.Ordinal) < 0);
        private static string ErrorText(int from) => _log == null ? "" : string.Join(" / ", _log.Since(from).Where(l => l.StartsWith("[Error", StringComparison.Ordinal) && l.IndexOf("[selftest]", StringComparison.Ordinal) < 0).Take(3));

        protected override void BeforeWorld()
        {
            if (_log == null) _log = new LogCapture();
            Info($"EB net test: role {NetRole.Value}, EB here {(HasEb ? "yes" : "no")}, toolkit {PluginVersion("cwan.moddingtoolkit")}, RPC fallback {_rpcFallback.Value}");
            if (IsNetClient && _rpcFallback.Value && HasEb)
            {
                var f = ButtonsType == null ? null : AccessTools.Field(ButtonsType, "ForceRpcFallback");
                if (f != null) f.SetValue(null, true);
                Check("RPC fallback client: Easy Buttons sends every press as ClientButtonPressed (Buttons.ForceRpcFallback)", f != null && (bool)f.GetValue(null));
            }
            if (IsNetHost)
                Check("host: a ModRpc guard watches ClientButtonPressed (it lets every call through)",
                    ModRpc.Guard<TouchInteractButton>("ClientButtonPressed", (b, call) => { lock (RpcSeen) RpcSeen.Add(new RpcArrival(IdOf(b), call)); return true; }),
                    $"ModRpc.Available {ModRpc.Available}");
        }

        /// <summary>A ClientButtonPressed the host's guard saw (after Easy Buttons' own guard let it through).</summary>
        private sealed class RpcArrival
        {
            public readonly uint Button, Sender; public readonly bool FromThisMachine; public readonly float At;
            public RpcArrival(uint button, ModRpcCall call) { Button = button; Sender = call.SenderId; FromThisMachine = call.FromThisMachine; At = Time.time; }
            public override string ToString() => $"#{Button} from {Sender}{(FromThisMachine ? " (this machine)" : "")} at {At:F1}";
        }
        private static readonly List<RpcArrival> RpcSeen = new List<RpcArrival>();
        private static List<RpcArrival> RpcSince(uint button, float t) { lock (RpcSeen) return RpcSeen.Where(r => r.Button == button && r.At >= t).ToList(); }

        protected override IEnumerator WorldChecks() { yield break; }

        // 0.4.4 has none of ModPlayer.Position, ModPlayer.IsDead and ModWorld.Travel: read the character, and go by name.
        private static string Travel(ModPlayer p, WorldKind to)
        {
            var m = typeof(ModWorld).GetMethod("Travel");
            return m == null ? "not in this toolkit" : m.Invoke(null, new object[] { p, to }).ToString();
        }

        private static bool GameReadyLocal() => LocalPc(0) && LocalPc(0).GetPlayerCharacter() != null;

        /// <summary>Clicks the first button (Yes) of every local player's basic prompt, as the trip's questions come up, until done.</summary>
        private static IEnumerator AnswerPrompts(Func<bool> done, float timeout)
        {
            float t0 = Time.realtimeSinceStartup;
            while (!done() && Time.realtimeSinceStartup - t0 < timeout)
            {
                foreach (var pc in LocalPcs().ToList())
                {
                    var p = pc ? BasicPrompt(pc) : null;
                    if (p && p.IsShowing()) yield return ClickPrompt(pc, 0, null, 2f);
                }
                yield return null;
            }
        }

        // ================================================================== preamble (once per session, whichever test runs first)

        private const string PreFlag = "cwan.nettest.preamble";
        private static bool PreDone => AppDomain.CurrentDomain.GetData(PreFlag) != null;
        private static void PreMark() => AppDomain.CurrentDomain.SetData(PreFlag, "done");
        private static List<string> LoadedToolkitMods() => FourGuids.Where(g => PluginInstance(g) is ToolkitMod).ToList();
        private static string Ids() => string.Join(",", Net.Players.Select(p => p.NetworkId).OrderBy(x => x));

        private IEnumerator HostPreamble()
        {
            if (PreDone || !HasPartner) yield break;
            PreMark();
            var players = ClientPlayers.Where(p => p != null).ToList();
            if (players.Count == 0) players = Net.Players.Where(p => !p.IsLocal).ToList();
            bool peers = players.Count > 0 && players.All(p => p.Peer != null);
            Check("PRE-1 host: every client player has a toolkit peer", peers, $"{players.Count} client player(s): {string.Join(", ", players.Select(p => p + " peer " + (p.Peer != null)))}");
            string view = peers ? string.Join(",", FourGuids.Where(g => players[0].HasMod(g))) : "";
            bool same = peers && players.All(p => FourGuids.All(g => p.HasMod(g) == players[0].HasMod(g)));
            Check("PRE-1 host: split-screen players of one client report the same mod set", same, peers ? string.Join(" | ", players.Select(p => string.Join(",", FourGuids.Where(g => p.HasMod(g))))) : "no peers");
            yield return Step("pre", string.Join(";", string.Join(",", LoadedToolkitMods()), view, Ids(), ModWorld.Kind, ModWorld.IsFreeRoam));
        }

        private IEnumerator ClientPre(string arg)
        {
            if (PreDone) yield break;
            PreMark();
            var a = arg.Split(';');
            var hostMods = a[0].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var hostView = a[1].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            var mine = LoadedToolkitMods();
            yield return Until(() => Net.HostToolkit != PeerState.Unknown, 20f);
            Check("PRE-1 client: the host's toolkit is present", Net.HostToolkit == PeerState.Present, Net.HostToolkit.ToString());
            var seen = FourGuids.Where(g => Net.HostHasMod(g)).ToList();
            Check("PRE-1 client: HostHasMod is true exactly for the host's ToolkitMods", seen.OrderBy(x => x).SequenceEqual(hostMods.OrderBy(x => x)), $"client sees [{string.Join(",", seen)}], host has [{string.Join(",", hostMods)}]");
            Check("PRE-1 client: the host's peer list for this client equals the mods loaded here", hostView.OrderBy(x => x).SequenceEqual(mine.OrderBy(x => x)), $"host sees [{string.Join(",", hostView)}], here [{string.Join(",", mine)}]");
            Check("PRE-3 client: the world is the island, in free roam", ModWorld.Kind == WorldKind.Island && ModWorld.IsFreeRoam, $"{ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}");
            Check("PRE-3 client: both machines list the same player ids", Ids() == a[2], $"client {Ids()}, host {a[2]}");
        }

        private IEnumerator ClientPreVanilla()
        {
            if (PreDone) yield break;
            PreMark();
            yield return Until(() => Net.HostToolkit != PeerState.Unknown, 60f);
            Check("PRE-1 client: the host's toolkit state is known", Net.HostToolkit != PeerState.Unknown, Net.HostToolkit.ToString());
            if (Net.HostToolkit == PeerState.Absent)
                Check("PRE-1 client: HostHasMod is false for all four mods", FourGuids.All(g => !Net.HostHasMod(g)), string.Join(",", FourGuids.Where(g => Net.HostHasMod(g))));
            Check("PRE-3 client: the world is the island, in free roam", ModWorld.Kind == WorldKind.Island && ModWorld.IsFreeRoam, $"{ModWorld.Kind}, free roam {ModWorld.IsFreeRoam}");
        }

        // ================================================================== host

        private static readonly List<PlayerController> FocusFor = new List<PlayerController>();
        private static bool _focusPatched;

        // The CEO office button's camera focus goes to the presser: record which controller SetOwnerCameraFocus ran for.
        private static void FocusPrefix(PlayerController __instance, CameraFocus cameraFocus)
        {
            if (cameraFocus != null && cameraFocus.GetType().Name == "CameraFocusLookAt") FocusFor.Add(__instance);
        }

        private static void PatchFocus()
        {
            if (_focusPatched) return;
            _focusPatched = true;
            try
            {
                var m = AccessTools.Method(typeof(PlayerController), "SetOwnerCameraFocus");
                new Harmony("cwan.easybuttons.nettest").Patch(m, prefix: new HarmonyMethod(typeof(EbNetTest), nameof(FocusPrefix)));
            }
            catch (Exception e) { Info("the camera-focus watch isn't in place: " + e.Message); }
        }

        protected override IEnumerator HostCases()
        {
            bool partner = HasPartner;
            bool clientHasEb = partner && PartnerPeer != null && PartnerPeer.HasMod(EbGuid);
            Info($"EB net test scenario: host EB {HasEb}, client runs this test {partner}, client EB {clientHasEb}");
            yield return Guard("PRE", HostPreamble(), 120f);
            if (HasEb && partner && clientHasEb) yield return Guard("pairing A", PairingA(), 2700f);
            else if (HasEb && !partner) yield return Guard("EB-13", Eb13(), 120f);
            else if (!HasEb && partner && clientHasEb) yield return Guard("EB-12", Eb12(), 200f);
            else Info("nothing to check on this pairing from the host side");
        }

        // ------------------------------------------------------------------ the host's watch on one button

        private sealed class Watch : IDisposable
        {
            public TouchInteractButton B; public bool IsSwitch; public int Presses; public bool WasOn; public float StampBefore; private object _a;
            public Watch(TouchInteractButton b)
            {
                B = b; IsSwitch = b is TouchButtonSet; WasOn = b is TouchButtonSet s && s.IsOn(); StampBefore = Stamp(b);
                _a = Edition.Listen(b.onButtonPressed, () => Presses++);
            }
            public bool IsOn => B is TouchButtonSet s && s.IsOn();
            public bool PressedOnce => Presses == 1 && (!IsSwitch || IsOn != WasOn);
            public string Summary => IsSwitch ? $"on {WasOn} -> {IsOn}, ButtonPressed ran {Presses} time(s)" : $"ButtonPressed ran {Presses} time(s)";
            public void Dispose() { if (B) Edition.Unlisten(B.onButtonPressed, _a); }
        }

        /// <summary>
        /// The nearest pressable button of the loaded scene that Easy Buttons hooked (preferring a toggle switch).
        /// With a client in the session that is far from it, the host moves the client next to it first, so the button's
        /// chunk is loaded on both machines.
        /// </summary>
        private IEnumerator HostButton(string id, Action<TouchInteractButton> got)
        {
            var home = HomeOf(LocalPc(0));
            var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>().Where(x => x.networkObject != null && x.GetComponentInChildren<GrabInteract>()).ToArray();
            var b = PickButton(home, HasEb);
            Check($"{id} host: a button in the loaded scene to press", b != null, b ? $"#{IdOf(b)} {Path(b.transform)} ({b.GetType().Name}) at {b.transform.position}, {Vector3.Distance(b.transform.position, home):F0} m from the host; {all.Length} buttons loaded" : $"none of {all.Length} loaded buttons qualifies");
            if (b && HasPartner)
            {
                var client = ClientPlayers.FirstOrDefault(p => p != null);
                var cp = client != null ? (client.GameController as PlayerController) : null;
                float d = cp ? Vector3.Distance(CharacterPosition(cp), b.transform.position) : 0f;
                if (cp && d > 120f)
                {
                    float fy = b.transform.position.y - 1f;
                    if (Floor(b.transform.position + Vector3.up, 4f, out float f)) fy = f;
                    var at = new Vector3(b.transform.position.x + 1.5f, fy + 0.05f, b.transform.position.z);
                    var o = new Outcome();
                    yield return MoveRemotePlayer(client, at, Quaternion.identity, o, 3f, 25f);
                    Check($"{id} host: the client's character is moved next to the button (it was {d:F0} m away)", o.Ok, $"{o.Seconds:F1} s");
                    yield return Wait(4f);
                }
            }
            if (b && HasEb)
            {
                var o2 = new Outcome();
                yield return Until(() => CanPress(b), 4f, o2);   // not inside a cooldown from an earlier press
            }
            got(b);
        }

        private IEnumerator PairingA()
        {
            yield return Guard("EB-05", Eb05(), 200f);
            yield return Guard("EB-06", Eb06(), 200f);
            yield return Guard("EB-08", Eb08(), 400f);
            yield return Guard("EB-09", Eb09("EB-09", "eb09"), 100f);
            yield return Guard("EB-10", Eb10(), 400f);
            yield return Guard("EB-07", Eb07(), 600f);
            yield return Guard("EB-09 after Space", Eb09Space(), 900f);
            yield return Guard("EB-09 back on the island", EnsureIsland(), 900f);
        }

        // ------------------------------------------------------------------ EB-05

        private IEnumerator Eb05()
        {
            TouchInteractButton b = null;
            yield return HostButton("EB-05", x => b = x);
            if (!b) yield break;
            var w = new Watch(b);
            var client = ClientPlayers.FirstOrDefault(p => p != null);
            float t0 = Time.time;
            try
            {
                yield return Step("eb05", IdOf(b).ToString(), 60f);
                yield return Wait(0.5f);
                var presser = b.GetLastPresserController();
                var rpc = RpcSince(IdOf(b), t0);
                Check("EB-05 host: the client's press triggered the button once", w.PressedOnce, w.Summary);
                if (_rpcFallback.Value)
                    Check("EB-05 host: the press arrived as ClientButtonPressed from the client, through the RPC hook (RpcFallback)",
                        rpc.Count == 1 && !rpc[0].FromThisMachine && client?.Peer != null && rpc[0].Sender == client.Peer.ConnectionId,
                        $"seen [{string.Join(", ", rpc)}], client connection {client?.Peer?.ConnectionId}");
                else
                    Check("EB-05 host: the press came over the press channel, not as ClientButtonPressed", rpc.Count == 0, $"seen [{string.Join(", ", rpc)}]");
                Check("EB-05 host: Easy Buttons stamped timeSinceLastGrab (the press was held to the grab's rules)", Stamp(b) > w.StampBefore && Time.time - Stamp(b) < 10f, $"stamp {Stamp(b):F1}, before {w.StampBefore:F1}, now {Time.time:F1}");
                Check("EB-05 host: GetLastPresserController() is the client's player 1", client != null && presser != null && presser == client.GameController as PlayerController, $"presser {(presser ? presser.GetPlayerName() : "none")}, client P1 {client}");
            }
            finally { w.Dispose(); }
        }

        // ------------------------------------------------------------------ EB-06

        private IEnumerator Eb06()
        {
            yield return Wait(2.5f);
            TouchInteractButton b = null;
            yield return HostButton("EB-06", x => b = x);
            if (!b) yield break;
            var host = Net.LocalPlayers.FirstOrDefault();
            var w = new Watch(b);
            int mark = _log.Count;
            try
            {
                Press(b, host);   // the host's own F, as player 1
                yield return Step("eb06", IdOf(b).ToString(), 60f);
                yield return Wait(1f);
                Check("EB-06 host: the host's press triggered once and the client's press inside the 2 s was dropped", w.PressedOnce, w.Summary);
                Check("EB-06 host: the dropped press didn't change the presser (still the host's player 1)", b.GetLastPresserController() == (LocalPc(0)), $"presser {(b.GetLastPresserController() ? b.GetLastPresserController().GetPlayerName() : "none")}");
                Check("EB-06 host: nothing was logged as an error", Errors(mark) == 0, ErrorText(mark));
            }
            finally { w.Dispose(); }
        }

        // ------------------------------------------------------------------ EB-07 (S-EB1)

        private IEnumerator Eb07()
        {
            yield return Wait(2.5f);
            yield return Step("eb07join", "", 200f);
            var rc = new Outcome();
            yield return RefreshClientPlayers(rc);
            var p1 = ClientPlayers.ElementAtOrDefault(0); var p2 = ClientPlayers.ElementAtOrDefault(1);
            Check("EB-07 host: the client's two local players are both here", rc.Ok && p1 != null && p2 != null && p1 != p2, $"{ClientPlayers.Count} player(s): {string.Join(", ", ClientPlayers.Select(p => p?.ToString() ?? "null"))}");
            if (p1 == null || p2 == null) { yield return Step("eb07drop", "", 100f); yield break; }
            TouchInteractButton b = null;
            yield return HostButton("EB-07", x => b = x);
            if (!b) { yield return Step("eb07drop", "", 100f); yield break; }
            var w = new Watch(b);
            try
            {
                yield return StepFor(1, "eb07press", IdOf(b).ToString(), 60f);
                yield return Wait(0.5f);
                var presser = b.GetLastPresserController();
                Check("EB-07 host: player 2's press triggered the button once", w.PressedOnce, w.Summary);
                var want = _rpcFallback.Value ? p1 : p2;   // the RPC carries no local player: the fallback records the client's player 1
                Check($"EB-07 host: GetLastPresserController() is the client's player {(want == p1 ? "1 (RpcFallback: the RPC can't tell split-screen players apart)" : "2")}",
                    presser != null && presser == want.GameController as PlayerController,
                    $"recorded {(presser ? presser.GetPlayerName() : "none")} ({(presser == p1.GameController as PlayerController ? "player 1" : presser == p2.GameController as PlayerController ? "player 2" : "other")}); P1 {p1}, P2 {p2}");
            }
            finally { w.Dispose(); }

            // the CEO office button: its camera focus goes to the presser
            var spot = CeoSpot();
            if (spot.HasValue)
            {
                var o = new Outcome();
                yield return MoveRemotePlayer(p2, spot.Value, Quaternion.identity, o, 6f, 25f);
                yield return MoveRemotePlayer(p1, spot.Value + new Vector3(2f, 0f, 0f), Quaternion.identity, new Outcome(), 6f, 25f);
                Info($"EB-07: client players moved to the CEO spot ({o.Ok})");
                yield return Wait(4f);
            }
            var ceo = FindCeo();
            if (!ceo) { Skip("EB-07 host: player 2 presses the CEO office button and its camera focus goes to player 2", "no CEO office button loaded: set [EBNet] CeoSpot"); }
            else
            {
                Info($"EB-07: the CEO office button is #{IdOf(ceo)} at {ceo.transform.position}");
                PatchFocus();
                FocusFor.Clear();
                yield return StepFor(1, "eb07ceo", IdOf(ceo).ToString(), 60f);
                yield return Wait(1.5f);
                var pc2 = p2.GameController as PlayerController; var pc1 = p1.GameController as PlayerController;
                bool fb = _rpcFallback.Value;
                Check(fb ? "EB-07 host: the CEO button's camera focus goes to player 1 (RpcFallback: the RPC can't tell split-screen players apart)"
                         : "EB-07 host: the CEO button's camera focus goes to player 2, not player 1",
                    fb ? FocusFor.Contains(pc1) && !FocusFor.Contains(pc2) : FocusFor.Contains(pc2) && !FocusFor.Contains(pc1),
                    $"focus set for [{string.Join(", ", FocusFor.Select(f => f ? f.GetPlayerName() : "null"))}]; P1 {(pc1 ? pc1.GetPlayerName() : "?")}, P2 {(pc2 ? pc2.GetPlayerName() : "?")}");
            }
            yield return Step("eb07drop", "", 100f);
        }

        // ------------------------------------------------------------------ EB-08

        private IEnumerator Eb08()
        {
            var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>()
                .Where(b => b.networkObject != null && b.GetComponentInChildren<GrabInteract>() && For(b) != null)
                .Where(b => Vector3.Distance(b.transform.position, HomeOf(LocalPc(0))) < 400f).ToList();
            Check("EB-08 host: hooked buttons near the start to compare", all.Count > 0, $"{all.Count} buttons");
            if (all.Count == 0) yield break;
            yield return Step("eb08start", "", 30f);
            int per = 45;
            for (int i = 0; i < all.Count; i += per)
            {
                var batch = all.Skip(i).Take(per).Select(b => $"{IdOf(b)}:{(Locally(b) ? 1 : 0)}{(b.IsButtonEnabled() ? 1 : 0)}");
                yield return Step("eb08", string.Join(",", batch), 40f);
            }
            yield return Step("eb08end", all.Count.ToString(), 30f);
        }

        // ------------------------------------------------------------------ EB-09

        private IEnumerator Eb09(string id, string step)
        {
            yield return Step(step, id, 60f);
        }

        private static ModPlayer HostPlayer() => Net.Players.FirstOrDefault(p => p.IsLocal && p.LocalIndex == 0);

        private IEnumerator Eb09Space()
        {
            if (!_space.Value) { Skip("EB-09 (after Space) host: the round trip to Space and back", "[EBNet] Space is off (enable it on the last test of a session)"); yield break; }
            if (typeof(ModWorld).GetMethod("Travel") == null) { Skip("EB-09 (after Space) host: the round trip to Space and back", "ModWorld.Travel needs toolkit 0.4.5"); yield break; }
            for (int leg = 0; leg < 2; leg++)
            {
                var to = leg == 0 ? WorldKind.Space : WorldKind.Island;
                var r = Travel(HostPlayer(), to);   // always the host's own local player 1, looked up fresh (the character is new after a trip)
                Check($"EB-09 (after Space) host: the trip {(leg == 0 ? "there" : "back")} starts ({to})", r == "Started", r);
                if (r != "Started") yield break;
                StartCoroutine(AnswerPrompts(() => ModWorld.Kind == to, 150f));
                yield return Step("ebgo", to.ToString(), 280f);
                var o = new Outcome();
                yield return Until(() => ModWorld.Kind == to && GameReadyLocal(), 150f, o);
                Check($"EB-09 (after Space) host: the host arrives ({to})", o.Ok, $"{o.Seconds:F0} s");
                if (!o.Ok) yield break;
                yield return Wait(15f);
            }
            yield return Step("eb09", "EB-09 (after Space)", 90f);
        }

        /// <summary>Whatever a Space case did, both machines end on the island, or this fails loudly (every later test needs it).</summary>
        private IEnumerator EnsureIsland()
        {
            for (int tries = 0; tries < 3 && ModWorld.Kind != WorldKind.Island; tries++)
            {
                var r = Travel(HostPlayer(), WorldKind.Island);
                Info($"back to the island, try {tries + 1}: {r}");
                if (r == "Started")
                {
                    StartCoroutine(AnswerPrompts(() => ModWorld.Kind == WorldKind.Island, 150f));
                    yield return Step("ebgo", WorldKind.Island.ToString(), 280f);
                    yield return Until(() => ModWorld.Kind == WorldKind.Island && GameReadyLocal(), 150f);
                    yield return Wait(10f);
                }
                else yield return Wait(10f);
            }
            Check("EB-09 (after Space) host: this machine is on the island at the end of the Space case", ModWorld.Kind == WorldKind.Island, ModWorld.Kind.ToString());
            if (HasPartner) yield return Step("ebisland", "", 200f);
        }

        // ------------------------------------------------------------------ EB-10

        private IEnumerator Eb10()
        {
            var home = HomeOf(LocalPc(0));
            var remote = ClientPlayers.FirstOrDefault(p => p != null) ?? RemotePlayer;
            if (remote == null) { Check("EB-10 host: a client player to move", false); yield break; }
            TouchInteractButton wall = null; Side side = null;
            foreach (var cand in UnityEngine.Object.FindObjectsOfType<TouchInteractButton>()
                .Where(b => b.networkObject != null && !b.GetComponentInParent<PlayerVehicle>() && !IsCeo(b) && b.GetComponentInChildren<GrabInteract>() && For(b) != null && Vector3.Distance(b.transform.position, home) < 150f)
                .OrderBy(b => Vector3.Distance(b.transform.position, home)).Take(25))
            {
                var s = FindSide(cand);
                if (s != null && s.Height > 0.6f && s.Height < 1.25f) { wall = cand; side = s; break; }
            }
            Check("EB-10 host: a free-standing wall button with room to stand at", wall != null, wall ? $"#{IdOf(wall)} {Path(wall.transform)}, {side.Height:F2} m up" : "none within 150 m of the start");
            if (wall == null) yield break;
            foreach (float gap in new[] { 0.5f, 1.0f })
            {
                var face = Closest(side.C, side.C.bounds.center + side.Out * 3f);
                var at = new Vector3(face.x, side.FloorY + 0.02f, face.z) + side.Out * gap;
                var o = new Outcome();
                yield return MoveRemotePlayer(remote, at, Quaternion.LookRotation(-side.Out), o, 2f, 20f);
                Check($"EB-10 host: the client's character stands {gap:0.0} m from the button", o.Ok, $"{o.Seconds:F1} s");
                // the fallen-over character after a teleport: keep waking it while the client measures
                var rc = (remote.GameController as PlayerController)?.GetPlayerCharacter()?.GetRagdollController();
                float next = 0f;
                yield return StepFor(0, "eb10", string.Join("|", IdOf(wall), Fx(gap)), 60f, () =>
                {
                    if (rc && Time.realtimeSinceStartup > next) { next = Time.realtimeSinceStartup + 0.25f; if (!rc.IsActiveRagdoll() || rc.IsKnockedout()) rc.Wakeup(true); }
                });
            }
        }

        // The wall button's side to stand on (the same geometry as EasyButtonsSelfTest, with any player's body ignored).
        private sealed class Side { public Collider C; public Vector3 Out; public float FloorY; public float Height => C.bounds.center.y - FloorY; }
        private static bool IsBody(Collider c)
        {
            string l = LayerMask.LayerToName(c.gameObject.layer);
            return l == "Ragdoll" || l == "OnlyRagdoll" || c.GetComponentInParent<PlayerCharacter>() != null;
        }
        private static bool Floor(Vector3 from, float down, out float y)
        {
            var hits = Physics.RaycastAll(from, Vector3.down, down, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
            foreach (var h in hits) { if (IsBody(h.collider)) continue; y = h.point.y; return true; }
            y = 0; return false;
        }
        private static Collider GrabCollider(GrabInteract g)
        {
            if (!g) return null;
            var all = g.GetComponentsInChildren<Collider>(true);
            return all.FirstOrDefault(c => c && !c.isTrigger && c.enabled && c.gameObject.activeInHierarchy) ?? all.FirstOrDefault(c => !c.isTrigger);
        }
        private static Vector3 Closest(Collider c, Vector3 p) => c is MeshCollider mc && !mc.convex ? c.bounds.ClosestPoint(p) : c.ClosestPoint(p);
        private static Side FindSide(TouchInteractButton b)
        {
            var c = GrabCollider(b.GetComponentInChildren<GrabInteract>());
            if (!c || !c.enabled || !c.gameObject.activeInHierarchy) return null;
            Vector3 cc = c.bounds.center;
            float ext = Mathf.Max(c.bounds.extents.x, c.bounds.extents.z);
            for (int i = 0; i < 16; i++)
            {
                var d = new Vector3(Mathf.Cos(i * Mathf.PI / 8f), 0f, Mathf.Sin(i * Mathf.PI / 8f));
                var q = cc + d * (ext + 0.45f);
                if (!Floor(new Vector3(q.x, cc.y + 0.3f, q.z), 3f, out float fy)) continue;
                float h = cc.y - fy;
                if (h < 0.1f || h > 2.2f) continue;
                bool blocked = Physics.OverlapCapsule(new Vector3(q.x, fy + 0.4f, q.z), new Vector3(q.x, fy + 1.3f, q.z), 0.25f, ~0, QueryTriggerInteraction.Ignore)
                    .Any(o => !IsBody(o) && !o.transform.IsChildOf(b.transform));
                if (blocked) continue;
                if (Physics.Linecast(new Vector3(q.x, cc.y, q.z), cc, out var hit, ~0, QueryTriggerInteraction.Ignore) && !hit.collider.transform.IsChildOf(b.transform) && !IsBody(hit.collider)) continue;
                return new Side { C = c, Out = d, FloorY = fy };
            }
            return null;
        }
        /// <summary>The toolkit's PriorityRange measure: along the ground from the hips to the collider (infinite outside its vertical band).</summary>
        private static float Flat(Collider c, Vector3 hips)
        {
            if (!c || !c.enabled || !c.gameObject.activeInHierarchy) return float.PositiveInfinity;
            var b = c.bounds;
            if (b.max.y < hips.y - 0.6f || b.min.y > hips.y + 1.2f) return float.PositiveInfinity;
            var q = Closest(c, new Vector3(hips.x, Mathf.Clamp(hips.y, b.min.y, b.max.y), hips.z));
            return new Vector2(q.x - hips.x, q.z - hips.z).magnitude;
        }

        // ------------------------------------------------------------------ EB-12 and EB-13

        private IEnumerator Eb12()
        {
            Check("EB-12 host: this host has the toolkit but not Easy Buttons", !HasEb && PluginLoaded("cwan.moddingtoolkit"));
            TouchInteractButton b = null;
            yield return HostButton("EB-12", x => b = x);
            if (!b) yield break;
            var w = new Watch(b);
            try
            {
                yield return Step("eb12", IdOf(b).ToString(), 90f);
                yield return Wait(0.5f);
                Check("EB-12 host: the client's press triggered the button once (the vanilla host path)", w.PressedOnce, w.Summary);
                Check("EB-12 host: a host without Easy Buttons records no presser", b.GetLastPresserController() == null, b.GetLastPresserController() ? b.GetLastPresserController().GetPlayerName() : "none");
            }
            finally { w.Dispose(); }
        }

        private IEnumerator Eb13()
        {
            // The client is vanilla (its NetPartner observer logs). The host presses as player 1 with F.
            var remote = RemotePlayer;
            Check("EB-13 host: a vanilla client's player is here", remote != null);
            yield return Wait(3f);
            TouchInteractButton b = null;
            yield return HostButton("EB-13", x => b = x);
            if (!b) yield break;
            var w = new Watch(b);
            try
            {
                Info($"EB-13: pressing #{IdOf(b)} ({Path(b.transform)}); the client's log should show 'observe: ButtonPressed #{IdOf(b)}' once");
                Press(b, Net.LocalPlayers.FirstOrDefault());
                yield return Wait(2f);
                Check("EB-13 host: the host's press triggered the button once", w.PressedOnce, w.Summary);
                Check("EB-13 host: the host recorded itself as the presser", b.GetLastPresserController() == LocalPc(0), b.GetLastPresserController() ? b.GetLastPresserController().GetPlayerName() : "none");
            }
            finally { w.Dispose(); }
            Info("EB-13: the vanilla client's grab (human) must trigger once and never reach Easy Buttons' RPC guard (no 'A client's press' line in this log)");
        }

        // ================================================================== client steps

        protected override IEnumerator ClientStep(string name, string arg, int player, Action<string> detail)
        {
            switch (name)
            {
                case "pre": return ClientPre(arg);
                case "eb05": return ClientPress("EB-05", arg, player, true);
                case "eb06": return CEb06(arg);
                case "eb07join": return CEb07Join();
                case "eb07press": return ClientPress("EB-07", arg, player, true);
                case "eb07ceo": return CEb07Ceo(arg, player);
                case "eb07drop": return CEb07Drop();
                case "eb08start": return CEb08Start();
                case "eb08": return CEb08(arg);
                case "eb08end": return CEb08End(arg);
                case "eb09": return CEb09(arg);
                case "ebgo": return CGo(arg);
                case "ebisland": return CIsland();
                case "eb10": return CEb10(arg);
                case "eb12": return CEb12(arg);
                default: return base.ClientStep(name, arg, player, detail);
            }
        }

        private static IEnumerator FindButton(string id, uint netId, Action<TouchInteractButton> got)
        {
            TouchInteractButton b = null;
            yield return Until(() => (b = ById(netId)) != null, 15f);
            Check($"{id} client: the host's switch #{netId} exists here", b != null, b ? Path(b.transform) : "not found by network id");
            got(b);
        }

        /// <summary>
        /// A press from this client's player <paramref name="player"/> on a switch, and what this machine sees of it: it flips, the
        /// game's ButtonPressed ran once here (the host's echo), the animation, the cooldown. <paramref name="viaMod"/>: with Easy Buttons.
        /// </summary>
        private IEnumerator ClientPress(string id, string arg, int player, bool viaMod)
        {
            TouchInteractButton b = null;
            yield return FindButton(id, uint.Parse(arg), x => b = x);
            if (!b) yield break;
            var set = b as TouchButtonSet;
            var who = Mine(player);
            bool offered = HasEb && CanPress(b);
            Check($"{id} client: Easy Buttons offers the button to player {player + 1} (CanPress)", offered, $"EB loaded {HasEb}, on {EbOn}, enabled {b.IsButtonEnabled()}, locally disabled {Locally(b)}, hooked {(HasEb && For(b) != null)}");
            if (!offered || who == null) yield break;
            bool was = set != null && set.IsOn();
            int pressed = 0; var count = Edition.Listen(b.onButtonPressed, () => pressed++);
            var anim = b.GetComponent<Animation>();
            bool animated = false;
            try
            {
                Press(b, who);
                Check($"{id} client: right after the press CanPress is false (the client's own 2 s cooldown)", !CanPress(b));
                float t0 = Time.realtimeSinceStartup;
                var o = new Outcome();
                while (Time.realtimeSinceStartup - t0 < 1.5f)
                {
                    if (anim && anim.isPlaying) animated = true;
                    bool triggered = set != null ? set.IsOn() != was : pressed > 0;
                    if (!o.Ok && triggered) { o.Ok = true; o.Seconds = Time.realtimeSinceStartup - t0; }
                    yield return null;
                }
                if (set != null) Check($"{id} client: the switch flips within 1 s", o.Ok && o.Seconds <= 1f, $"on {was} -> {set.IsOn()}, {(o.Ok ? o.Seconds.ToString("F2") + " s" : "never")}");
                else Check($"{id} client: the host's echo arrives within 1 s", o.Ok && o.Seconds <= 1f, $"{(o.Ok ? o.Seconds.ToString("F2") + " s" : "never")}");
                Check($"{id} client: ButtonPressed ran once here (from the host's echo, not locally as well)", pressed == 1, $"{pressed} time(s)");
                if (anim) Check($"{id} client: the press animation played", animated);
                else Skip($"{id} client: the press animation played", "this button has no Animation");
            }
            finally { Edition.Unlisten(b.onButtonPressed, count); }
        }

        private IEnumerator CEb06(string arg)
        {
            TouchInteractButton b = null;
            yield return FindButton("EB-06", uint.Parse(arg), x => b = x);
            if (!b) yield break;
            var who = Mine(0);
            int mark = _log.Count;
            int pressed = 0; var count = Edition.Listen(b.onButtonPressed, () => pressed++);
            try
            {
                bool offered = CanPress(b);   // the host's press doesn't stamp this machine's cooldown
                Check("EB-06 client: the button is still offered here right after the host's press", offered, $"CanPress {offered}");
                if (offered) Press(b, who);
                yield return Wait(2.5f);
                Check("EB-06 client: the host's press reached this machine once (the client's own was dropped, not echoed)", pressed == 1, $"ButtonPressed ran {pressed} time(s)");
                Check("EB-06 client: no error was logged here", Errors(mark) == 0, ErrorText(mark));
                Check("EB-06 client: about 2 s after its press CanPress is true again", CanPress(b), $"CanPress {CanPress(b)}");
            }
            finally { Edition.Unlisten(b.onButtonPressed, count); }
        }

        private IEnumerator CEb07Join()
        {
            var o = new Outcome();
            yield return JoinLocalPlayer(o);
            Check("EB-07 client: split-screen player 2 joins", o.Ok && LocalPcs().Count == 2, $"{LocalPcs().Count} local players");
        }

        private IEnumerator CEb07Ceo(string arg, int player)
        {
            TouchInteractButton b = null;
            yield return FindButton("EB-07", uint.Parse(arg), x => b = x);
            if (!b) yield break;
            Check("EB-07 client: the CEO office button is offered here (the host has Easy Buttons)", CanPress(b), $"HostHasMod {Net.HostHasMod(EbGuid)}");
            Press(b, Mine(player));
            yield return Wait(1f);
        }

        private IEnumerator CEb07Drop()
        {
            yield return DropJoinedPlayers();
            yield return Wait(2f);
            Check("EB-07 client: split-screen is back to one player", LocalPcs().Count == 1, $"{LocalPcs().Count}");
        }

        // EB-08 state, kept across the batches
        private static int _cmp, _missing; private static readonly List<string> Bad = new List<string>();

        private IEnumerator CEb08Start() { _cmp = _missing = 0; Bad.Clear(); yield break; }

        private IEnumerator CEb08(string arg)
        {
            var here = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>().Where(b => b.networkObject != null).GroupBy(IdOf).ToDictionary(g => g.Key, g => g.First());
            foreach (var item in arg.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = item.Split(':');
                uint id = uint.Parse(kv[0]);
                if (!here.TryGetValue(id, out var b)) { _missing++; continue; }
                _cmp++;
                string mine = $"{(Locally(b) ? 1 : 0)}{(b.IsButtonEnabled() ? 1 : 0)}";
                if (mine != kv[1]) Bad.Add($"#{id} {Path(b.transform, 2)} host {kv[1]} here {mine}");
            }
            yield break;
        }

        private IEnumerator CEb08End(string hostCount)
        {
            Check("EB-08 client: a dud flag (locally disabled) and the enabled flag agree with the host's for every button both machines have", _cmp > 0 && Bad.Count == 0,
                $"{_cmp} compared, {_missing} of the host's {hostCount} not loaded here, {Bad.Count} differ: {string.Join("; ", Bad.Take(4))}");
            yield break;
        }

        private IEnumerator CEb09(string id)
        {
            var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>();
            int withGrab = 0, noHandle = 0, noNet = 0; var missed = new List<string>();
            foreach (var b in all)
            {
                var g = b.GetComponentInChildren<GrabInteract>();
                if (!g || g.isGrabbableFunc == null) continue;   // not hooked up by the game (yet)
                withGrab++;
                if (b.networkObject == null) { noNet++; if (missed.Count < 4) missed.Add("no networkObject " + Path(b.transform)); }
                if (HasEb && For(b) == null) { noHandle++; if (missed.Count < 4) missed.Add("no handle " + Path(b.transform)); }
            }
            Check($"{id} client: every button with a GrabInteract has an Easy Buttons handle", HasEb && withGrab > 0 && noHandle == 0, $"{withGrab} buttons, {noHandle} without: {string.Join(", ", missed)}");
            Check($"{id} client: none of them has a null networkObject (that press would stay local)", noNet == 0, $"{noNet} of {withGrab}");
            yield break;
        }

        private IEnumerator CGo(string to)
        {
            var kind = (WorldKind)Enum.Parse(typeof(WorldKind), to);
            StartCoroutine(AnswerPrompts(() => ModWorld.Kind == kind, 150f));
            var o = new Outcome();
            yield return Until(() => ModWorld.Kind == kind && GameReadyLocal(), 200f, o);
            Check($"EB-09 (after Space) client: arrives in {to}", o.Ok, $"{o.Seconds:F0} s, kind {ModWorld.Kind}");
            if (o.Ok) yield return Wait(15f);
        }

        private IEnumerator CIsland()
        {
            StartCoroutine(AnswerPrompts(() => ModWorld.Kind == WorldKind.Island, 60f));
            var o = new Outcome();
            yield return Until(() => ModWorld.Kind == WorldKind.Island && GameReadyLocal(), 90f, o);
            Check("EB-09 (after Space) client: this machine is on the island at the end of the Space case", o.Ok, $"{ModWorld.Kind}, {o.Seconds:F0} s");
        }

        private IEnumerator CEb10(string arg)
        {
            var a = arg.Split('|');
            TouchInteractButton b = null;
            yield return FindButton("EB-10", uint.Parse(a[0]), x => b = x);
            if (!b) yield break;
            float gap = Px(a[1]);
            var h = For(b);
            var me = Mine(0);
            var hips = LocalPc(0) ? LocalPc(0).GetPlayerTransform() : null;
            var c = GrabCollider(b.GetComponentInChildren<GrabInteract>());
            if (h == null || me == null || !hips || !c) { Check($"EB-10 client: the pieces to measure with ({gap:0.0} m)", false, $"handle {h != null}, player {me != null}, hips {(bool)hips}, collider {(bool)c}"); yield break; }
            yield return Wait(1.5f);
            float flat = Flat(c, hips.position);
            bool got = false;
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 2f) { if (h.IsTargetedBy(me)) got = true; yield return null; }
            // The host's teleport leaves the player lying down at times; judge by the toolkit's own measure (flat), as the self-test does.
            const float reach = 0.8f;
            Info($"EB-10: standing {gap:0.0} m out, flat distance {flat:0.00} m, targeted {got}, hips {hips.position}");
            if (flat <= reach - 0.05f) Check($"EB-10 client: at {gap:0.0} m (flat {flat:0.00} m, inside the {reach} m reach) the button is offered to player 1", got, $"targeted {got}");
            else if (flat >= reach + 0.05f) Check($"EB-10 client: at {gap:0.0} m (flat {flat:0.00} m, outside the {reach} m reach) the button is not offered", !got, $"targeted {got}");
            else Skip($"EB-10 client: at {gap:0.0} m", $"flat {flat:0.00} m is within 5 cm of the reach edge");
        }

        private IEnumerator CEb12(string arg)
        {
            Check("EB-12 client: the host has the toolkit but not Easy Buttons (HostHasMod false)", Net.HostToolkit == PeerState.Present && !Net.HostHasMod(EbGuid), $"toolkit {Net.HostToolkit}, has EB {Net.HostHasMod(EbGuid)}");
            yield return CeoRefused("EB-12");
            yield return ClientPress("EB-12", arg, 0, true);
        }

        /// <summary>EB-03 and EB-12: with a host that lacks Easy Buttons the CEO office button isn't offered.</summary>
        private IEnumerator CeoRefused(string id)
        {
            var spot = CeoSpot();
            TouchInteractButton ceo = FindCeo();
            if (!ceo) { yield return Wait(2f); ceo = FindCeo(); }
            if (!ceo) { Skip($"{id} client: the CEO office button isn't offered", "no CEO office button loaded here: stage this player near it ([Stage] Spots on the vanilla host, or [EBNet] CeoSpot with the host driving)"); yield break; }
            bool enabled = ceo.IsButtonEnabled(), local = Locally(ceo), grab = ceo.GetComponentInChildren<GrabInteract>() && ceo.GetComponentInChildren<GrabInteract>().IsGrabbable();
            bool offered = CanPress(ceo);
            Check($"{id} client: CanPress(CEO office button) is false while the host lacks Easy Buttons", !offered, $"CanPress {offered}; HostHasMod {Net.HostHasMod(EbGuid)}; button enabled {enabled}, locally disabled {local}, grabbable {grab}, hooked {For(ceo) != null}");
            Check($"{id} client: the refusal is the CEO rule (the button is otherwise pressable: enabled, not disabled, off cooldown)", enabled && !local && grab, $"enabled {enabled}, locally disabled {local}, grabbable {grab}");
        }

        // ================================================================== pairing E: a vanilla host

        protected override IEnumerator ClientCases()
        {
            yield return Wait(_settle.Value);
            yield return Guard("PRE", ClientPreVanilla(), 90f);
            Check("EB-01 client: Easy Buttons is loaded and on", HasEb && EbOn, $"loaded {HasEb}, on {EbOn}");
            if (!HasEb || !EbOn) yield break;
            yield return Guard("EB-01", Eb01(), 120f);
            yield return Guard("EB-02", Eb02(), 120f);
            yield return Guard("EB-03", CeoRefused("EB-03"), 60f);
            Skip("EB-04 client: host and client press within 2 s", "needs a press on the vanilla host; NetPartner has no press action (kit gap)");
        }

        private TouchInteractButton ClientPick(string id)
        {
            var home = HomeOf(LocalPc(0));
            var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>().Where(x => x.networkObject != null && x.GetComponentInChildren<GrabInteract>()).ToArray();
            var b = PickButton(home, true);
            Check($"{id} client: a button in the loaded scene that Easy Buttons offers", b != null, b ? $"#{IdOf(b)} {Path(b.transform)} ({b.GetType().Name}) at {b.transform.position}, {Vector3.Distance(b.transform.position, home):F0} m away; {all.Length} buttons loaded; player at {home}" : $"none of {all.Length} loaded buttons qualifies; player at {home}");
            return b;
        }

        private IEnumerator Eb01()
        {
            var b = ClientPick("EB-01");
            if (!b) yield break;
            Info($"EB-01: pressing #{IdOf(b)}; on the host grep 'observe: ButtonPressed #{IdOf(b)}' (once)");
            yield return ClientPress("EB-01", IdOf(b).ToString(), 0, true);
            yield return Wait(2.5f);
        }

        private IEnumerator Eb02()
        {
            var b = ClientPick("EB-02");
            if (!b) yield break;
            var set = b as TouchButtonSet;
            Info($"EB-02: tapping #{IdOf(b)} twice, 0.5 s apart; on the host grep 'observe: ButtonPressed #{IdOf(b)}' (once)");
            bool was = set != null && set.IsOn();
            int pressed = 0; var count = Edition.Listen(b.onButtonPressed, () => pressed++);
            try
            {
                var who = Mine(0);
                Check("EB-02 client: the first tap goes through (CanPress true)", CanPress(b));
                Press(b, who);
                Check("EB-02 client: CanPress is false right after the first press", !CanPress(b));
                yield return Wait(0.5f);
                bool second = CanPress(b);
                Check("EB-02 client: CanPress is still false 0.5 s later, so the second tap is never sent", !second, $"CanPress {second}");
                if (second) Press(b, who);   // what a client without the cooldown would do
                yield return Wait(2f);
                if (set != null) Check("EB-02 client: the switch toggled once for everyone (it is flipped, not flipped back)", set.IsOn() != was, $"on {was} -> {set.IsOn()}");
                Check("EB-02 client: ButtonPressed ran once here", pressed == 1, $"{pressed} time(s)");
            }
            finally { Edition.Unlisten(b.onButtonPressed, count); }
            yield return Wait(2.5f);
        }
    }
}
