// Game Pass build of the network test's edition-specific calls (IL2CPP: UnityEvent listeners are IL2CPP delegates).
// Mono/Edition.Mono.cs has the same names for Steam.
using System;
using Il2CppInterop.Runtime;
using UnityEngine.Events;

namespace EasyButtonsNetTest
{
    internal static class Edition
    {
        /// <summary>Adds a listener to a UnityEvent; the handle (the IL2CPP delegate) goes to <see cref="Unlisten"/>.</summary>
        internal static object Listen(UnityEvent e, Action a) { var u = DelegateSupport.ConvertDelegate<UnityAction>(a); e.AddListener(u); return u; }
        internal static void Unlisten(UnityEvent e, object handle) => e.RemoveListener((UnityAction)handle);
    }
}
