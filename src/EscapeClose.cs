using HarmonyLib;

namespace DashboardAlarms
{
    /// <summary>
    /// Escape closes our window first (user 2026-12-07: "if one of our windows is open and we hit Escape, get rid of
    /// our window, not a game window"). Runs right after the game reads the key (VFInput.OnUpdate), before any game
    /// window, tool or the menu sees it, and consumes it with VFInput.UseEscape(). One window per press; with none
    /// of ours open, Escape works as normal.
    /// </summary>
    internal static class EscapeClose
    {
        [HarmonyPostfix]
        [HarmonyPatch(typeof(VFInput), nameof(VFInput.OnUpdate))]
        public static void Postfix()
        {
            if (!VFInput.escape || GameMain.isPaused) return;
            if (AlarmWindow.EditorOpen)
            {
                AlarmWindow.CloseEditor(true); // like Cancel: a new, unsaved alarm is dropped
                VFInput.UseEscape();
            }
            else if (AlarmWindow.ListOpen)
            {
                AlarmWindow.ToggleList();
                VFInput.UseEscape();
            }
        }
    }
}
