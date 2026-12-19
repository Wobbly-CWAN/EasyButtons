// Steam build of the self-test's edition-specific calls. Il2Cpp/Edition.Il2Cpp.cs has the same names for Game Pass.
using System;
using System.Collections.Generic;
using System.Linq;
using HawkNetworking;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Events;

namespace EasyButtonsSelfTest
{
    internal static class Edition
    {
        /// <summary>A game interface value (the interactor's nearby action) as the component it is, or null.</summary>
        internal static Component AsComponent(object o) => o as Component;

        /// <summary>The components under <paramref name="go"/> that implement the game's IActionEnterExitInteract.</summary>
        internal static List<Component> EnterExitActions(GameObject go) =>
            go.GetComponentsInChildren<MonoBehaviour>(true).OfType<IActionEnterExitInteract>().Select(a => a as Component).Where(c => c).ToList();

        /// <summary>Adds a listener to a UnityEvent; the handle goes to <see cref="Unlisten"/>.</summary>
        internal static object Listen(UnityEvent e, Action a) { UnityAction u = () => a(); e.AddListener(u); return u; }
        internal static void Unlisten(UnityEvent e, object handle) => e.RemoveListener((UnityAction)handle);

        /// <summary>The game's list as a managed sequence (empty for null).</summary>
        internal static IEnumerable<T> Items<T>(List<T> list) => list ?? Enumerable.Empty<T>();

        /// <summary>Why a car can't be spawned at a spot on this edition, or null when it can.</summary>
        internal static readonly string NoSpawn = null;

        internal static void Spawn(object prefab, Vector3 at, Action<HawkNetworkBehaviour> done) =>
            NetworkPrefab.SpawnNetworkPrefab((AssetReference)prefab, nb => done(nb), at, Quaternion.identity, null, false);
    }
}
