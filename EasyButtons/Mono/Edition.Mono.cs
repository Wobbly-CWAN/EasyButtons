// The Steam build's side of the game calls that differ between editions. Il2Cpp/Edition.Il2Cpp.cs has the same names.
using System;
using System.Runtime.CompilerServices;

namespace EasyButtons
{
    internal static class Edition
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static void AddHint(PlayerControllerInputHint hint, TouchInteractButton handle, string action, string text, Action<InputHintData, Rewired.Player> onAction, int order)
            => hint.AddHint(handle, action, text, new InputHintAction(onAction), order);
    }
}
