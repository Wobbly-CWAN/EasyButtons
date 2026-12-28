// Game Pass build of the self-test's edition-specific calls (IL2CPP: game interfaces are wrapper classes, the game's lists
// and delegates are Il2CppSystem types). Mono/Edition.Mono.cs has the same names for Steam.
using System;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;
using UnityEngine.Events;

namespace EasyButtonsSelfTest
{
    internal static class Edition
    {
        /// <summary>A game interface value (an interface wrapper here) as the component it is, or null.</summary>
        internal static Component AsComponent(object o) => o as Component ?? (o as Il2CppObjectBase)?.TryCast<Component>();

        /// <summary>The components under <paramref name="go"/> that implement the game's IActionEnterExitInteract (asked by IL2CPP type).</summary>
        internal static List<Component> EnterExitActions(GameObject go) =>
            go.GetComponentsInChildren(Il2CppType.Of<IActionEnterExitInteract>(), true).Where(c => c).ToList();

        /// <summary>Adds a listener to a UnityEvent; the handle (the IL2CPP delegate) goes to <see cref="Unlisten"/>.</summary>
        internal static object Listen(UnityEvent e, Action a) { var u = DelegateSupport.ConvertDelegate<UnityAction>(a); e.AddListener(u); return u; }
        internal static void Unlisten(UnityEvent e, object handle) => e.RemoveListener((UnityAction)handle);

        /// <summary>A managed copy of the game's list (empty for null).</summary>
        internal static IEnumerable<T> Items<T>(Il2CppSystem.Collections.Generic.List<T> list)
        {
            var r = new List<T>();
            if (list == null) return r;
            for (int i = 0; i < list.Count; i++) r.Add(list[i]);
            return r;
        }

        /// <summary>Why a car can't be spawned at a spot on this edition, or null when it can.</summary>
        internal static readonly string NoSpawn = "Game Pass: SpawnNetworkPrefab takes Nullable<Vector3>, which Il2CppInterop can't pass yet (#240)";

        internal static void SpawnByName(string address, Vector3 at, Action<HawkNetworkBehaviour> done) => throw new NotSupportedException(NoSpawn);

        internal static IActionEnterExitInteract AsEnterExit(ActionEnterExitInteract act) => act.TryCast<IActionEnterExitInteract>();

        internal static void Spawn(object prefab, Vector3 at, Action<HawkNetworkBehaviour> done) => throw new NotSupportedException(NoSpawn);

        // ---- the press diagnosis (only when F didn't press) ----

        /// <summary>What IL2CPP's own casts say about the component's class: what the interactor's (Object) cast checks.</summary>
        internal static string ClassFacts(Component c)
        {
            var k = IL2CPP.il2cpp_object_get_class(c.Pointer);
            bool obj = IL2CPP.il2cpp_class_is_subclass_of(k, Il2CppClassPointerStore<UnityEngine.Object>.NativeClassPtr, false);
            bool ai = IL2CPP.il2cpp_class_is_subclass_of(k, Il2CppClassPointerStore<ActionInteract>.NativeClassPtr, false);
            bool iface = IL2CPP.il2cpp_class_is_assignable_from(Il2CppClassPointerStore<IActionEnterExitInteract>.NativeClassPtr, k);
            return $"class={System.Runtime.InteropServices.Marshal.PtrToStringUTF8(IL2CPP.il2cpp_class_get_name(k))}|subOfObject={obj}|subOfActionInteract={ai}|iface={iface}";
        }

        /// <summary>How many handlers the component's onInteract holds, or -1 when it's null.</summary>
        internal static int Handlers(ActionInteract a) => a.onInteract == null ? -1 : a.onInteract.GetInvocationList().Length;

        internal static void InvokeOnInteract(ActionInteract a, PlayerController pc) => a.onInteract?.Invoke(pc);

        /// <summary>RequestEnter through the game interface (a virtual call by IL2CPP's own dispatch).</summary>
        internal static void InterfaceRequestEnter(IActionEnterExitInteract nearby, PlayerController pc) => nearby.RequestEnter(pc);
    }
}
