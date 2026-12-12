using System;
using System.Globalization;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using crecheng.DSPModSave;
using HarmonyLib;
using UnityEngine;

namespace DashboardAlarms
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInDependency("crecheng.DSPModSave")]
    [BepInProcess("DSPGAME.exe")]
    public class Plugin : BaseUnityPlugin, IModCanSave
    {
        public const string Guid = "buffylvr.dsp.dashboardalarms";
        public const string Name = "Dashboard Alarms";
        public const string Version = "1.4.1";
        private const string ZhNote = "\n（中文由 AI 语言模型生成，作者不懂中文。）";

        internal static ManualLogSource Log;
        internal static float UiScale = 1f;

        private ConfigEntry<float> sampleSeconds;
        private ConfigEntry<float> stockRefreshSeconds;
        private ConfigEntry<int> alarmVolumePercent;
        private ConfigEntry<bool> playWithSoundOff;
        private ConfigEntry<float> uiScale;
        private ConfigEntry<string> bannerPosition;

        private static Plugin instance;

        /// <summary>Alarms ignore the game's volume sliders (default on).</summary>
        internal static bool PlayWithSoundOff = true;

        /// <summary>Alarm volume 0..100 as shown on the Settings slider.</summary>
        internal static int AlarmVolumePercent => Mathf.RoundToInt(AlarmManager.AlarmVolume * 100f);

        /// <summary>Saves the Settings > Audio values (called on Apply).</summary>
        internal static void SetSoundOptions(bool playWithSoundOff, int volumePercent)
        {
            volumePercent = Mathf.Clamp(volumePercent, 0, 100);
            PlayWithSoundOff = playWithSoundOff;
            AlarmManager.AlarmVolume = volumePercent / 100f;
            if (instance == null)
            {
                return;
            }
            if (instance.playWithSoundOff.Value != playWithSoundOff)
            {
                instance.playWithSoundOff.Value = playWithSoundOff; // saved to the config file
            }
            if (instance.alarmVolumePercent.Value != volumePercent)
            {
                instance.alarmVolumePercent.Value = volumePercent;
            }
        }
        private ConfigEntry<KeyboardShortcut> listHotkey;
        private ConfigEntry<bool> verifyStockCount;
        private ConfigEntry<bool> verifyMax;
        private Harmony harmony;

        private void Awake()
        {
            Log = Logger;
            instance = this;
            sampleSeconds = Config.Bind("General", "SampleSeconds", 2f,
                "How often (seconds) every alarm checks its chart's value.\n"
                + "每个警报检查其图表数值的间隔（秒）。" + ZhNote);
            stockRefreshSeconds = Config.Bind("General", "StockRefreshSeconds", 30f,
                "How often (seconds) stock alarms recount storage (spread over frames, a fixed small time per frame) and max-production alarms ask the game to recount machines (one planet per tick, costly on big saves). Minimum 5.\n"
                + "库存警报重新统计仓储（分摊到多帧，每帧只用固定的少量时间）以及最大产能警报请求游戏重新统计设备（每帧一个星球，在大型存档上开销较大）的间隔（秒）。最小 5。" + ZhNote);
            alarmVolumePercent = Config.Bind("Sound", "AlarmVolumePercent", 50,
                new ConfigDescription("Alarm sound volume in percent. Also the \"Dashboard alarm volume\" slider in the game's Settings > Audio tab.\n"
                    + "警报音量（百分比）。也可在游戏 设置 > 音频 中的“仪表盘警报音量”滑块调整。" + ZhNote,
                    new AcceptableValueRange<int>(0, 100)));
            playWithSoundOff = Config.Bind("Sound", "PlayWithSoundOff", true,
                "true: alarms play at AlarmVolumePercent even when the game's master or sound effects volume is turned down or off. "
                + "false: alarms follow the game's Game Master x Sound Effects volume (silent when effects are off). "
                + "Also shown as a checkbox in the game's Settings > Audio tab.\n"
                + "true：即使游戏主音量或音效音量调低或关闭，警报仍按 AlarmVolumePercent 播放。false：警报跟随游戏 主音量 x 音效音量（音效关闭时静音）。也显示为游戏 设置 > 音频 中的复选框。" + ZhNote);
            uiScale = Config.Bind("UI", "Scale", 1f, "Scale of the alarm windows and banner.\n警报窗口和横幅的缩放比例。" + ZhNote);
            bannerPosition = Config.Bind("UI", "BannerPosition", "",
                "Where the alarm banner sits: its centre across and its top down the screen, as fractions (0 to 1). "
                + "Set by dragging the banner in game; double-click the banner to put it back. Empty: top centre.\n"
                + "警报横幅的位置：其水平中心与顶部在屏幕上的比例（0 到 1）。在游戏中拖动横幅即可设置；双击横幅可恢复默认。留空：屏幕顶部居中。" + ZhNote);
            listHotkey = Config.Bind("UI", "AlarmListHotkey", new KeyboardShortcut(KeyCode.A, KeyCode.LeftControl, KeyCode.LeftShift),
                "Opens/closes the list of all dashboard alarms.\n打开/关闭所有仪表盘警报的列表。" + ZhNote);
            verifyStockCount = Config.Bind("Debug", "VerifyStockCount", false,
                "Test aid: after each stock count, also run the game's own recount for the same charts and write both numbers to the BepInEx log. Costs the game's recount (stutter on big saves); leave off.\n"
                + "测试用：每次库存统计后，同时运行游戏自身的重新统计并将两个数值写入 BepInEx 日志。会产生游戏重新统计的开销；请保持关闭。" + ZhNote);
            ApplyConfig();
            Config.SettingChanged += (_, __) => ApplyConfig();

            harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Patches));
            harmony.PatchAll(typeof(EscapeClose));
            harmony.PatchAll(typeof(OptionsToggle));
            Log.LogInfo($"{Name} {Version} loaded");
        }

        private void ApplyConfig()
        {
            AlarmManager.SampleSeconds = Mathf.Max(0.5f, sampleSeconds.Value);
            AlarmManager.StockRefreshSeconds = Mathf.Max(5f, stockRefreshSeconds.Value);
            verifyMax = Config.Bind("Debug", "VerifyMax", false,
                "Test aid: after each own max-production count, also run the game's own recount for the same charts and write both numbers to the BepInEx log. Costs the game's recount (stutter on big saves); leave off.\n"
                + "测试用：每次最大产量统计后，同时运行游戏自身的重新统计并将两个数值写入 BepInEx 日志。会产生游戏重新统计的开销；请保持关闭。" + ZhNote);
            AlarmManager.VerifyMax = verifyMax.Value;
            AlarmManager.VerifyStockCount = verifyStockCount.Value;
            AlarmManager.AlarmVolume = Mathf.Clamp(alarmVolumePercent.Value, 0, 100) / 100f;
            PlayWithSoundOff = playWithSoundOff.Value;
            UiScale = Mathf.Clamp(uiScale.Value, 0.5f, 3f);
            AlarmWindow.BannerFx = AlarmWindow.BannerFy = float.NaN;
            string[] xy = (bannerPosition.Value ?? "").Split(',');
            if (xy.Length == 2
                && float.TryParse(xy[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float fx)
                && float.TryParse(xy[1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float fy))
            {
                AlarmWindow.BannerFx = Mathf.Clamp01(fx);
                AlarmWindow.BannerFy = Mathf.Clamp01(fy);
            }
        }

        /// <summary>The dragged banner position (NaN, NaN = automatic): saved to the config file.</summary>
        internal static void SaveBannerPosition(float fx, float fy)
        {
            AlarmWindow.BannerFx = fx;
            AlarmWindow.BannerFy = fy;
            string v = float.IsNaN(fx) || float.IsNaN(fy) ? "" : string.Format(CultureInfo.InvariantCulture, "{0:0.####},{1:0.####}", fx, fy);
            if (instance != null && instance.bannerPosition.Value != v)
            {
                instance.bannerPosition.Value = v;
            }
        }

        private void OnDestroy()
        {
            harmony?.UnpatchSelf();
        }

        private void Update()
        {
            try
            {
                if (listHotkey.Value.IsDown() && GameMain.isRunning && !VFInput.inputing)
                {
                    AlarmWindow.ToggleList();
                }
                AlarmManager.Tick();
                InputBlocker.Sync(AlarmWindow.ActiveRects(), UiScale);
            }
            catch (Exception e)
            {
                Log.LogError("Alarm tick failed: " + e);
            }
        }

        private void OnGUI()
        {
            try
            {
                AlarmWindow.Draw();
            }
            catch (Exception e)
            {
                Log.LogError("Alarm UI failed: " + e);
            }
        }

        // ---------------------------------------------------------------- DSPModSave

        public void Export(BinaryWriter w) => AlarmManager.Export(w);

        public void Import(BinaryReader r)
        {
            AlarmWindow.Reset();
            AlarmManager.Import(r);
        }

        public void IntoOtherSave()
        {
            // new game, or a save without our data
            AlarmWindow.Reset();
            AlarmManager.Clear();
            Api.LegacyIlsData = null;
        }
    }
}
