using System;
using System.Reflection;
using BepInEx.Bootstrap;

namespace DashboardAlarms
{
    /// <summary>
    /// Optional link to the author's Route Optimizer mod: when it is installed, the alarm list gets a button that
    /// opens it. Found by reflection, so Dashboard Alarms works the same without it.
    /// </summary>
    internal static class RouteOptimizerLink
    {
        private const string Guid = "buffylvr.dsp.routeoptimizer";
        private static bool looked;
        private static MethodInfo toggle;

        public static bool Present
        {
            get
            {
                Find();
                return toggle != null;
            }
        }

        public static void ToggleWindow()
        {
            Find();
            try { toggle?.Invoke(null, null); }
            catch (Exception e) { Plugin.Log?.LogWarning("Route Optimizer link: " + e.Message); toggle = null; }
        }

        private static void Find()
        {
            if (looked)
            {
                return;
            }
            looked = true;
            try
            {
                if (Chainloader.PluginInfos.TryGetValue(Guid, out var info) && info.Instance != null)
                {
                    toggle = info.Instance.GetType().Assembly.GetType("RouteOptimizer.Api")?.GetMethod("ToggleWindow", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning("Route Optimizer link: " + e.Message);
            }
        }
    }
}
