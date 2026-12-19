// Steam build of the network test's edition-specific calls. Il2Cpp/Edition.Il2Cpp.cs has the same names for Game Pass.
using System;
using UnityEngine.Events;

namespace EasyButtonsNetTest
{
    internal static class Edition
    {
        /// <summary>Adds a listener to a UnityEvent; the handle goes to <see cref="Unlisten"/>.</summary>
        internal static object Listen(UnityEvent e, Action a) { UnityAction u = () => a(); e.AddListener(u); return u; }
        internal static void Unlisten(UnityEvent e, object handle) => e.RemoveListener((UnityAction)handle);
    }
}
