// The Game Pass build's side of the game calls that differ between editions. Mono/Edition.Mono.cs has the same names.
using System;
using System.Runtime.CompilerServices;
using Il2CppInterop.Runtime;

namespace EasyButtons
{
    internal static class Edition
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AddHint(PlayerControllerInputHint hint, TouchInteractButton handle, string action, string text, Action<InputHintData, Rewired.Player> onAction, int order)
            => hint.AddHint(handle, action, text, DelegateSupport.ConvertDelegate<InputHintAction>(onAction), order);
    }
}
