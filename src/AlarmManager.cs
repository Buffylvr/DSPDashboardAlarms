using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace DashboardAlarms
{
    /// <summary>Owns every alarm, evaluates them, raises sound, and saves/loads them.</summary>
    public static class AlarmManager
    {
        public const int TicksPerSecond = 60;

        public static readonly List<AlarmDefinition> Alarms = new List<AlarmDefinition>();

        /// <summary>How often each alarm takes a sample, in seconds. Set from config.</summary>
        public static float SampleSeconds = 2f;

        /// <summary>How often stock alarms ask the game to recount storage, in seconds. Set from config.</summary>
        public static float StockRefreshSeconds = 30f;

        private static long lastSampleTick = -1;
        private static long lastStockRequestTick = -1;
        private static bool stockRequested;
        private static bool stockFresh;     // the game's recount finished (max-production alarms; only with VerifyMax)
        private static long lastMaxTick = -1;
        private static bool maxFresh;       // our MaxCounter finished a pass (1.4.1)
        /// <summary>Test aid: after each own max pass, also ask the game's (expensive) recount and log both.</summary>
        public static bool VerifyMax;
        private static readonly Dictionary<AlarmDefinition, double> verifyMaxOurs = new Dictionary<AlarmDefinition, double>();
        private static bool counterFresh;   // our own stock count finished (stock alarms)
        private static long lastCountTick = -1;
        private static readonly List<int> scratchItems = new List<int>();
        private static readonly List<int> scratchFactories = new List<int>();
        private static readonly List<int> areaFactories = new List<int>();

        /// <summary>Test aid (config Debug/VerifyStockCount): after each own count, ask the game's recount for the
        /// same stock charts and log both numbers side by side.</summary>
        public static bool VerifyStockCount;
        private static bool verifyWaiting;
        private static readonly Dictionary<AlarmDefinition, double> verifyOurs = new Dictionary<AlarmDefinition, double>();
        private static ProductionExtraInfoCalculator hookedCalculator;

        public static int RaisedCount
        {
            get
            {
                int n = 0;
                foreach (AlarmDefinition a in Alarms)
                {
                    if (a.IsRaised)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        public static AlarmDefinition Find(int statPlanId)
        {
            foreach (AlarmDefinition a in Alarms)
            {
                if (a.statPlanId == statPlanId)
                {
                    return a;
                }
            }
            return null;
        }

        public static AlarmDefinition CreateFor(StatPlan plan)
        {
            var a = new AlarmDefinition
            {
                statPlanId = plan.id,
                planType = (int)plan.type,
                itemId = StatReader.ItemId(plan),
                astroFilter = StatReader.AstroFilter(plan),
                metric = StatReader.SupportsStock(plan) ? AlarmMetric.Stock : AlarmMetric.Production,
            };
            Alarms.Add(a);
            return a;
        }

        public static void Remove(AlarmDefinition a) => Alarms.Remove(a);

        public static void Clear()
        {
            Alarms.Clear();
            lastSampleTick = -1;
            lastStockRequestTick = -1;
            stockRequested = false;
            stockFresh = false;
            counterFresh = false;
            lastCountTick = -1;
            StockCounter.Reset();
            MaxCounter.Reset();
            lastMaxTick = -1;
            maxFresh = false;
            hookedCalculator = null;
        }

        /// <summary>Returns the stat plan the alarm belongs to, or null if it no longer exists / was replaced.</summary>
        public static StatPlan ResolvePlan(GameData data, AlarmDefinition a)
        {
            StatPlanPool pool = data?.statistics?.charts?.statPlans;
            if (pool == null || a.statPlanId <= 0 || a.statPlanId >= pool.cursor)
            {
                return null;
            }
            StatPlan plan = pool[a.statPlanId];
            if (plan == null || plan.id != a.statPlanId || (int)plan.type != a.planType)
            {
                return null;
            }
            // The player may change a chart's item or area in place; follow it.
            a.itemId = StatReader.ItemId(plan);
            a.astroFilter = StatReader.AstroFilter(plan);
            return plan;
        }

        /// <summary>Called every frame from the plugin's Update.</summary>
        public static void Tick()
        {
            GameData data = GameMain.data;
            if (data == null || GameMain.isPaused || !GameMain.isRunning || Alarms.Count == 0)
            {
                return;
            }
            if (data.statistics?.charts?.statPlans == null || data.statistics.production?.extraInfoCalculator == null)
            {
                return; // charts not loaded yet; never drop alarms because of that
            }
            long now = GameMain.gameTick;
            HookCalculator(data);
            StartMaxCountIfDue(data, now);
            if (MaxCounter.Step(data))
            {
                maxFresh = true;
            }
            StartStockCountIfDue(data, now);
            if (StockCounter.Step(data))
            {
                counterFresh = true;
                if (VerifyStockCount)
                {
                    StartVerify(data);
                }
            }

            if (lastSampleTick >= 0 && now - lastSampleTick < (long)(SampleSeconds * TicksPerSecond) && now >= lastSampleTick)
            {
                return;
            }
            lastSampleTick = now;

            bool readMax = maxFresh;
            maxFresh = false;
            bool readCount = counterFresh;
            counterFresh = false;
            for (int i = Alarms.Count - 1; i >= 0; i--)
            {
                AlarmDefinition a = Alarms[i];
                StatPlan plan = ResolvePlan(data, a);
                if (plan == null)
                {
                    // chart's stat plan is gone (chart closed and plan deleted) - drop the alarm
                    Alarms.RemoveAt(i);
                    continue;
                }
                // NaN = no new sample this round (stock waits for a finished recount)
                double sample = double.NaN;
                if (a.metric == AlarmMetric.Stock)
                {
                    if (readCount && plan is AstroStorageStatPlan sp)
                    {
                        StatReader.CollectFactories(data, sp.astroFilter, areaFactories);
                        if (StockCounter.TryRead(sp.itemId, areaFactories, StatReader.ChartIncludesPlayer(data, sp.astroFilter), out double stock))
                        {
                            sample = stock;
                        }
                        else
                        {
                            RequestRecountSoon(); // item or area changed since the pass started
                        }
                    }
                }
                else if (plan is AstroItemProductionStatPlan pp)
                {
                    if (readMax && Metrics.NeedsMax(a.metric))
                    {
                        StatReader.CollectFactories(data, pp.astroFilter, areaFactories);
                        if (MaxCounter.TryRead(pp.itemId, areaFactories, out double max))
                        {
                            a.lastMax = max;
                            a.hasMax = true;
                            if (VerifyMax)
                            {
                                verifyMaxOurs[a] = max;
                                pp.CalculateExtraInfo();
                                stockRequested = true;
                            }
                        }
                        else
                        {
                            RequestRecountSoon(); // item or area changed since the pass started
                        }
                    }
                    if (StatReader.TryReadRates(data, pp, out double prod, out double cons))
                    {
                        sample = ComputeSample(a.metric, prod, cons, a.hasMax ? a.lastMax : double.NaN);
                    }
                }

                if (!a.enabled || a.isDraft)
                {
                    // keep showing the live value in the editor, but never alarm
                    if (!double.IsNaN(sample))
                    {
                        a.lastValue = sample;
                        a.hasValue = true;
                    }
                    a.state = AlarmState.Normal;
                    a.conditionSinceTick = -1;
                    continue;
                }
                Evaluate(a, now, sample);
            }
        }

        /// <summary>The number a rate alarm watches. max is NaN until the game has counted the machines.</summary>
        internal static double ComputeSample(AlarmMetric metric, double production, double consumption, double max)
        {
            switch (metric)
            {
                case AlarmMetric.Production: return production;
                case AlarmMetric.Consumption: return consumption;
                case AlarmMetric.Net: return production - consumption;
                case AlarmMetric.MaxProduction: return max;
                case AlarmMetric.UsePercent:
                    // nothing able to make it: no reading rather than a divide by zero
                    return double.IsNaN(max) || max <= 0 ? double.NaN : consumption / max * 100.0;
                default: return double.NaN;
            }
        }

        /// <summary>Feeds one sample (NaN = no new sample, re-check timers only) and advances the alarm's state.</summary>
        internal static void Evaluate(AlarmDefinition a, long now, double sample)
        {
            if (!double.IsNaN(sample))
            {
                long window = (long)(Math.Max(0.5f, a.averageMinutes) * 60f * TicksPerSecond);
                // average is of the samples BEFORE this one, so a sudden drop is compared to the old level
                a.lastAverage = a.history.Mean;
                bool averageReady = a.history.Count > 0 && a.history.Span(now) >= window / 2;
                if (!averageReady)
                {
                    a.lastAverage = double.NaN;
                }
                a.lastValue = sample;
                a.hasValue = true;
                // While a drop is in progress the baseline is frozen; otherwise a lasting drop would
                // drag its own average down and the alarm would clear itself.
                bool dropInProgress = a.trigger == AlarmTrigger.DropPercent && ConditionMet(a);
                if (!dropInProgress)
                {
                    a.history.Add(now, sample, window);
                }
            }
            if (!a.hasValue)
            {
                return;
            }

            bool condition = ConditionMet(a);
            long holdTicks = (long)(Math.Max(0f, a.holdSeconds) * TicksPerSecond);

            if (a.state == AlarmState.Snoozed)
            {
                if (!condition)
                {
                    // the problem went away during the snooze: done, drop it from the banner
                    a.state = AlarmState.Normal;
                    a.conditionSinceTick = -1;
                    return;
                }
                if (now >= a.snoozeUntilTick)
                {
                    // snooze over and still broken: alarm again right away (it was already held long enough)
                    a.state = AlarmState.Alarming;
                    a.lastSoundTick = -1;
                    a.conditionSinceTick = now - holdTicks;
                    Plugin.Log?.LogInfo($"Snooze ended, still alarming: {Describe(a)} (value {Format(a.lastValue)})");
                }
                else
                {
                    return;
                }
            }

            if (!condition)
            {
                a.state = AlarmState.Normal;
                a.conditionSinceTick = -1;
                return;
            }

            if (a.conditionSinceTick < 0 || a.conditionSinceTick > now)
            {
                a.conditionSinceTick = now;
            }

            switch (a.state)
            {
                case AlarmState.Normal:
                case AlarmState.Pending:
                    if (now - a.conditionSinceTick >= holdTicks)
                    {
                        a.state = AlarmState.Alarming;
                        a.lastSoundTick = -1;
                        Plugin.Log?.LogInfo($"Alarm raised: {Describe(a)} (value {Format(a.lastValue)})");
                    }
                    else
                    {
                        a.state = AlarmState.Pending;
                    }
                    break;
                case AlarmState.Alarming:
                    break;
            }

            if (a.state == AlarmState.Alarming && a.playSound)
            {
                long repeat = (long)(a.repeatSoundSeconds * TicksPerSecond);
                if (a.lastSoundTick < 0 || (repeat > 0 && now - a.lastSoundTick >= repeat) || a.lastSoundTick > now)
                {
                    PlaySounds(a.sounds);
                    a.lastSoundTick = now;
                }
            }
        }

        public static bool ConditionMet(AlarmDefinition a)
        {
            double v = a.lastValue;
            if (double.IsNaN(v))
            {
                return false;
            }
            switch (a.trigger)
            {
                case AlarmTrigger.Below:
                    return v < a.threshold;
                case AlarmTrigger.Above:
                    return v > a.threshold;
                case AlarmTrigger.DropPercent:
                    double avg = a.lastAverage;
                    if (double.IsNaN(avg) || avg <= 0)
                    {
                        return false;
                    }
                    return v < avg * (1.0 - a.dropPercent / 100.0);
                default:
                    return false;
            }
        }

        public static void Snooze(AlarmDefinition a, float minutes) => Snooze(a, minutes, GameMain.gameTick);

        /// <summary>Silences an alarming alarm for a while. Always time-limited: there is no permanent mute.</summary>
        internal static void Snooze(AlarmDefinition a, float minutes, long now)
        {
            if (a.state != AlarmState.Alarming && a.state != AlarmState.Snoozed)
            {
                return;
            }
            a.state = AlarmState.Snoozed;
            a.snoozeUntilTick = now + (long)(Math.Max(0.1f, minutes) * 60f * TicksPerSecond);
        }

        /// <summary>Ends a snooze early: alarms again on the next check if the problem is still there.</summary>
        public static void Unsnooze(AlarmDefinition a) => Unsnooze(a, GameMain.gameTick);

        internal static void Unsnooze(AlarmDefinition a, long now)
        {
            if (a.state == AlarmState.Snoozed)
            {
                a.snoozeUntilTick = now;
            }
        }

        /// <summary>Seconds of snooze left (game time), 0 when not snoozed.</summary>
        public static float SnoozeSecondsLeft(AlarmDefinition a)
        {
            if (a.state != AlarmState.Snoozed)
            {
                return 0;
            }
            return Math.Max(0, a.snoozeUntilTick - GameMain.gameTick) / (float)TicksPerSecond;
        }

        public static int ShownCount
        {
            get
            {
                int n = 0;
                foreach (AlarmDefinition a in Alarms)
                {
                    if (a.IsShown)
                    {
                        n++;
                    }
                }
                return n;
            }
        }

        public static void SnoozeAllRaised()
        {
            foreach (AlarmDefinition a in Alarms)
            {
                if (a.IsRaised)
                {
                    Snooze(a, a.snoozeMinutes);
                }
            }
        }

        /// <summary>Alarm volume 0..1 (config Sound.AlarmVolumePercent / 100).</summary>
        public static float AlarmVolume = 0.5f;

        private static AudioSource alarmSource;

        public static void PlaySounds(List<string> names, bool diagnose = false)
        {
            if (names == null)
            {
                return;
            }
            if (diagnose)
            {
                Plugin.Log?.LogInfo($"Sound test: {names.Count} sound(s) [{string.Join(", ", names.ToArray())}]; "
                    + $"alarm volume {AlarmVolume:0.##}, play with sound off {Plugin.PlayWithSoundOff}, game master {VFAudio.audioVolume:0.##}, game effects {VFAudio.soundVolume:0.##}, final x{GameVolumeFactor(Plugin.PlayWithSoundOff):0.##}; "
                    + $"listener volume {AudioListener.volume:0.##}, background mute {VFAudio.backgroundMute}, focused {Application.isFocused}");
            }
            foreach (string n in names)
            {
                PlaySound(n, diagnose);
            }
        }

        /// <summary>
        /// Plays one of the game's sounds through the mod's own 2D AudioSource. The game's own VFAudio
        /// scales by the Sound Effects slider, so players who turn effects off would never hear an
        /// alarm; this uses AlarmVolume x the game's master volume instead.
        /// </summary>
        public static void PlaySound(string name, bool diagnose = false) => PlaySound(name, AlarmVolume, Plugin.PlayWithSoundOff, diagnose);

        /// <summary>Plays at an explicit volume/mode (the Settings screen previews unsaved values).</summary>
        public static void PlaySound(string name, float alarmVolume, bool playWithSoundOff, bool diagnose = false)
        {
            if (string.IsNullOrEmpty(name))
            {
                name = Sounds.Default;
            }
            try
            {
                AudioProto proto = LDB.audios[name];
                if (proto == null)
                {
                    Plugin.Log?.LogWarning($"Sound '{name}' is not one of the game's sounds");
                    return;
                }
                if (proto.audioClip == null)
                {
                    proto.Preload();
                }
                AudioClip clip = proto.audioClip;
                if (clip == null)
                {
                    Plugin.Log?.LogWarning($"Sound '{name}': the game has no clip for it");
                    return;
                }
                AudioSource src = EnsureSource();
                float volume = Mathf.Clamp01(alarmVolume) * GameVolumeFactor(playWithSoundOff) * (proto.Volume > 0 ? proto.Volume : 1f);
                src.PlayOneShot(clip, volume);
                if (diagnose)
                {
                    Plugin.Log?.LogInfo($"Sound '{name}': clip {clip.name} ({clip.length:0.##}s), volume {volume:0.###}, playing {src.isPlaying}");
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"Could not play sound '{name}': {e.GetType().Name}: {e.Message}");
            }
        }

        /// <summary>1 when alarms play through muted game audio; otherwise the game's master x sound effects volume.</summary>
        internal static float GameVolumeFactor(bool playWithSoundOff)
        {
            return playWithSoundOff ? 1f : Mathf.Clamp01(VFAudio.audioVolume) * Mathf.Clamp01(VFAudio.soundVolume);
        }

        private static AudioSource EnsureSource()
        {
            if (alarmSource != null)
            {
                return alarmSource;
            }
            var go = new GameObject("DashboardAlarms.Audio");
            UnityEngine.Object.DontDestroyOnLoad(go);
            alarmSource = go.AddComponent<AudioSource>();
            alarmSource.playOnAwake = false;
            alarmSource.spatialBlend = 0f;   // plain 2D: same loudness wherever the player is
            alarmSource.bypassEffects = true;
            alarmSource.bypassListenerEffects = true; // ignore the game's low/high-pass filters
            alarmSource.bypassReverbZones = true;
            alarmSource.priority = 0;        // never dropped when many sounds play
            return alarmSource;
        }

        // ---------------------------------------------------------------- stock refresh

        private static void HookCalculator(GameData data)
        {
            ProductionExtraInfoCalculator calc = data.statistics?.production?.extraInfoCalculator;
            if (calc == null || calc == hookedCalculator)
            {
                return;
            }
            calc.onEndCalculate = (Action<double>)Delegate.Combine(calc.onEndCalculate, new Action<double>(OnCalculatorFinished));
            hookedCalculator = calc;
        }

        private static void StartVerify(GameData data)
        {
            verifyOurs.Clear();
            foreach (AlarmDefinition a in Alarms)
            {
                if (a.metric == AlarmMetric.Stock && ResolvePlan(data, a) is AstroStorageStatPlan sp && sp.itemId > 0)
                {
                    StatReader.CollectFactories(data, sp.astroFilter, areaFactories);
                    if (StockCounter.TryRead(sp.itemId, areaFactories, StatReader.ChartIncludesPlayer(data, sp.astroFilter), out double ours))
                    {
                        verifyOurs[a] = ours;
                        sp.CalculateExtraInfo();
                    }
                }
            }
            verifyWaiting = verifyOurs.Count > 0;
        }

        private static void OnCalculatorFinished(double _)
        {
            if (verifyWaiting)
            {
                verifyWaiting = false;
                GameData data = GameMain.data;
                foreach (KeyValuePair<AlarmDefinition, double> kv in verifyOurs)
                {
                    if (data != null && ResolvePlan(data, kv.Key) is AstroStorageStatPlan sp && StatReader.TryReadStock(sp, out double game))
                    {
                        Plugin.Log.LogInfo($"VerifyStockCount: {StatReader.ItemName(sp.itemId)} in {StatReader.AreaName(data, sp.astroFilter)}: ours {kv.Value:N0}, game {game:N0}, diff {kv.Value - game:+#,0;-#,0;0} (ours counted earlier; live stock moves in between)");
                    }
                }
                verifyOurs.Clear();
            }
            if (stockRequested && verifyMaxOurs.Count > 0)
            {
                GameData vd = GameMain.data;
                foreach (KeyValuePair<AlarmDefinition, double> kv in verifyMaxOurs)
                {
                    if (vd != null && ResolvePlan(vd, kv.Key) is AstroItemProductionStatPlan vp)
                    {
                        double game = StatReader.ReadMaxProduction(vp);
                        Plugin.Log.LogInfo($"VerifyMax: {StatReader.ItemName(vp.itemId)} in {StatReader.AreaName(vd, vp.astroFilter)}: ours {kv.Value:N1}/min, game {game:N1}/min, diff {kv.Value - game:+0.0;-0.0;0}");
                    }
                }
                verifyMaxOurs.Clear();
            }
            // Only trust a recount that included our request. The dashboard's own recounts may cover
            // just the planets of its current page, and right after a load every other planet still
            // reads 0 until it has been counted once.
            if (stockRequested)
            {
                stockFresh = true;
            }
            stockRequested = false;
        }

        /// <summary>Ask for a recount on the next frame (after the editor switches to a metric that needs one).</summary>
        public static void RequestRecountSoon()
        {
            lastStockRequestTick = -1;
            lastCountTick = -1;
            lastMaxTick = -1;
        }

        /// <summary>Stock alarms: start our own count (StockCounter) every StockRefreshSeconds.</summary>
        private static void StartStockCountIfDue(GameData data, long now)
        {
            if (StockCounter.Running)
            {
                return;
            }
            long interval = (long)(Math.Max(5f, StockRefreshSeconds) * TicksPerSecond);
            if (lastCountTick >= 0 && now - lastCountTick < interval && now >= lastCountTick)
            {
                return;
            }
            scratchItems.Clear();
            scratchFactories.Clear();
            foreach (AlarmDefinition a in Alarms)
            {
                if (a.metric != AlarmMetric.Stock)
                {
                    continue;
                }
                if (ResolvePlan(data, a) is AstroStorageStatPlan sp && sp.itemId > 0)
                {
                    scratchItems.Add(sp.itemId);
                    StatReader.CollectFactories(data, sp.astroFilter, areaFactories);
                    scratchFactories.AddRange(areaFactories);
                }
            }
            lastCountTick = now;
            if (scratchItems.Count > 0)
            {
                StockCounter.Begin(scratchItems, scratchFactories);
            }
        }

        /// <summary>Max-production alarms: start our own pass (MaxCounter) every StockRefreshSeconds (1.4.1).</summary>
        private static void StartMaxCountIfDue(GameData data, long now)
        {
            if (MaxCounter.Running)
            {
                return;
            }
            long interval = (long)(Math.Max(5f, StockRefreshSeconds) * TicksPerSecond);
            if (lastMaxTick >= 0 && now - lastMaxTick < interval && now >= lastMaxTick)
            {
                return;
            }
            scratchItems.Clear();
            scratchFactories.Clear();
            foreach (AlarmDefinition a in Alarms)
            {
                if (!Metrics.NeedsMax(a.metric))
                {
                    continue;
                }
                if (ResolvePlan(data, a) is AstroItemProductionStatPlan pp && pp.itemId > 0)
                {
                    scratchItems.Add(pp.itemId);
                    StatReader.CollectFactories(data, pp.astroFilter, areaFactories);
                    scratchFactories.AddRange(areaFactories);
                }
            }
            lastMaxTick = now;
            if (scratchItems.Count > 0)
            {
                MaxCounter.Begin(data, scratchItems, scratchFactories);
            }
        }

        private static void RequestStockRefreshIfDue(GameData data, long now)
        {
            // No need to wait for an idle calculator: it runs on the main thread between frames, and
            // planets added while it is counting join the running batch, which only finishes (and
            // fires onEndCalculate) once they are counted. Waiting could starve us while the
            // dashboard is open, because the dashboard queues a new batch the moment one ends.
            long interval = (long)(Math.Max(5f, StockRefreshSeconds) * TicksPerSecond);
            if (lastStockRequestTick >= 0 && now - lastStockRequestTick < interval && now >= lastStockRequestTick && !(stockRequested && now - lastStockRequestTick > interval * 4))
            {
                return;
            }
            bool any = false;
            foreach (AlarmDefinition a in Alarms)
            {
                if (!a.enabled || !Metrics.NeedsMax(a.metric))
                {
                    continue; // stock alarms use StockCounter
                }
                // queues the plan's factories; the game counts one per tick
                StatPlan plan = ResolvePlan(data, a);
                if (plan is AstroStorageStatPlan sp && sp.itemId > 0)
                {
                    sp.CalculateExtraInfo();
                    any = true;
                }
                else if (plan is AstroItemProductionStatPlan pp && pp.itemId > 0)
                {
                    pp.CalculateExtraInfo();
                    any = true;
                }
            }
            if (any)
            {
                stockRequested = true;
                lastStockRequestTick = now;
            }
        }

        // ---------------------------------------------------------------- text helpers

        public static string Describe(AlarmDefinition a)
        {
            GameData data = GameMain.data;
            string item = StatReader.ItemName(a.itemId);
            string area = data != null ? StatReader.AreaName(data, a.astroFilter) : "";
            string metric = Metrics.Name(a.metric);
            string unit = Metrics.Unit(a.metric);
            string cond = a.trigger == AlarmTrigger.Below ? $"< {Format(a.threshold)}{unit}"
                : a.trigger == AlarmTrigger.Above ? $"> {Format(a.threshold)}{unit}"
                : L.T($"{a.dropPercent:0.#}% below {a.averageMinutes:0.#}-min average", $"低于 {a.averageMinutes:0.#} 分钟平均值 {a.dropPercent:0.#}%");
            return $"{item} {metric} ({area}) {cond}";
        }

        /// <summary>A value with its metric's unit, e.g. "22.1k/min", "92.5%", "1.2M".</summary>
        public static string FormatValue(AlarmDefinition a, double v)
        {
            return double.IsNaN(v) ? "-" : Format(v) + Metrics.Unit(a.metric);
        }

        public static string Format(double v)
        {
            if (double.IsNaN(v))
            {
                return "-";
            }
            double abs = Math.Abs(v);
            if (abs >= 1e9)
            {
                return (v / 1e9).ToString("0.##") + "G";
            }
            if (abs >= 1e6)
            {
                return (v / 1e6).ToString("0.##") + "M";
            }
            if (abs >= 1e4)
            {
                return (v / 1e3).ToString("0.#") + "k";
            }
            return v.ToString("0.#");
        }

        // ---------------------------------------------------------------- save / load

        public static void Export(BinaryWriter w)
        {
            // Container version 1: the alarms only. (Version 2 came from unreleased 1.1.0 test builds that also held
            // the ILS advisor's data, which now lives in the Route Optimizer mod.)
            w.Write(1);
            int count = 0;
            foreach (AlarmDefinition a in Alarms)
            {
                if (!a.isDraft)
                {
                    count++;
                }
            }
            w.Write(count);
            foreach (AlarmDefinition a in Alarms)
            {
                if (!a.isDraft)
                {
                    a.Write(w);
                }
            }
        }

        public static void Import(BinaryReader r)
        {
            Clear();
            int version = r.ReadInt32();
            int count = r.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                AlarmDefinition a = AlarmDefinition.Read(r);
                a.ResetRuntime();
                Alarms.Add(a);
            }
            // Version 2 (1.1.0 test builds): the ILS advisor's data follows. Keep the bytes for Route Optimizer,
            // which takes them over on its first tick after the load (see Api.TakeLegacyIlsData).
            Api.LegacyIlsData = null;
            if (version >= 2 && r.BaseStream.Position < r.BaseStream.Length)
            {
                var rest = new System.IO.MemoryStream();
                r.BaseStream.CopyTo(rest);
                Api.LegacyIlsData = rest.ToArray();
            }
            Plugin.Log?.LogInfo($"Loaded {Alarms.Count} dashboard alarm(s)");
        }
    }
}
