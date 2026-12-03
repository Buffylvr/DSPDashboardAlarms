using System;
using UnityEngine;

namespace DashboardAlarms
{
    /// <summary>
    /// For the author's Route Optimizer mod, which finds this class by reflection when both are installed.
    /// Neither mod depends on the other. Keep these signatures stable.
    /// </summary>
    public static class Api
    {
        /// <summary>Raw ILS advisor data from a save made by a 1.1.0 test build, or null. Set on load.</summary>
        internal static byte[] LegacyIlsData;

        /// <summary>Route Optimizer takes over the old ILS advisor data (once per load). Null if there is none.</summary>
        public static byte[] TakeLegacyIlsData()
        {
            byte[] d = LegacyIlsData;
            LegacyIlsData = null;
            return d;
        }

        /// <summary>Number of dashboard alarms set up in this save.</summary>
        public static int AlarmCount => AlarmManager.Alarms.Count;

        /// <summary>Bottom of the alarm banner in screen pixels (0 when hidden), so other notices can sit below it.</summary>
        public static float BannerBottomPixels => AlarmWindow.BannerBottomPixels;

        /// <summary>Draws the alarm rows (same as the Ctrl+Shift+A list) inside the caller's GUILayout window.</summary>
        public static Vector2 DrawAlarmRows(Vector2 scroll, float height)
        {
            GUISkin _ = GameSkin.Skin; // builds the shared styles if Dashboard Alarms hasn't drawn yet
            AlarmWindow.EnsureStyles();
            return AlarmWindow.DrawAlarmRows(scroll, height);
        }

        /// <summary>Opens or closes the Dashboard alarms list (Ctrl+Shift+A).</summary>
        public static void ToggleList() => AlarmWindow.ToggleList();
    }
}
