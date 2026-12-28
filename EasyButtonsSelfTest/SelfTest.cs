// Easy Buttons' in-game test. Never released. Run it with EasyButtonsSelfTest/run.sh:
// offline, slot 5 of the copy, and the toolkit's runner puts the copy back afterwards.
// Presses go through the interactor's private RequestEnter, which is what its Update calls on the key after the same checks.
// Builds for both editions: private game members are plain C# (IgnoresAccessChecksTo on Steam, the interop's properties on
// Game Pass); the few calls that differ are in Mono/ and Il2Cpp/Edition.
// "[selftest] EB|reach|..." rows are the reach measurements behind Buttons.Reach; "EB|car|..." the car-button numbers.
// Shots = true in the cfg (CFG='Shots = true') adds pictures of the outline: day and night, from behind the player and the side.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Configuration;
using EasyButtons;
using ModdingToolkit;
using ModdingToolkit.Testing;
using UnityEngine;
using UnityEngine.Events;

namespace EasyButtonsSelfTest
{
    [BepInPlugin("cwan.easybuttonsselftest", "EasyButtonsSelfTest", "0.0.1")]
    [BepInDependency("cwan.moddingtoolkit")]
    // Soft, so a mod that failed to load is a FAIL line here instead of a silent skip of the whole test.
    [BepInDependency("cwan.easybuttons", BepInDependency.DependencyFlags.SoftDependency)]
    public class SelfTest : SelfTestPlugin
    {
        protected override float SectionLimit => 600f;

        // Vehicles with a red button (the reach probe, 2026-12-14), the plainest first.
        private static readonly string[] CarGuids =
        {
            "eccad1f5-dcf1-445f-8432-2a177628e547", // Estate
            "dfc882ff-731d-45e9-9095-bfcb8b343ea3", // Ambulance
            "037b1f7c-871e-4c44-8c0f-451bb24805ac", // FBI
            "19bf8e6a-27f9-4db9-9706-1b603438d28d", // DeliveryTruck
        };

        private readonly ConfigEntry<bool> _shots;
        private static int _mask;
        private static Vector3 _home;

        // Player 1 standing at the start: hip height over the floor, and which hip axis points up. "Upright" later is
        // measured against these, not a guessed height (the rig's hips sit lower than they look).
        private static float _standHip = -1f;
        private static Vector3 _hipUpLocal = Vector3.up;
        private static float UprightHip => _standHip >= 0.3f ? _standHip * 0.75f : 0.35f;
        private static float Tilt(Transform h) => Vector3.Angle(h.TransformDirection(_hipUpLocal), Vector3.up);
        private static bool KnockedOut()
        {
            var rc = Pc && Pc.GetPlayerCharacter() ? Pc.GetPlayerCharacter().GetRagdollController() : null;
            return rc && (rc.IsKnockedout() || !rc.IsActiveRagdoll());
        }
        private static string Pose(float floorY)
        {
            var h = Hips;
            return h ? $"hipAboveFloor={h.position.y - floorY:F2}|tilt={Tilt(h):F0}|ko={KnockedOut()}" : "hips=none";
        }

        private static IEnumerator Baseline()
        {
            Vector3 last = Vector3.positiveInfinity;
            float t0 = Now, since = -1f;
            int woke = 0;
            while (Now - t0 < 8f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                // A save can start player 1 knocked out, and nothing wakes them without input (both laptop copies' saves,
                // Steam slot 5 and Game Pass slot 1): stand them up, as StandAt does.
                var ch = Pc ? Pc.GetPlayerCharacter() : null;
                var rc = ch ? ch.GetRagdollController() : null;
                if (rc && (!rc.IsActiveRagdoll() || rc.IsKnockedout())) { rc.Wakeup(true); woke++; }
                var h = Hips;
                if (!h) continue;
                bool still = (h.position - last).magnitude < 0.02f;
                last = h.position;
                if (!still || KnockedOut()) { since = -1f; continue; }
                if (since < 0f) since = Now;
                else if (Now - since >= 1f) break;
            }
            var hh = Hips;
            if (hh && !KnockedOut() && Floor(hh.position + Vector3.up * 0.1f, 3f, out float fy))
            {
                _standHip = hh.position.y - fy;
                _hipUpLocal = hh.InverseTransformDirection(Vector3.up);
            }
            Row("baseline", $"standHip={_standHip:F2}|uprightFrom={UprightHip:F2}|hipUpLocal={_hipUpLocal}|ko={KnockedOut()}|wakeups={woke}|took={Now - t0:F1}");
        }

        public SelfTest()
        {
            _shots = Config.Bind("SelfTest", "Shots", false, "Also take pictures of the outline (day and night, behind and beside the player).");
            // The runner's load check reads BepInEx's header in this cfg by the end of the chainloader, and BepInEx writes it
            // only when a bind adds a key. When the runner's cfg already holds every key (CFG='Shots = true'), save it here.
            Config.Save();
        }

        // ================================================================== helpers

        private static PlayerController Pc => LocalPc(0);
        private static ModPlayer P1 => Pc ? Net.PlayerFor(Pc) : null;
        private static Transform Hips => Pc ? Pc.GetPlayerTransform() : null;
        private static float Now => Time.realtimeSinceStartup;
        private static void Row(string kind, string s) => Info("EB|" + kind + "|" + s);

        private static string PathOf(Transform t, int n = 4)
        {
            var parts = new List<string>();
            for (int i = 0; t && i < n; i++, t = t.parent) parts.Add(t.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static IActionEnterExitInteract NearbyAction() => Pc ? Pc.GetPlayerControllerInteractor().nearbyAction : null;
        private static Component Nearby() => Edition.AsComponent(NearbyAction());
        private static bool NearbyIs(GameObject go) => Nearby() is Component c && c && c.gameObject == go;
        private static string NearbyName() => Nearby() is Component c && c ? $"{c.GetType().Name}@{PathOf(c.transform, 3)}" : "none";

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Requesting(PlayerControllerInteractor it) => it.bRequestEnterExit;

        /// <summary>The interactor's key path: the same checks its UpdateActions makes, then its private RequestEnter.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool PressInteract()
        {
            var it = Pc.GetPlayerControllerInteractor();
            if (!it.IsActionEnterExitNear() || !it.IsAllowedToActionInteract() || it.bRequestEnterExit) return false;
            it.RequestEnter(it.nearbyAction);
            return true;
        }

        private static bool IsBody(Collider c)
        {
            string l = LayerMask.LayerToName(c.gameObject.layer);
            if (l == "Ragdoll" || l == "OnlyRagdoll") return true;
            var ch = Pc ? Pc.GetPlayerCharacter() : null;
            return ch && c.transform.IsChildOf(ch.transform.root);
        }

        private static bool Floor(Vector3 from, float down, out float y)
        {
            var hits = Physics.RaycastAll(from, Vector3.down, down, ~0, QueryTriggerInteraction.Ignore).OrderBy(h => h.distance);
            foreach (var h in hits)
            {
                if (IsBody(h.collider)) continue;
                y = h.point.y; return true;
            }
            y = 0; return false;
        }

        private static bool Visible(Collider c) => c && !c.isTrigger && c.enabled && c.gameObject.activeInHierarchy && ((1 << c.gameObject.layer) & _mask) != 0;

        private static Collider GrabCollider(GrabInteract g)
        {
            if (!g) return null;
            var all = g.GetComponentsInChildren<Collider>(true);
            return all.FirstOrDefault(Visible) ?? all.FirstOrDefault(c => !c.isTrigger);
        }

        private static Vector3 Closest(Collider c, Vector3 p) =>
            c is MeshCollider mc && !mc.convex ? c.bounds.ClosestPoint(p) : c.ClosestPoint(p);

        /// <summary>
        /// The toolkit's PriorityRange measure (InteractFeature.Distance at cefb546): along the ground, from the hips to the
        /// collider, probing at the hips' height clamped into the collider's bounds; infinite when the collider is off or
        /// outside the band 0.6 m under to 1.2 m over the hips.
        /// </summary>
        private static float Flat(Collider c, Vector3 hips)
        {
            if (!c || !c.enabled || !c.gameObject.activeInHierarchy) return float.PositiveInfinity;
            var b = c.bounds;
            if (b.max.y < hips.y - 0.6f || b.min.y > hips.y + 1.2f) return float.PositiveInfinity;
            var q = Closest(c, new Vector3(hips.x, Mathf.Clamp(hips.y, b.min.y, b.max.y), hips.z));
            return new Vector2(q.x - hips.x, q.z - hips.z).magnitude;
        }

        private sealed class Side
        {
            public TouchInteractButton Button;
            public GrabInteract Grab;
            public Collider C;
            public Vector3 Out;
            public float FloorY;
            public string Label;
            public float Height => C.bounds.center.y - FloorY;
        }

        /// <summary>
        /// A side of the button a player can stand on: floor 0.1 to 2.2 m below it, room for a body, a clear line to it.
        /// Directions closest to <paramref name="prefer"/> are tried first.
        /// </summary>
        private static Side FindSide(TouchInteractButton b, Vector3? prefer = null)
        {
            var grab = b.GetComponentInChildren<GrabInteract>();
            var c = GrabCollider(grab);
            if (!c || !Visible(c)) return null;
            Vector3 cc = c.bounds.center;
            float ext = Mathf.Max(c.bounds.extents.x, c.bounds.extents.z);
            var dirs = Enumerable.Range(0, 16).Select(i => new Vector3(Mathf.Cos(i * Mathf.PI / 8f), 0f, Mathf.Sin(i * Mathf.PI / 8f)));
            if (prefer.HasValue) dirs = dirs.OrderByDescending(d => Vector3.Dot(d, prefer.Value));
            foreach (var d in dirs)
            {
                var q = cc + d * (ext + 0.45f);
                if (!Floor(new Vector3(q.x, cc.y + 0.3f, q.z), 3f, out float fy)) continue;
                float h = cc.y - fy;
                if (h < 0.1f || h > 2.2f) continue;
                bool blocked = Physics.OverlapCapsule(new Vector3(q.x, fy + 0.4f, q.z), new Vector3(q.x, fy + 1.3f, q.z), 0.25f, ~0, QueryTriggerInteraction.Ignore)
                    .Any(o => !IsBody(o) && !o.transform.IsChildOf(b.transform));
                if (blocked) continue;
                if (Physics.Linecast(new Vector3(q.x, cc.y, q.z), cc, out var hit, ~0, QueryTriggerInteraction.Ignore)
                    && !hit.collider.transform.IsChildOf(b.transform) && !IsBody(hit.collider)) continue;
                return new Side { Button = b, Grab = grab, C = c, Out = d, FloorY = fy, Label = PathOf(b.transform, 3) };
            }
            return null;
        }

        /// <summary>
        /// Puts player 1 <paramref name="gap"/> m out from the button's collider on that side (and <paramref name="aside"/> m
        /// along it), facing it, then waits until the character is standing (against the start pose, see Baseline) and still
        /// for 0.75 s (8 s at most). A character lying down measures nothing useful (the reach probe's mistake).
        /// </summary>
        private static IEnumerator StandAt(Side s, float gap, float aside, Outcome upright)
        {
            upright.Ok = false;
            var ch = Pc ? Pc.GetPlayerCharacter() : null;
            if (!ch) yield break;
            var face = Closest(s.C, s.C.bounds.center + s.Out * 3f);
            var along = Vector3.Cross(Vector3.up, s.Out);
            // the game's teleport takes the feet's position: on the floor, or the character drops and falls over
            var at = new Vector3(face.x, s.FloorY + 0.02f, face.z) + s.Out * gap + along * aside;
            ch.SetPlayerPositionAndRotation(at, Quaternion.LookRotation(-s.Out), true);
            var rc = ch.GetRagdollController();
            float t0 = Now, since = -1f;
            Vector3 last = Vector3.positiveInfinity;
            while (Now - t0 < 8f)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                // floppy (knocked out by the drop or the wall): stand it back up, as PlayerCharacter.FakeHide does
                if (rc && (!rc.IsActiveRagdoll() || rc.IsKnockedout())) rc.Wakeup(true);
                var h = Hips;
                if (!h) { since = -1f; continue; }
                // standing: hips at least 3/4 of their height at the start, hips within 35 degrees of their start pose, awake
                bool up = h.position.y - s.FloorY >= UprightHip && Tilt(h) < 35f && !KnockedOut();
                bool still = (h.position - last).magnitude < 0.05f;
                last = h.position;
                if (!up || !still) { since = -1f; continue; }
                if (since < 0f) since = Now;
                else if (Now - since >= 0.75f) { upright.Ok = true; upright.Seconds = Now - t0; yield break; }
            }
            upright.Seconds = Now - t0;
        }

        private static IEnumerator Targeted(ModInteractable h, float seconds, Outcome got)
        {
            got.Ok = false;
            float t0 = Now;
            while (Now - t0 < seconds)
            {
                if (h.IsTargetedBy(P1)) { got.Ok = true; got.Seconds = Now - t0; yield break; }
                yield return null;
            }
        }

        /// <summary>Vertex colours on the button's meshes (the toolkit's outline mask in 35672dc multiplies by them).</summary>
        private static void MeshRow(TouchInteractButton b, string tag)
        {
            foreach (var mf in b.GetComponentsInChildren<MeshFilter>(true))
            {
                var m = mf.sharedMesh;
                if (!m) continue;
                bool has = m.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color);
                Row("mesh", $"tag={tag}|button={PathOf(b.transform, 3)}|mesh={m.name}|readable={m.isReadable}|vertexColors={has}|colors={(m.isReadable ? m.colors.Length : -1)}|vertices={m.vertexCount}");
            }
        }

        private static string Where(Side s)
        {
            var hp = Hips ? Hips.position : Vector3.zero;
            return $"flat {Flat(s.C, hp):0.00} m, hips {hp.y - s.FloorY:0.00} m up, button {s.Height:0.00} m up, nearby {NearbyName()}";
        }

        // ================================================================== the run

        protected override IEnumerator WorldChecks()
        {
            _mask = ~LayerMask.GetMask("Audio", "Ragdoll", "OnlyRagdoll", "Tunnel");
            bool loaded = PluginLoaded("cwan.easybuttons");
            Check("Easy Buttons is loaded", loaded);
            if (!loaded) yield break;
            Check("Easy Buttons is on (everything it hooks was found)", Plugin.On, $"game {GameInfo.Version}");
            Check("ModInteract is available", ModInteract.Available);
            Check("the outline is available", ModInteract.HighlightAvailable);
            if (!Plugin.On) yield break;
            Check("a local player", Pc && Hips && P1 != null);
            if (!Pc || !Hips || P1 == null) yield break;
            _home = Hips.position;
            yield return Baseline();
            Check("player 1 stands at the start (what 'upright' is measured against)", _standHip >= 0.3f, $"hips {_standHip:0.00} m up");

            Hookup();
            var wall = PickWallButton();
            Check("a free-standing red button near the start to test on", wall != null);
            if (wall != null)
            {
                MeshRow(wall.Button, "wall");
                yield return Guard("reach", ReachChecks(wall), 240f);
                if (_shots.Value) yield return Guard("shots (wall)", Shots(wall, "wall"), 300f);
                yield return Guard("press", PressChecks(wall), 120f);
                yield return Guard("disabled", DisabledChecks(wall), 60f);
            }
            yield return Guard("reach at other heights", OtherHeights(wall), 240f);
            if (wall != null) yield return Guard("distance setting", DistanceChecks(wall), 90f);
            yield return Guard("car", CarChecks(), 300f);
            yield return Guard("driver doors", DoorChecks(), 420f);
            var ch = Pc ? Pc.GetPlayerCharacter() : null;
            if (ch) ch.SetPlayerPositionAndRotation(_home, Quaternion.identity, true);
            Skip("an online client's press reaches the host and toggles the button once for everyone", "two-PC test");
        }

        // ------------------------------------------------------------------ every button is hooked up

        private static void Hookup()
        {
            int withGrab = 0, missing = 0, errors = 0, extra = 0;
            var missed = new List<string>();
            foreach (var b in UnityEngine.Object.FindObjectsOfType<TouchInteractButton>())
            {
                var g = b.GetComponentInChildren<GrabInteract>();
                if (!g || g.isGrabbableFunc == null) continue;   // not hooked up by the game (yet)
                withGrab++;
                var h = Buttons.For(b);
                if (h == null) { missing++; if (missed.Count < 5) missed.Add(PathOf(b.transform)); continue; }
                if (h.Error != null) { errors++; if (errors <= 3) Info($"add error: {PathOf(b.transform)}: {h.Error}"); }
                if (g.GetComponents<ActionInteract>().Length != 1) extra++;
            }
            Check("every red button in the world has the F interaction", withGrab > 0 && missing == 0, $"{withGrab} buttons, {missing} without: {string.Join(", ", missed)}");
            Check("no button's interaction reports an error", errors == 0, $"{errors}");
            Check("each has exactly one interact component (none added twice)", extra == 0, $"{extra}");
        }

        /// <summary>A set that toggles and can be pressed while off. A build without those members counts as such, as before.</summary>
        private static bool Toggles(TouchButtonSet set)
        {
            try { return SetFlags(set); }
            catch (MissingMemberException) { return true; }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool SetFlags(TouchButtonSet set) => set.bToggleWhenPressed && set.bAllowPlayersToPressWhenOff;

        /// <summary>
        /// A button that can be pressed now and pressed again to undo: not a bundle (it switches itself off once pressed),
        /// a set only if it toggles and can be pressed while off, and not the CEO office button (story progress).
        /// </summary>
        private static bool Testable(TouchInteractButton b)
        {
            if (!b || b.GetComponentInParent<PlayerVehicle>() || Buttons.For(b) == null) return false;
            if (!Buttons.CanPress(b, b.GetComponentInChildren<GrabInteract>())) return false;
            if (b is TouchButtonSetBundleSystem || b.GetComponent("CEOOfficeButton")) return false;
            if (b is TouchButtonSet set && !Toggles(set)) return false;
            return true;
        }

        private static Side PickWallButton()
        {
            var hp = _home;
            var list = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>()
                .Where(b => Testable(b) && Vector3.Distance(b.transform.position, hp) < 150f)
                .OrderByDescending(b => b is TouchButtonSet)
                .ThenBy(b => Vector3.Distance(b.transform.position, hp));
            foreach (var b in list.Take(20))
            {
                var s = FindSide(b);
                if (s != null && s.Height > 0.6f && s.Height < 1.25f) return s;
            }
            return null;
        }

        // ------------------------------------------------------------------ reach: close is pressable, a step away isn't

        private IEnumerator Reach(Side s, ModInteractable h, string tag)
        {
            bool inOk = true, outOk = true, anyIn = false, anyOut = false;
            float touching = float.PositiveInfinity; bool touchingOffered = false;
            var up = new Outcome(); var got = new Outcome();
            foreach (float gap in new[] { 0.05f, 0.25f, 0.4f, 0.55f, 0.7f, 0.9f })
            {
                yield return StandAt(s, gap, 0f, up);
                yield return Targeted(h, 1.2f, got);
                var hp = Hips.position;
                float flat = Flat(s.C, hp);
                if (up.Ok && flat < touching) { touching = flat; touchingOffered = got.Ok; }
                Row("reach", $"button={s.Label}|tag={tag}|height={s.Height:F2}|gap={gap:F2}|upright={up.Ok}|took={up.Seconds:F1}|flat={flat:F2}" +
                    $"|dy={s.C.bounds.center.y - hp.y:F2}|{Pose(s.FloorY)}|targeted={got.Ok}|nearby={NearbyName()}");
                if (!up.Ok) continue;
                if (flat <= Buttons.Reach - 0.05f) { anyIn = true; inOk &= got.Ok; }
                else if (flat >= Buttons.Reach + 0.05f) { anyOut = true; outOk &= !got.Ok; }
            }
            Check($"reach ({tag}, {s.Height:0.00} m up): pressable standing right at it", touching < Buttons.Reach && touchingOffered, $"nearest upright spot: flat {touching:0.00} m, offered {touchingOffered}");
            if (anyIn) Check($"reach ({tag}): offered at every upright spot within {Buttons.Reach} m along the ground", inOk);
            else Skip($"reach ({tag}): offered within {Buttons.Reach} m", "no upright spot in reach");
            if (anyOut) Check($"reach ({tag}): never offered from further than {Buttons.Reach} m", outOk);
            else Skip($"reach ({tag}): not offered from further than {Buttons.Reach} m", "no upright spot out of reach");
            // a step along the wall from standing at it, whichever side has room
            bool judged = false, gone = false; string asideNote = "";
            foreach (float aside in new[] { 1.3f, -1.3f, 1.6f, -1.6f })
            {
                yield return StandAt(s, 0.25f, aside, up);
                yield return Targeted(h, 1.2f, got);
                float flat = Flat(s.C, Hips.position);
                Row("reach", $"button={s.Label}|tag={tag}|aside={aside:F2}|upright={up.Ok}|{Pose(s.FloorY)}|flat={flat:F2}|targeted={got.Ok}|nearby={NearbyName()}");
                if (!up.Ok || flat < Buttons.Reach + 0.05f) continue;
                judged = true; gone = !got.Ok; asideNote = $"{aside:0.0} m along, flat {flat:0.00} m";
                break;
            }
            if (judged) Check($"reach ({tag}): a step to the side and it's no longer offered", gone, asideNote);
            else Skip($"reach ({tag}): a step to the side", "no upright spot beside it out of reach");
        }

        private IEnumerator ReachChecks(Side s) => Reach(s, Buttons.For(s.Button), "wall");

        /// <summary>The distance slider: a change reaches every button at once, each hooked up once, and back.</summary>
        private IEnumerator DistanceChecks(Side s)
        {
            float was = Buttons.ReachSetting.Value;
            var up = new Outcome(); var got = new Outcome();
            foreach (float r in new[] { 3f, 0.6f, was })
            {
                Buttons.ReachSetting.Value = r;
                yield return Wait(0.5f);
                var all = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>().Where(b => { var g = b.GetComponentInChildren<GrabInteract>(); return g && g.isGrabbableFunc != null; }).ToList();
                int bad = all.Count(b => { var h = Buttons.For(b); return h == null || h.Error != null || !h.PriorityRange.HasValue || Mathf.Abs(h.PriorityRange.Value - r) > 0.001f || h.Target.GetComponents<ActionInteract>().Length != 1; });
                Check($"distance {r}: every button has it, each hooked up once", all.Count > 0 && bad == 0, $"{all.Count} buttons, {bad} wrong");
                yield return StandAt(s, 1.6f, 0f, up);
                yield return Targeted(Buttons.For(s.Button), 1.5f, got);
                float flat = Flat(s.C, Hips.position);
                Row("distance", $"set={r}|flat={flat:F2}|targeted={got.Ok}|upright={up.Ok}|{Pose(s.FloorY)}");
                if (Mathf.Abs(flat - r) < 0.1f) Skip($"distance {r}: offered or not from here", $"the player stands {flat:0.00} m away, too near the limit");
                else Check($"distance {r}: standing {flat:0.00} m away, the button is {(flat < r ? "" : "not ")}offered", got.Ok == flat < r);
            }
        }

        private IEnumerator OtherHeights(Side tested)
        {
            var hp = _home;
            var cands = UnityEngine.Object.FindObjectsOfType<TouchInteractButton>()
                .Where(b => (tested == null || b != tested.Button) && Testable(b) && Vector3.Distance(b.transform.position, hp) < 400f)
                .OrderBy(b => Vector3.Distance(b.transform.position, hp)).Take(60)
                .Select(b => FindSide(b)).Where(x => x != null).ToList();
            var low = cands.Where(x => x.Height < 0.7f).FirstOrDefault();
            // over about 1.7 m off the floor a button is out of the toolkit's band (1.2 m over the hips): never offered
            var high = cands.Where(x => x.Height > 1.15f && x.Height < 1.5f).FirstOrDefault();
            if (low != null) yield return Reach(low, Buttons.For(low.Button), "low"); else Skip("reach on a low button (under 0.7 m)", "none near the start");
            if (high != null) yield return Reach(high, Buttons.For(high.Button), "high"); else Skip("reach on a high button (1.15 to 1.5 m)", "none near the start");
        }

        // ------------------------------------------------------------------ pressing

        private IEnumerator PressChecks(Side s)
        {
            var b = s.Button; var h = Buttons.For(b);
            var up = new Outcome(); var got = new Outcome();
            yield return StandAt(s, 0.25f, 0f, up);
            yield return Targeted(h, 3f, got);
            Check("press: standing at a button, F would press it (the game's prompt is for it)", got.Ok && NearbyIs(s.Grab.gameObject), Where(s));
            if (!got.Ok) yield break;
            int pressed = 0;
            var count = Edition.Listen(b.onButtonPressed, () => pressed++);
            var diag = HookUse();
            bool firstFailed = false;
            try
            {
                var set = b as TouchButtonSet;
                bool wasOn = set && set.IsOn();
                float req0 = RequestTime(Pc.GetPlayerControllerInteractor()), now0 = Time.time;
                bool went = PressInteract();
                float req1 = RequestTime(Pc.GetPlayerControllerInteractor());
                int use1 = _useCalls, used1 = _usedCalls;
                // the game reuses its scan for up to 0.3 s without asking again: a second key press in the same frame
                // still has this button as its target, and must not press it again
                bool stillOurs = NearbyIs(s.Grab.gameObject);
                bool second = stillOurs && PressInteract();
                int afterSecond = pressed;
                yield return Frames(3);
                var presser = b.GetLastPresserController();
                Check("press: F presses it once, as player 1 (the game records the presser)", went && afterSecond <= 1 && pressed == 1 && presser == Pc, $"key {went}, presses {pressed}, presser {(presser ? presser.name : "none")}");
                if (pressed == 0)
                {
                    firstFailed = true;
                    var ai = s.Grab.GetComponent<ActionInteract>();
                    Row("pressdiag", $"step=key|requestTime={req0:F2}->{req1:F2}|now={now0:F2}|use={use1}|used={used1}|offeredInUse={_offeredInUse}/{_offeredNotInUse}" +
                        $"|grabStamp={b.timeSinceLastGrab:F2}|handlers={(ai ? Edition.Handlers(ai) : -2)}|{(ai ? Edition.ClassFacts(ai) : "no ActionInteract")}");
                }
                if (set) Check("press: the switch flipped", set.IsOn() != wasOn, $"on {wasOn} -> {set.IsOn()}");
                Check("press: the key isn't left held", !Requesting(Pc.GetPlayerControllerInteractor()));
                Check("press: a second F on the same scan doesn't press again", second && pressed == 1, $"target still the button {stillOurs}, second key {second}, presses {pressed}");
                yield return Wait(1f);
                Check("press: 1 s later it isn't offered (the game's 2 s wait between presses)", !h.IsTargetedBy(P1), Where(s));
                yield return Targeted(h, 3f, got);
                float back = 1f + got.Seconds;
                Check("press: about 2 s after a press it's offered again", got.Ok && back >= 1.8f && back <= 2.8f, $"after {back:0.0} s");
                PressInteract();
                yield return Frames(3);
                Check("press: and F presses it again", pressed == 2, $"presses {pressed}");
                if (set) Check("press: the switch is back where it was", set.IsOn() == wasOn);
                if (firstFailed) yield return PressDiag(s, () => pressed);
            }
            finally { Edition.Unlisten(b.onButtonPressed, count); UnhookUse(diag); }
        }

        // ------------------------------------------------------------------ why F didn't press (rows only when it didn't)

        // Counts of the toolkit's use path (InteractComponent.Used -> InteractFeature.Use -> Offered), hooked for the press section.
        private static int _useCalls, _usedCalls, _offeredInUse, _offeredNotInUse;
        private static bool _inUse;
        private static void UsePrefix() { _useCalls++; _inUse = true; }
        private static void UsePostfix() => _inUse = false;
        private static void UsedPrefix() => _usedCalls++;
        private static void OfferedPostfix(bool __result) { if (_inUse) { if (__result) _offeredInUse++; else _offeredNotInUse++; } }

        private static Type ToolkitType(string name) => typeof(ModInteract).Assembly.GetType("ModdingToolkit." + name);

        private static HarmonyLib.Harmony HookUse()
        {
            var hm = new HarmonyLib.Harmony("cwan.easybuttonsselftest.pressdiag");
            try
            {
                const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                var me = typeof(SelfTest);
                hm.Patch(ToolkitType("InteractFeature").GetMethod("Use", F), prefix: new HarmonyLib.HarmonyMethod(me.GetMethod(nameof(UsePrefix), F)), postfix: new HarmonyLib.HarmonyMethod(me.GetMethod(nameof(UsePostfix), F)));
                hm.Patch(ToolkitType("InteractFeature").GetMethod("Offered", F), postfix: new HarmonyLib.HarmonyMethod(me.GetMethod(nameof(OfferedPostfix), F)));
                hm.Patch(ToolkitType("InteractComponent").GetMethod("Used", F), prefix: new HarmonyLib.HarmonyMethod(me.GetMethod(nameof(UsedPrefix), F)));
            }
            catch (Exception e) { Info("press diagnosis: hooks failed: " + e.Message); }
            return hm;
        }

        private static void UnhookUse(HarmonyLib.Harmony hm) { try { hm.UnpatchSelf(); } catch { } }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static float RequestTime(PlayerControllerInteractor it) => it.requestEnterExitTime;

        /// <summary>
        /// Each link of the chain on its own, stopping at the first that presses: the onInteract delegate, ActionInteract's
        /// RequestEnter, RequestEnter through the game interface, the toolkit's Use.
        /// </summary>
        private IEnumerator PressDiag(Side s, Func<int> pressed)
        {
            var b = s.Button;
            var ai = s.Grab.GetComponent<ActionInteract>();
            if (!ai) { Row("pressdiag", "no ActionInteract on the grab"); yield break; }
            yield return Wait(2.2f);   // the button's own wait between presses
            var steps = new (string, Action)[]
            {
                ("onInteract.Invoke", () => Edition.InvokeOnInteract(ai, Pc)),
                ("ActionInteract.RequestEnter", () => ai.RequestEnter(Pc)),
                ("interface RequestEnter", () => Edition.InterfaceRequestEnter(NearbyAction(), Pc)),
                ("InteractFeature.Use", () => ToolkitType("InteractFeature").GetMethod("Use", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(null, new object[] { Buttons.For(b), Pc })),
            };
            foreach (var (name, act) in steps)
            {
                int p0 = pressed(), u0 = _useCalls, d0 = _usedCalls;
                string err = "";
                try { act(); } catch (Exception e) { err = "|threw=" + e.GetType().Name + ": " + e.Message; }
                yield return Frames(3);
                Row("pressdiag", $"step={name}|presses+={pressed() - p0}|use+={_useCalls - u0}|used+={_usedCalls - d0}|offeredInUse={_offeredInUse}/{_offeredNotInUse}|grabStamp={b.timeSinceLastGrab:F2}|now={Time.time:F2}{err}");
                if (pressed() > p0) yield break;
            }
        }

        private IEnumerator DisabledChecks(Side s)
        {
            var b = s.Button; var h = Buttons.For(b);
            var up = new Outcome(); var got = new Outcome();
            yield return StandAt(s, 0.25f, 0f, up);
            yield return Targeted(h, 3f, got);
            Check("disabled: offered before switching it off (so the next two checks mean something)", got.Ok, Where(s));
            if (!got.Ok) yield break;
            b.SetButtonLocallyDisabled(true);
            yield return Wait(0.8f);
            Check("a mission's dud button (locally disabled) isn't offered", !h.IsTargetedBy(P1), Where(s));
            b.SetButtonLocallyDisabled(false);
            b.SetButtonEnabled(false);
            yield return Wait(0.8f);
            Check("a switched-off button isn't offered", !h.IsTargetedBy(P1), Where(s));
            b.SetButtonEnabled(true);
            yield return Targeted(h, 3f, got);
            Check("switched back on, it's offered again", got.Ok, Where(s));
        }

        // ------------------------------------------------------------------ a car's button beats the car up close only

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static object CarPrefab(out string guid)
        {
            guid = null;
            var vm = UnitySingleton<VehicleManager>.GetRawInstance();
            if (!vm) return null;
            var lists = vm.allVehiclesAssetReferences;
            if (lists == null) return null;
            var refs = Edition.Items(lists).Where(a => a)
                .SelectMany(a => (IEnumerable<VehicleAssetReference>)a.vehicleAssetReferences ?? Enumerable.Empty<VehicleAssetReference>()).ToList();
            foreach (var g in CarGuids)
            {
                var r = refs.FirstOrDefault(x => x != null && x.prefab != null && x.guidStr == g);
                if (r != null) { guid = g; return r.prefab; }
            }
            return null;
        }

        /// <summary>Flat open ground near the start for a car: 6 x 3 x 6 m clear above it.</summary>
        private static bool OpenGround(out Vector3 at)
        {
            foreach (float r in new[] { 7f, 10f, 14f, 20f })
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.PI / 6f;
                    var p = _home + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                    if (!Floor(p + Vector3.up * 3f, 8f, out float fy)) continue;
                    bool flat = true;
                    foreach (var o in new[] { new Vector3(2.5f, 0, 2.5f), new Vector3(-2.5f, 0, 2.5f), new Vector3(2.5f, 0, -2.5f), new Vector3(-2.5f, 0, -2.5f) })
                        if (!Floor(new Vector3(p.x, fy + 2f, p.z) + o, 4f, out float oy) || Mathf.Abs(oy - fy) > 0.35f) { flat = false; break; }
                    if (!flat) continue;
                    var box = new Vector3(p.x, fy + 1.7f, p.z);
                    if (Physics.OverlapBox(box, new Vector3(3f, 1.5f, 3f), Quaternion.identity, ~0, QueryTriggerInteraction.Ignore).Any(c => !IsBody(c))) continue;
                    at = new Vector3(p.x, fy, p.z);
                    return true;
                }
            at = Vector3.zero;
            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Spawn(object prefab, Vector3 at, Action<HawkNetworking.HawkNetworkBehaviour> done) => Edition.Spawn(prefab, at, done);

        private IEnumerator CarChecks()
        {
            if (Edition.NoSpawn != null) { Skip("a car's red button (spawning a car with one)", Edition.NoSpawn); yield break; }
            object prefab = null; string guid = null;
            try { prefab = CarPrefab(out guid); } catch (Exception e) { Info("car list: " + e.Message); }
            if (prefab == null) { Skip("a car's red button (spawning a car with one)", "no such car on this game version"); yield break; }
            var home = Pc ? Pc.GetPlayerCharacter() : null;
            if (home) { home.SetPlayerPositionAndRotation(_home, Quaternion.identity, true); yield return Wait(4f); }
            if (!OpenGround(out var ground)) { Skip("a car's red button", "no open ground near the start"); yield break; }
            HawkNetworking.HawkNetworkBehaviour spawned = null; bool done = false;
            try { Spawn(prefab, ground + Vector3.up * 1.2f, nb => { spawned = nb; done = true; }); }
            catch (MissingMethodException e) { Skip("a car's red button", "this game version spawns differently: " + e.Message); yield break; }
            catch (Exception e) { Check("car: spawned", false, e.Message); yield break; }
            yield return WaitFor(() => done, 15f);
            if (!spawned) { Check("car: spawned", false, guid); yield break; }
            var go = spawned.gameObject;
            var veh = go.GetComponentInChildren<PlayerVehicle>(true) ?? go.GetComponentInParent<PlayerVehicle>();
            try
            {
                yield return Wait(4f);   // let it land, then hold it still so the player can lean on it
                var rb = go.GetComponent<Rigidbody>(); if (rb) rb.isKinematic = true;
                var b = go.GetComponentsInChildren<TouchInteractButton>().FirstOrDefault(x => x.GetComponentInChildren<GrabInteract>());
                Check("car: a spawned car's red button has the F interaction too", b && Buttons.For(b) != null, $"{go.name}");
                if (!b || Buttons.For(b) == null) yield break;
                var h = Buttons.For(b);
                var centre = veh ? veh.transform.position : go.transform.position;
                var radial = Vector3.ProjectOnPlane(GrabCollider(b.GetComponentInChildren<GrabInteract>()).bounds.center - centre, Vector3.up).normalized;
                var s = FindSide(b, radial);
                Check("car: room to stand at its button", s != null, go.name);
                if (s == null) yield break;
                s.Label = go.name.Replace("(Clone)", "");
                MeshRow(b, "car");
                var up = new Outcome(); var got = new Outcome();

                yield return StandAt(s, 0.2f, 0f, up);
                yield return Targeted(h, 2f, got);
                var hp = Hips.position;
                var carAction = Edition.EnterExitActions(go).Where(c => c.gameObject != s.Grab.gameObject).ToList();
                string seats = string.Join(";", carAction.Select(c => $"{c.GetType().Name}@{PathOf(c.transform, 2)}={(c.transform.position - hp).magnitude:F2}"));
                Row("car", $"car={s.Label}|button={PathOf(b.transform, 3)}|height={s.Height:F2}|upright={up.Ok}|{Pose(s.FloorY)}|flat={Flat(s.C, hp):F2}|targeted={got.Ok}|nearby={NearbyName()}|seats={seats}");
                Check("car: standing at its button, F presses the button, not the car", up.Ok && got.Ok && NearbyIs(s.Grab.gameObject), Where(s));

                bool carBack = false; string asideAt = "";
                foreach (float aside in new[] { 1.3f, -1.3f, 1.6f, -1.6f })
                {
                    yield return StandAt(s, 0.25f, aside, up);
                    yield return Wait(1f);
                    bool isCar = Nearby() is ActionEnterExitInteract c && c && c.transform.IsChildOf(go.transform);
                    Row("car", $"car={s.Label}|aside={aside:F2}|upright={up.Ok}|{Pose(s.FloorY)}|flat={Flat(s.C, Hips.position):F2}|targeted={h.IsTargetedBy(P1)}|nearby={NearbyName()}");
                    if (up.Ok && isCar && !h.IsTargetedBy(P1)) { carBack = true; asideAt = $"{aside:0.0} m"; break; }
                }
                Check("car: one step to the side, F enters the car again", carBack, carBack ? $"at {asideAt} along the car" : "see the EB|car rows");

                yield return StandAt(s, 0.2f, 0f, up);
                yield return Targeted(h, 3f, got);
                int pressed = 0; var count = Edition.Listen(b.onButtonPressed, () => pressed++);
                bool went = got.Ok && PressInteract();
                yield return Frames(5);
                Edition.Unlisten(b.onButtonPressed, count);
                bool seated = Pc.GetPlayerControllerInteractor().HasEnteredAction();
                Check("car: F at the button presses it and doesn't seat the player", went && pressed == 1 && !seated, $"key {went}, presses {pressed}, seated {seated}");

                if (_shots.Value)
                {
                    yield return Wait(2.2f);
                    yield return Shots(s, "car");
                }
            }
            finally
            {
                try { if (veh) veh.DestroyGameObject(); else UnityEngine.Object.Destroy(go); }
                catch { UnityEngine.Object.Destroy(go); }
            }
            yield return Frames(10);
        }

        // ------------------------------------------------------------------ the driver's door key

        // Prefab address, and whether the player can sit in it here (a ship's engine sounds may be loaded in Space only).
        private static readonly (string Name, bool Drive)[] DoorVehicles =
        {
            ("Vehicle_Estate", true), ("Vehicle_FBI", true), ("Vehicle_Ambulance", true), ("Vehicle_DeliveryTruck", true), ("Vehicle_FireTruck", true),
            ("Vehicle_CamperVan", true), ("Vehicle_FlatBedTruck_02", true), ("Vehicle_FlyingCar", true),
            ("Vehicle_TreeCutter", false), ("Vehicle_Trailer_Tractor", false), ("Vehicle_SpaceShip_DeliveryTruck", false),
        };

        /// <summary>Where every door part of the vehicle is asked to be, and where it is.</summary>
        private static string DoorState(GameObject go, out string pose)
        {
            var want = new List<string>(); var at = new List<string>();
            foreach (var j in go.GetComponentsInChildren<HingeJoint>(true))
                if (j.useSpring) { want.Add($"{j.name}:{j.spring.targetPosition:0}"); at.Add($"{j.name}:{j.angle:0}"); }
            foreach (var s in go.GetComponentsInChildren<ShutterDoor>(true)) { want.Add($"{s.name}:{s.IsOpen()}"); at.Add($"{s.name}:{s.transform.localScale.y:0.0}"); }
            pose = string.Join(",", at);
            return string.Join(",", want);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Sit(PlayerVehicle v, bool enter)
        {
            var it = Pc.GetPlayerControllerInteractor();
            if (enter) it.RequestEnter(Edition.AsEnterExit(v.actionInteract)); else it.RequestExit(Edition.AsEnterExit(v.actionInteract));
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static InputHintData DoorHint(TouchInteractButton b) =>
            ModInterop.Items<InputHintData>(Pc.GetPlayerControllerInputHint().validActiveHints).FirstOrDefault(x => x.hintText == "Open/close door");

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int KeyUsers(string action) =>
            ModInterop.Items<InputHintData>(Pc.GetPlayerControllerInputHint().allHintsData).Count(x => x.actionName == action);

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Tow(GameObject go, bool start)
        {
            var t = go.GetComponent<PlayerVehicleTrailerControl>();
            if (start) t.StartControling(Pc); else t.StopControling(Pc);
        }

        private IEnumerator DoorChecks()
        {
            if (Edition.NoSpawn != null) { Skip("the driver's door key", Edition.NoSpawn); yield break; }
            Check("doors: the driver's door key is on", DriverDoors.On);
            if (!DriverDoors.On) yield break;
            int driven = 0;
            foreach (var (name, drive) in DoorVehicles)
            {
                var ch = Pc ? Pc.GetPlayerCharacter() : null;
                if (ch) ch.SetPlayerPositionAndRotation(_home, Quaternion.identity, true);
                yield return Wait(0.5f);
                HawkNetworking.HawkNetworkBehaviour nb = null; bool done = false;
                try { Edition.SpawnByName(name, _home + new Vector3(0f, 1.5f, 12f), x => { nb = x; done = true; }); }
                catch (Exception e) { Info($"doors: {name}: {e.GetType().Name} {e.Message}"); done = true; }
                yield return WaitFor(() => done, 15f);
                if (!nb) { Skip($"doors: {name}", "not on this game version"); continue; }
                var go = nb.gameObject; var v = go.GetComponent<PlayerVehicle>();
                yield return Wait(2f);
                var d = DriverDoors.For(v);
                bool other = name.Contains("SpaceShip") || name.Contains("FlyingCar");
                Check($"doors: {name} has the door key, on {(other ? "V" : "C")}", d != null && d.Action == (other ? "Vehicle_Special_2" : "Vehicle_Special_1"), d == null ? "no door found" : d.Action);
                bool trailer = go.GetComponent<PlayerVehicleTrailerControl>();
                if (d != null && trailer)
                {
                    Tow(go, true); yield return Wait(0.5f);
                    Check($"doors: {name}: the driver towing it sees the hint", DoorHint(d.Button) != null);
                    Tow(go, false); yield return Wait(0.5f);
                    Check($"doors: {name}: the hint goes when they stop", DoorHint(d.Button) == null);
                }
                else if (d != null && drive)
                {
                    Sit(v, true);
                    yield return WaitFor(() => v.GetDriverPlayerController() == Pc, 6f);
                    if (v.GetDriverPlayerController() != Pc) Skip($"doors: {name} from the seat", "the player didn't get into the driver's seat in 6 s");
                    else
                    {
                        driven++;
                        yield return Wait(0.7f);
                        var hint = DoorHint(d.Button);
                        Check($"doors: {name}: the driver sees the hint, and nothing else uses its key", hint != null && hint.actionName == d.Action && KeyUsers(d.Action) == 1, $"hint {hint?.actionName}, users {KeyUsers(d.Action)}");
                        string s0 = DoorState(go, out var p0);
                        Buttons.PressFromSeat(d.Button, P1); Buttons.PressFromSeat(d.Button, P1);   // a double tap counts once
                        yield return Wait(2.3f);
                        string s1 = DoorState(go, out var p1);
                        if (name == "Vehicle_Estate" || name == "Vehicle_DeliveryTruck") yield return Shot("door-" + name);
                        Buttons.PressFromSeat(d.Button, P1);
                        yield return Wait(2.3f);
                        string s2 = DoorState(go, out var p2);
                        Check($"doors: {name}: from the seat, one press moves the door and the next moves it back", s1 != s0 && s2 == s0 && p1 != p0, $"[{s0}] [{s1}] [{s2}]; at [{p0}] [{p1}] [{p2}]");
                        Check($"doors: {name}: the player is still driving", v.GetDriverPlayerController() == Pc);
                        if (name == "Vehicle_Estate")
                        {
                            bool was = DriverDoors.Enabled.Value;
                            DriverDoors.Enabled.Value = false; yield return Wait(0.5f);
                            Check("doors: switching the setting off while driving takes the key away", DoorHint(d.Button) == null && KeyUsers(d.Action) == 0);
                            DriverDoors.Enabled.Value = true; yield return Wait(0.5f);
                            Check("doors: switching it on again gives the key back", DoorHint(d.Button) != null && KeyUsers(d.Action) == 1);
                            DriverDoors.Enabled.Value = was;
                        }
                        Sit(v, false);
                        yield return WaitFor(() => v.GetDriverPlayerController() != Pc, 6f);
                        yield return Wait(0.5f);
                        Check($"doors: {name}: the hint goes with the driver", DoorHint(d.Button) == null);
                    }
                }
                try { v.DestroyGameObject(); } catch (Exception) { UnityEngine.Object.Destroy(go); }
                yield return Wait(0.5f);
            }
            Check("doors: at least five door vehicles were driven", driven >= 5, $"{driven}");
        }

        // ------------------------------------------------------------------ pictures of the outline

        /// <summary>Turns player 1's camera to look along <paramref name="lookDir"/>, pitched 15 degrees down.</summary>
        private static void Aim(Vector3 lookDir)
        {
            var cam = Pc.GetGameplayCamera();
            if (cam && cam.GetCameraFocus() is CameraFocusPlayerCharacter f)
                f.SetRotationAxis(new Vector3(15f, Quaternion.LookRotation(lookDir).eulerAngles.y, 0f));
        }

        private IEnumerator Shots(Side s, string tag)
        {
            var h = Buttons.For(s.Button);
            var cycle = DayNightCycle.InstanceExists ? DayNightCycle.Instance : null;
            float time0 = cycle ? ModTime.TimeOfDay : -1f;
            var up = new Outcome(); var got = new Outcome();
            try
            {
                foreach (var (time, timeName) in new[] { (90f, "day"), (250f, "night") })
                {
                    if (cycle) { cycle.SetTimeOfDay(time); yield return Frames(10); }
                    // behind: the camera looks at the button over the player's shoulder, so the body is in front of it;
                    // side: a quarter turn, the button in full view
                    foreach (var (view, turn) in new[] { ("behind", 0f), ("side", 70f) })
                    {
                        yield return StandAt(s, 0.25f, 0f, up);
                        Aim(Quaternion.Euler(0f, turn, 0f) * -s.Out);
                        yield return Targeted(h, 3f, got);
                        yield return Wait(0.6f);
                        Row("shot", $"tag={tag}|time={timeName}|view={view}|targeted={got.Ok}|{Where(s)}");
                        yield return Shot($"{tag}-{timeName}-{view}");
                    }
                }
            }
            finally
            {
                if (cycle && time0 >= 0f) cycle.SetTimeOfDay(time0);
            }
        }
    }
}
