using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace DashboardAlarms
{
    /// <summary>
    /// IMGUI windows: the per-chart alarm editor (opened from a chart's menu on the dashboard)
    /// and the alarm banner shown at the top of the screen whenever an alarm is raised.
    /// </summary>
    public static class AlarmWindow
    {
        private const int EditorWindowId = 0x0DA5_A1A0;
        private const int ListWindowId = 0x0DA5_A1A1;

        // editor state
        private static AlarmDefinition editing;
        private static bool editingIsNew;
        private static Rect editorRect = new Rect(0, 0, 440, 470);
        private static string thresholdText = "";
        private static string dropText = "";
        private static string averageText = "";
        private static string holdText = "";
        private static string repeatText = "";
        private static string snoozeText = "";

        // list state
        private static bool listOpen;
        private static Rect listRect = new Rect(0, 0, 620, 360);
        private static Vector2 listScroll;

        private static Rect bannerRect;
        // where the user dragged the banner: its centre x and top y as fractions of the screen; NaN = automatic (top
        // centre). Saved in the config file, so it is kept from game to game.
        internal static float BannerFx = float.NaN, BannerFy = float.NaN;
        private static bool bannerDragging, bannerMoved;
        private static Vector2 bannerGrab;
        private static GUIStyle bannerStyle;
        private static GUIStyle wrapLabel;
        private static GUIStyle bannerLineStyle;
        private static GUIStyle bannerSnoozedStyle;
        private static GUIStyle bannerTitleStyle;

        public static bool EditorOpen => editing != null;
        public static bool ListOpen => listOpen;

        /// <summary>True when the mouse is over one of our windows (used to keep clicks from reaching the game).</summary>
        public static bool MouseOverUs
        {
            get
            {
                Vector2 m = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
                float s = Scale;
                m /= s;
                return (editing != null && editorRect.Contains(m))
                    || (listOpen && listRect.Contains(m))
                    || (AlarmManager.RaisedCount > 0 && bannerRect.Contains(m));
            }
        }

        private static readonly List<Rect> activeRects = new List<Rect>();

        /// <summary>GUI-space rects of everything currently on screen (for the input blocker).</summary>
        public static List<Rect> ActiveRects()
        {
            activeRects.Clear();
            bool visible = GameMain.data != null && GameMain.isRunning && UIRoot.instance != null && UIRoot.instance.uiGame.active;
            if (!visible)
            {
                return activeRects;
            }
            if (editing != null)
            {
                activeRects.Add(editorRect);
            }
            if (listOpen)
            {
                activeRects.Add(listRect);
            }
            if (AlarmManager.RaisedCount > 0 && bannerRect.width > 0)
            {
                activeRects.Add(bannerRect);
            }
            return activeRects;
        }

        /// <summary>True when one of our text fields has keyboard focus.</summary>
        public static bool Typing => ((editing != null || listOpen) && GUIUtility.keyboardControl != 0);

        private static float Scale => Mathf.Max(0.5f, Plugin.UiScale);

        /// <summary>Bottom edge of the alarm banner in screen pixels, or 0 when it isn't shown.</summary>
        // Route Optimizer puts its notice below the banner only while the banner is in its automatic place
        internal static float BannerBottomPixels => AlarmManager.RaisedCount > 0 && bannerRect.height > 0 && float.IsNaN(BannerFx) ? bannerRect.yMax * Scale : 0f;

        public static void OpenEditor(StatPlan plan)
        {
            AlarmDefinition existing = AlarmManager.Find(plan.id);
            if (existing != null)
            {
                editing = existing;
                editingIsNew = false;
            }
            else
            {
                editing = AlarmManager.CreateFor(plan);
                editing.isDraft = true; // not live or saved until Create is pressed
                editingIsNew = true;
                if (StatReader.SupportsRate(plan))
                {
                    editing.metric = AlarmMetric.Production;
                }
            }
            thresholdText = editing.threshold.ToString("0.###", CultureInfo.InvariantCulture);
            dropText = editing.dropPercent.ToString("0.###", CultureInfo.InvariantCulture);
            averageText = editing.averageMinutes.ToString("0.###", CultureInfo.InvariantCulture);
            holdText = editing.holdSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            repeatText = editing.repeatSoundSeconds.ToString("0.###", CultureInfo.InvariantCulture);
            snoozeText = editing.snoozeMinutes.ToString("0.###", CultureInfo.InvariantCulture);
            if (editorRect.x <= 0 && editorRect.y <= 0)
            {
                editorRect.x = (Screen.width / Scale - editorRect.width) / 2;
                editorRect.y = (Screen.height / Scale - editorRect.height) / 3;
            }
            GUIUtility.keyboardControl = 0;
        }

        public static void CloseEditor(bool discardNew)
        {
            if (editing != null && editingIsNew && discardNew)
            {
                AlarmManager.Remove(editing);
            }
            editing = null;
            editingIsNew = false;
            GUIUtility.keyboardControl = 0;
        }

        public static void ToggleList()
        {
            listOpen = !listOpen;
            if (listOpen && listRect.x <= 0 && listRect.y <= 0)
            {
                listRect.x = (Screen.width / Scale - listRect.width) / 2;
                listRect.y = (Screen.height / Scale - listRect.height) / 3;
            }
        }

        public static void Reset()
        {
            editing = null;
            editingIsNew = false;
            listOpen = false;
        }

        public static void Draw()
        {
            if (GameMain.data == null || !GameMain.isRunning || UIRoot.instance == null || !UIRoot.instance.uiGame.active)
            {
                return;
            }
            GUISkin oldSkin = GUI.skin;
            GUI.skin = GameSkin.Skin; // the game-themed look for everything drawn below
            EnsureStyles();
            Matrix4x4 old = GUI.matrix;
            float s = Scale;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s, s, 1));
            try
            {
                DrawAll();
            }
            finally
            {
                GUI.matrix = old;
                GUI.skin = oldSkin;
            }
        }

        private static void DrawAll()
        {
            DrawBanner();
            if (editing != null)
            {
                if (!AlarmManager.Alarms.Contains(editing))
                {
                    editing = null; // its chart went away
                }
                else
                {
                    editorRect = GUILayout.Window(EditorWindowId, editorRect, DrawEditor, L.T("Dashboard alarm", "仪表盘警报"));
                }
            }
            if (listOpen)
            {
                listRect = GUILayout.Window(ListWindowId, listRect, DrawList, L.T("Dashboard alarms", "仪表盘警报"));
            }
        }

        internal static void EnsureStyles()
        {
            if (bannerStyle != null)
            {
                return;
            }
            bannerStyle = new GUIStyle(GUI.skin.box); // marks the styles as built
            wrapLabel = new GUIStyle(GUI.skin.label) { wordWrap = true };
            bannerLineStyle = GameSkin.BannerLine;
            bannerTitleStyle = GameSkin.BannerTitle;
            bannerSnoozedStyle = GameSkin.BannerSnoozed;
        }

        // ---------------------------------------------------------------- banner

        private static void DrawBanner()
        {
            // snoozed alarms leave the banner entirely (they stay in the list, Ctrl+Shift+A, with Unsnooze)
            int total = AlarmManager.RaisedCount;
            if (total == 0)
            {
                bannerRect = Rect.zero;
                bannerDragging = false;
                bannerContentH = 0; // start from the estimate next time it appears
                return;
            }
            int alarming = AlarmManager.RaisedCount;
            int snoozed = AlarmManager.ShownCount - alarming; // only mentioned in the title

            // Size everything from the real text so nothing is cut off at any UI scale or font.
            const float pad = 8;
            const float gap = 6;
            float w = Mathf.Min(760, Screen.width / Scale - 40);
            float inner = w - 2 * pad;
            GUIStyle button = GUI.skin.button;

            // alarming first, then snoozed; at most 5 lines
            int shown = Math.Min(total, 5);
            var lines = new List<KeyValuePair<AlarmDefinition, string>>();
            for (int pass = 0; pass < 1; pass++)
            {
                foreach (AlarmDefinition a in AlarmManager.Alarms)
                {
                    bool wanted = pass == 0 ? a.state == AlarmState.Alarming : a.state == AlarmState.Snoozed;
                    if (!wanted || lines.Count >= shown)
                    {
                        continue;
                    }
                    string mark = a.state == AlarmState.Snoozed ? L.T($"(snoozed, {FormatDuration(AlarmManager.SnoozeSecondsLeft(a))} left)  ", $"（已暂停，剩余 {FormatDuration(AlarmManager.SnoozeSecondsLeft(a))}）  ") : "";
                    lines.Add(new KeyValuePair<AlarmDefinition, string>(a, L.T($"{mark}{AlarmManager.Describe(a)}  -  now {AlarmManager.FormatValue(a, a.lastValue)}", $"{mark}{AlarmManager.Describe(a)}  -  当前 {AlarmManager.FormatValue(a, a.lastValue)}")));
                }
            }
            float rowsH = 0;
            bool confirmShown = false;
            foreach (KeyValuePair<AlarmDefinition, string> line in lines)
            {
                if (line.Key == confirmRemove)
                {
                    confirmShown = true;
                    rowsH += WrappedHeight(bannerLineStyle, RemoveQuestion(line.Key), inner - bannerLineStyle.margin.horizontal) + gap
                        + button.CalcHeight(new GUIContent(RemoveYes), 80) + gap;
                    continue;
                }
                float labelW = inner - RowButtonsWidth(button, line.Key) - gap;
                rowsH += Mathf.Max(button.CalcHeight(new GUIContent("x"), 80), WrappedHeight(LineStyle(line.Key), line.Value, labelW)) + gap;
            }
            if (!confirmShown)
            {
                confirmRemove = null; // its alarm cleared or scrolled out: forget the question
            }
            float headerH = button.CalcHeight(new GUIContent(L.T("List", "列表")), 60) + gap;
            float moreH = total > shown ? bannerLineStyle.CalcHeight(new GUIContent("x"), inner) : 0;
            float estimate = headerH + rowsH + moreH;
            // measured height from the last frame wins; the estimate only covers the very first frame
            float h = pad + (bannerContentH > 0 ? bannerContentH : estimate) + pad;
            float sw = Screen.width / Scale, sh = Screen.height / Scale;
            bool placedByUser = !float.IsNaN(BannerFx) && !float.IsNaN(BannerFy);
            float bx = placedByUser ? BannerFx * sw - w / 2 : (sw - w) / 2;
            float by = placedByUser ? BannerFy * sh : 70;
            bannerRect = new Rect(Mathf.Clamp(bx, 0, Mathf.Max(0, sw - w)), Mathf.Clamp(by, 0, Mathf.Max(0, sh - h)), w, h);

            // the shared alert panel (same look as Route Optimizer's notice)
            GameSkin.DrawBannerPanel(bannerRect, alarming > 0);

            // the layout area is taller than the panel so content is never clipped while the size catches up
            GUILayout.BeginArea(new Rect(bannerRect.x + pad, bannerRect.y + pad, inner, Mathf.Max(h, estimate + 2 * pad) + 400));
            GUILayout.BeginHorizontal();
            string title = alarming > 0 ? L.T($"{alarming} dashboard alarm{(alarming == 1 ? "" : "s")}", $"{alarming} 个仪表盘警报") : L.T("Dashboard alarms", "仪表盘警报");
            if (snoozed > 0)
            {
                title += L.T($" ({snoozed} snoozed)", $"（{snoozed} 个已暂停）");
            }
            GUILayout.Label(title, bannerTitleStyle, GUILayout.ExpandWidth(true));
            // only useful with two or more alarms going off; with one it would just repeat that line's Snooze
            if (alarming >= 2 && GUILayout.Button(SnoozeAllLabel, GUILayout.Width(ButtonWidth(button, SnoozeAllLabel))))
            {
                AlarmManager.SnoozeAllRaised();
            }
            if (GUILayout.Button(L.T("List", "列表"), GUILayout.Width(ButtonWidth(button, L.T("List", "列表")))))
            {
                ToggleList();
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(gap);

            foreach (KeyValuePair<AlarmDefinition, string> line in lines)
            {
                AlarmDefinition a = line.Key;
                if (a == confirmRemove)
                {
                    float qW = inner - bannerLineStyle.margin.horizontal;
                    GUILayout.Label(RemoveQuestion(a), bannerLineStyle, GUILayout.Width(qW), GUILayout.Height(WrappedHeight(bannerLineStyle, RemoveQuestion(a), qW)));
                    GUILayout.Space(gap);
                    GUILayout.BeginHorizontal();
                    GUILayout.FlexibleSpace();
                    if (GUILayout.Button(RemoveYes, GUILayout.Width(ButtonWidth(button, RemoveYes))))
                    {
                        AlarmManager.Remove(a);
                        if (editing == a)
                        {
                            CloseEditor(false);
                        }
                        confirmRemove = null;
                    }
                    GUILayout.Space(gap);
                    if (GUILayout.Button(RemoveNo, GUILayout.Width(ButtonWidth(button, RemoveNo))))
                    {
                        confirmRemove = null;
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.Space(gap);
                    continue;
                }
                string action = RowAction(a);
                float labelW = inner - RowButtonsWidth(button, a) - gap;
                GUILayout.BeginHorizontal();
                GUILayout.Label(line.Value, LineStyle(a), GUILayout.Width(labelW), GUILayout.Height(WrappedHeight(LineStyle(a), line.Value, labelW)));
                GUILayout.Space(gap);
                if (GUILayout.Button(action, GUILayout.Width(ButtonWidth(button, action))))
                {
                    if (a.state == AlarmState.Snoozed)
                    {
                        AlarmManager.Unsnooze(a);
                    }
                    else
                    {
                        AlarmManager.Snooze(a, a.snoozeMinutes);
                    }
                }
                GUILayout.Space(gap);
                if (GUILayout.Button(EditLabel, GUILayout.Width(ButtonWidth(button, EditLabel))))
                {
                    StatPlan plan = AlarmManager.ResolvePlan(GameMain.data, a);
                    if (plan != null)
                    {
                        OpenEditor(plan);
                    }
                }
                GUILayout.Space(gap);
                if (GUILayout.Button(RemoveAsk, GUILayout.Width(ButtonWidth(button, RemoveAsk))))
                {
                    confirmRemove = a;
                }
                GUILayout.EndHorizontal();
                GUILayout.Space(gap);
            }
            if (total > shown)
            {
                GUILayout.Label(L.T($"...and {total - shown} more (List shows all)", $"……还有 {total - shown} 个（列表中显示全部）"), bannerLineStyle);
            }
            // Measure where the content really ended (GUILayout adds margins the estimate can't see);
            // the next frame sizes the panel from this.
            GUILayout.Label(GUIContent.none, GUIStyle.none, GUILayout.Height(1));
            if (Event.current.type == EventType.Repaint)
            {
                bannerContentH = GUILayoutUtility.GetLastRect().yMax;
            }
            GUILayout.EndArea();
            DragBanner(sw, sh);
        }

        /// <summary>
        /// Drag the banner anywhere on screen by its body (the buttons still click); the spot is saved to the config.
        /// Double-click it to put it back in its automatic place.
        /// </summary>
        private static void DragBanner(float sw, float sh)
        {
            Event e = Event.current;
            if (e.type == EventType.MouseDown && e.button == 0 && bannerRect.Contains(e.mousePosition))
            {
                if (e.clickCount == 2)
                {
                    bannerDragging = false;
                    Plugin.SaveBannerPosition(float.NaN, float.NaN);
                }
                else
                {
                    bannerDragging = true;
                    bannerMoved = false;
                    bannerGrab = e.mousePosition - bannerRect.position;
                }
                e.Use();
            }
            else if (bannerDragging && e.type == EventType.MouseDrag)
            {
                Vector2 pos = e.mousePosition - bannerGrab;
                pos.x = Mathf.Clamp(pos.x, 0, Mathf.Max(0, sw - bannerRect.width));
                pos.y = Mathf.Clamp(pos.y, 0, Mathf.Max(0, sh - bannerRect.height));
                BannerFx = (pos.x + bannerRect.width / 2) / sw;
                BannerFy = pos.y / sh;
                bannerMoved = true;
                e.Use();
            }
            else if (bannerDragging && e.rawType == EventType.MouseUp)
            {
                bannerDragging = false;
                if (bannerMoved)
                {
                    Plugin.SaveBannerPosition(BannerFx, BannerFy);
                }
                e.Use();
            }
        }

        /// <summary>Height of the banner's content as last drawn (0 until the first repaint).</summary>
        private static float bannerContentH;

        private static readonly Dictionary<GUIStyle, GUIStyle> singleLine = new Dictionary<GUIStyle, GUIStyle>();

        /// <summary>A full-width wrapped label in the editor window, tall enough for every line.</summary>
        private static void Note(string text, GUIStyle style)
        {
            float width = editorRect.width - GUI.skin.window.padding.horizontal - style.margin.horizontal;
            GUILayout.Label(text, style, GUILayout.Height(WrappedHeight(style, text, width)));
        }

        /// <summary>
        /// Height a word-wrapped label needs at this width. GUIStyle.CalcHeight under-measures wrapped text
        /// with the game's font, so the lines are counted here by wrapping word by word with single-line
        /// measurements (which are accurate), with a little slack per line.
        /// </summary>
        private static float WrappedHeight(GUIStyle style, string text, float width)
        {
            if (!singleLine.TryGetValue(style, out GUIStyle one))
            {
                one = new GUIStyle(style) { wordWrap = false };
                singleLine[style] = one;
            }
            float pad = style.padding.horizontal;
            // wrap 6% early: the game font renders a little wider than single-line measurements, so a word that
            // "just fits" by the count wraps on screen and the last line was cut off (user screenshot 2026-12-07)
            float avail = Mathf.Max(20f, (width - pad) * 0.94f);
            float lineH = one.CalcSize(new GUIContent("Ag")).y - style.padding.vertical;
            float spaceW = one.CalcSize(new GUIContent("a a")).x - one.CalcSize(new GUIContent("aa")).x;
            int lines = 1;
            float x = 0;
            foreach (string word in (text ?? "").Split(' '))
            {
                if (word.Length == 0)
                {
                    continue;
                }
                float w = one.CalcSize(new GUIContent(word)).x - pad;
                if (x > 0 && x + spaceW + w > avail)
                {
                    lines++;
                    x = w;
                }
                else
                {
                    x += (x > 0 ? spaceW : 0) + w;
                }
            }
            float counted = lines * lineH * 1.15f + style.padding.vertical + 2;
            return Mathf.Max(style.CalcHeight(new GUIContent(text), width), counted);
        }

        // Removing an alarm from the banner: a two-step "Remove..." -> "Delete alarm" / "Keep" so one stray click can't do it.
        private static string RemoveAsk => L.T("Remove...", "移除……");
        private static string RemoveYes => L.T("Delete alarm", "删除警报");
        private static string RemoveNo => L.T("Keep", "保留");
        private static AlarmDefinition confirmRemove;

        private static string RemoveQuestion(AlarmDefinition a) =>
            L.T($"Delete this alarm? It stops watching {AlarmManager.Describe(a)} and won't sound again. "
            + $"The chart stays on your dashboard. To be warned again later, add a new alarm from the chart's menu.",
            $"删除此警报？它将停止监视 {AlarmManager.Describe(a)}，且不会再响。图表仍保留在仪表盘上。以后如需提醒，请从图表菜单重新添加警报。");

        /// <summary>
        /// Width taken by a line's three buttons, including the margins GUILayout puts around every control
        /// (label margin + each button's margin + our 6px spaces), so the last button never runs past the edge.
        /// </summary>
        private static float RowButtonsWidth(GUIStyle button, AlarmDefinition a)
        {
            float buttons = ButtonWidth(button, RowAction(a)) + ButtonWidth(button, EditLabel) + ButtonWidth(button, RemoveAsk);
            float margins = 3 * button.margin.horizontal + bannerLineStyle.margin.horizontal;
            return buttons + margins + 3 * 6 + 4; // 3 spaces (label|snooze|edit|remove) + a little slack
        }

        private static string EditLabel => L.T("Edit", "编辑");
        private static string SnoozeAllLabel => L.T("Snooze all", "全部暂停");

        /// <summary>The one button on a banner line: Snooze while alarming, Unsnooze while snoozed.</summary>
        private static string RowAction(AlarmDefinition a) => a.state == AlarmState.Snoozed ? L.T("Unsnooze", "取消暂停") : SnoozeLabel(a);

        private static GUIStyle LineStyle(AlarmDefinition a) => a.state == AlarmState.Snoozed ? bannerSnoozedStyle : bannerLineStyle;

        private static string FormatDuration(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return s >= 60 ? $"{s / 60}:{s % 60:00}" : $"{s}s";
        }

        private static string SnoozeLabel(AlarmDefinition a) => L.T($"Snooze {a.snoozeMinutes:0.#} min", $"暂停 {a.snoozeMinutes:0.#} 分钟");

        private static float ButtonWidth(GUIStyle style, string text) => style.CalcSize(new GUIContent(text)).x + 12;

        // ---------------------------------------------------------------- editor

        private static void DrawEditor(int id)
        {
            AlarmDefinition a = editing;
            StatPlan plan = AlarmManager.ResolvePlan(GameMain.data, a);
            if (plan == null)
            {
                GUILayout.Label(L.T("This chart no longer exists.", "此图表已不存在。"));
                if (GUILayout.Button(L.T("Close", "关闭")))
                {
                    CloseEditor(true);
                }
                GUI.DragWindow();
                return;
            }

            Note(L.T("Chart: ", "图表：") + $"{plan.displayName}  -  {StatReader.ItemName(a.itemId)}, {StatReader.AreaName(GameMain.data, a.astroFilter)}", wrapLabel);
            GUILayout.Space(4);

            a.enabled = GameSkin.Toggle(a.enabled, L.T("Alarm enabled", "启用警报"));
            GUILayout.Space(4);

            // metric
            GUILayout.Label(L.T("Watch", "监视"), GameSkin.Header);
            if (plan is AstroItemProductionStatPlan pp)
            {
                int current = Array.IndexOf(RateMetrics, a.metric);
                int m = Choice(current < 0 ? 0 : current, RateMetricLabels, 3);
                if (RateMetrics[m] != a.metric)
                {
                    a.metric = RateMetrics[m];
                    a.ResetRuntime(); // old samples were of a different number
                    if (Metrics.NeedsMax(a.metric))
                    {
                        AlarmManager.RequestRecountSoon();
                    }
                }
                string window = StatReader.RateWindowName(pp);
                string note = pp.timeLevel == 5 ? L.T(" (the chart is set to totals, so the alarm uses 1 minute)", "（图表设为总计，因此警报使用 1 分钟）") : "";
                switch (a.metric)
                {
                    case AlarmMetric.MaxProduction:
                        Note(L.T("The most this area's powered machines can make per minute, counting proliferator: the game's reference rate.", "该区域通电设备每分钟最多能生产的数量（计入增产剂）：即游戏的参考速率。"), GameSkin.DimLabel);
                        break;
                    case AlarmMetric.UsePercent:
                        Note(L.T($"Consumption ({window} average{note}) as a % of max production. 90 means you are using 90% of what your machines can make.", $"消耗（{window}平均{note}）占最大产能的百分比。90 表示你使用了设备产能的 90%。"), GameSkin.DimLabel);
                        break;
                    default:
                        Note(L.T($"Uses the chart's {window} average{note}, the same number the chart shows.", $"使用图表的{window}平均值{note}，与图表显示的数字相同。"), GameSkin.DimLabel);
                        break;
                }
            }
            else
            {
                a.metric = AlarmMetric.Stock;
                GUILayout.Label(L.T("  Stock (total items in storage, as the chart shows)", "  库存（仓储中的物品总数，与图表一致）"));
            }
            GUILayout.Space(4);

            // trigger
            GUILayout.Label(L.T("Trigger", "触发条件"), GameSkin.Header);
            var trigger = (AlarmTrigger)Choice((int)a.trigger, new[] { L.T("Below", "低于"), L.T("Above", "高于"), L.T("% drop from average", "低于平均值 %") }, 3);
            if (trigger != a.trigger)
            {
                a.trigger = trigger;
                a.ResetRuntimeTimersOnly();
            }
            if (a.trigger == AlarmTrigger.DropPercent)
            {
                Row(L.T("Drop %", "下降 %"), ref dropText, v => a.dropPercent = Math.Max(0.1, Math.Min(100, v)));
                Row(L.T("Average over (minutes)", "平均时长（分钟）"), ref averageText, v => a.averageMinutes = (float)Math.Max(0.5, v));
                GUILayout.BeginHorizontal();
                GUILayout.Label(L.T("The average freezes while a drop is in progress.", "下降期间平均值保持不变。"), GameSkin.DimLabel);
                if (GUILayout.Button(L.T("Reset average", "重置平均值"), GUILayout.Width(ButtonWidth(GUI.skin.button, L.T("Reset average", "重置平均值")))))
                {
                    // accept the current level as the new normal
                    a.history.Clear();
                    a.lastAverage = double.NaN;
                    a.ResetRuntimeTimersOnly();
                }
                GUILayout.EndHorizontal();
            }
            else
            {
                string thresholdLabel = a.metric == AlarmMetric.Stock ? L.T("Threshold (items)", "阈值（个）")
                    : a.metric == AlarmMetric.UsePercent ? L.T("Threshold (%)", "阈值（%）") : L.T("Threshold (per minute)", "阈值（每分钟）");
                Row(thresholdLabel, ref thresholdText, v => a.threshold = v);
            }
            Row(L.T("Hold time (seconds)", "持续时间（秒）"), ref holdText, v => a.holdSeconds = (float)Math.Max(0, v));
            GUILayout.Space(4);

            // alarm
            a.playSound = GameSkin.Toggle(a.playSound, L.T("Play sound", "播放声音"));
            if (a.playSound)
            {
                Note(L.T("Sounds (pick one or more; they play together)", "声音（可选一个或多个，会同时播放）"), GameSkin.DimLabel);
                int n = Sounds.Options.GetLength(0);
                for (int i = 0; i < n; i++)
                {
                    if (i % 3 == 0)
                    {
                        GUILayout.BeginHorizontal();
                    }
                    string sound = Sounds.Options[i, 0];
                    bool on = a.sounds.Contains(sound);
                    if (ChoiceButton(on, Sounds.Label(i)))
                    {
                        if (on)
                        {
                            a.sounds.Remove(sound);
                        }
                        else
                        {
                            // keep the list in menu order so it reads the same everywhere
                            a.sounds.Add(sound);
                            a.sounds.Sort((x, y) => SoundIndex(x).CompareTo(SoundIndex(y)));
                        }
                    }
                    if (i % 3 == 2 || i == n - 1)
                    {
                        GUILayout.EndHorizontal();
                    }
                }
                GUILayout.BeginHorizontal();
                if (a.sounds.Count == 0)
                {
                    GUILayout.Label(L.T("No sound picked: the alarm will be silent.", "未选择声音：警报将静音。"), GameSkin.DimLabel);
                }
                GUILayout.FlexibleSpace();
                GUI.enabled = a.sounds.Count > 0;
                if (GUILayout.Button(L.T("Test", "试听"), GUILayout.Width(60)))
                {
                    AlarmManager.PlaySounds(a.sounds, diagnose: true);
                }
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                Row(L.T("Repeat sound every (s, 0 = once)", "重复播放间隔（秒，0 = 一次）"), ref repeatText, v => a.repeatSoundSeconds = (float)Math.Max(0, v));
            }
            Row(L.T("Snooze length (minutes)", "暂停时长（分钟）"), ref snoozeText, v => a.snoozeMinutes = (float)Math.Max(0.1, v));

            GUILayout.Space(6);
            string avg = a.trigger == AlarmTrigger.DropPercent ? L.T("   average ", "   平均 ") + AlarmManager.FormatValue(a, a.lastAverage) : "";
            string max = a.metric == AlarmMetric.UsePercent && a.hasMax ? L.T($"   (max production {AlarmManager.Format(a.lastMax)}/min)", $"   （最大产能 {AlarmManager.Format(a.lastMax)}/分钟）") : "";
            if (Metrics.NeedsRecount(a.metric) && !a.hasValue)
            {
                Note(L.T("Now: waiting for the game to count machines and storage (a few seconds)...", "当前：等待游戏统计设备和仓储（几秒钟）……"), GameSkin.DimLabel);
            }
            else
            {
                Note(L.T($"Now: {AlarmManager.FormatValue(a, a.lastValue)}{max}{avg}   state: {Metrics.StateName(a.state)}", $"当前：{AlarmManager.FormatValue(a, a.lastValue)}{max}{avg}   状态：{Metrics.StateName(a.state)}"), wrapLabel);
            }

            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(editingIsNew ? L.T("Create", "创建") : L.T("Done", "完成")))
            {
                a.isDraft = false;
                a.ResetRuntimeTimersOnly();
                CloseEditor(false);
            }
            if (!editingIsNew && GUILayout.Button(L.T("Delete alarm", "删除警报")))
            {
                AlarmManager.Remove(a);
                CloseEditor(false);
            }
            if (GUILayout.Button(editingIsNew ? L.T("Cancel", "取消") : L.T("Close", "关闭")))
            {
                CloseEditor(true);
            }
            GUILayout.EndHorizontal();

            L.DrawNote();
            GUI.DragWindow();
        }

        private static readonly AlarmMetric[] RateMetrics =
        {
            AlarmMetric.Production, AlarmMetric.Consumption, AlarmMetric.Net,
            AlarmMetric.MaxProduction, AlarmMetric.UsePercent,
        };

        private static string[] RateMetricLabels => new[]
        {
            L.T("Production/min", "产量/分钟"), L.T("Consumption/min", "消耗/分钟"), L.T("Net/min", "净产量/分钟"),
            L.T("Max production/min", "最大产能/分钟"), L.T("Use % of max", "占最大产能 %"),
        };

        private static int SoundIndex(string sound)
        {
            for (int i = 0; i < Sounds.Options.GetLength(0); i++)
            {
                if (Sounds.Options[i, 0] == sound)
                {
                    return i;
                }
            }
            return int.MaxValue;
        }

        /// <summary>A row-wrapped set of buttons where exactly one is selected (and clearly highlighted).</summary>
        private static int Choice(int current, string[] labels, int perRow)
        {
            int result = current;
            for (int i = 0; i < labels.Length; i++)
            {
                if (i % perRow == 0)
                {
                    GUILayout.BeginHorizontal();
                }
                if (ChoiceButton(i == current, labels[i]))
                {
                    result = i;
                }
                if (i % perRow == perRow - 1 || i == labels.Length - 1)
                {
                    GUILayout.EndHorizontal();
                }
            }
            return result;
        }

        /// <summary>A button drawn tinted with a marker when on. Returns true when clicked.</summary>
        private static bool ChoiceButton(bool on, string label)
        {
            // selected: filled cyan with a bright edge (the game's "active tab" look)
            return GUILayout.Button(label, on ? GameSkin.SelectedButton : GUI.skin.button, GUILayout.MinWidth(120));
        }

        private static void Row(string label, ref string text, Action<double> apply)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(230));
            string next = GUILayout.TextField(text, GUILayout.Width(150));
            GUILayout.EndHorizontal();
            if (next != text)
            {
                text = next;
                if (TryParse(next, out double v))
                {
                    apply(v);
                }
            }
        }

        /// <summary>Accepts 1234, 1,234, 1.5k, 2M, 0.5G.</summary>
        public static bool TryParse(string s, out double value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(s))
            {
                return false;
            }
            s = s.Trim().Replace(",", "").Replace("_", "");
            double mul = 1;
            char last = char.ToLowerInvariant(s[s.Length - 1]);
            if (last == 'k') { mul = 1e3; s = s.Substring(0, s.Length - 1); }
            else if (last == 'm') { mul = 1e6; s = s.Substring(0, s.Length - 1); }
            else if (last == 'g' || last == 'b') { mul = 1e9; s = s.Substring(0, s.Length - 1); }
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
            {
                return false;
            }
            value = v * mul;
            return true;
        }

        // ---------------------------------------------------------------- list

        private static void DrawList(int id)
        {
            listScroll = DrawAlarmRows(listScroll, 280);
            GUILayout.BeginHorizontal();
            if (RouteOptimizerLink.Present && GUILayout.Button(L.T("Route Optimizer", "航线优化器")))
            {
                RouteOptimizerLink.ToggleWindow();
            }
            if (GUILayout.Button(L.T("Close", "关闭")))
            {
                listOpen = false;
            }
            GUILayout.EndHorizontal();
            L.DrawNote();
            GUI.DragWindow();
        }

        /// <summary>The dashboard alarm rows (toggle, state, value, snooze, edit, delete); also shown as a tab of Route Optimizer (via Api).</summary>
        internal static Vector2 DrawAlarmRows(Vector2 scroll, float height)
        {
            scroll = GUILayout.BeginScrollView(scroll, GUILayout.Height(height));
            if (AlarmManager.Alarms.Count == 0)
            {
                GUILayout.Label(L.T("No alarms yet. Open the Dashboard, click a production or storage chart's menu button, and choose \"Add alarm...\".", "还没有警报。打开仪表盘，点击生产或仓储图表的菜单按钮，选择“添加警报……”。"), GameSkin.DimLabel);
            }
            AlarmDefinition remove = null;
            foreach (AlarmDefinition a in AlarmManager.Alarms)
            {
                GUILayout.BeginHorizontal();
                bool en = GameSkin.Toggle(a.enabled, "", GUILayout.Width(22));
                if (en != a.enabled)
                {
                    a.enabled = en;
                    a.ResetRuntimeTimersOnly();
                }
                GUILayout.Label(L.T($"[{Metrics.StateName(a.state)}] {AlarmManager.Describe(a)} - now {AlarmManager.FormatValue(a, a.lastValue)}", $"[{Metrics.StateName(a.state)}] {AlarmManager.Describe(a)} - 当前 {AlarmManager.FormatValue(a, a.lastValue)}"), wrapLabel, GUILayout.ExpandWidth(true));
                if (a.IsRaised && GUILayout.Button(L.T("Snooze", "暂停"), GUILayout.Width(ButtonWidth(GUI.skin.button, L.T("Snooze", "暂停")))))
                {
                    AlarmManager.Snooze(a, a.snoozeMinutes);
                }
                if (a.state == AlarmState.Snoozed && GUILayout.Button(L.T("Unsnooze", "取消暂停"), GUILayout.Width(ButtonWidth(GUI.skin.button, L.T("Unsnooze", "取消暂停")))))
                {
                    AlarmManager.Unsnooze(a);
                }
                if (GUILayout.Button(L.T("Edit", "编辑"), GUILayout.Width(ButtonWidth(GUI.skin.button, L.T("Edit", "编辑")))))
                {
                    StatPlan plan = AlarmManager.ResolvePlan(GameMain.data, a);
                    if (plan != null)
                    {
                        OpenEditor(plan);
                    }
                }
                if (GUILayout.Button(L.T("Delete", "删除"), GUILayout.Width(ButtonWidth(GUI.skin.button, L.T("Delete", "删除")))))
                {
                    remove = a;
                }
                GUILayout.EndHorizontal();
            }
            if (remove != null)
            {
                if (editing == remove)
                {
                    CloseEditor(false);
                }
                AlarmManager.Remove(remove);
            }
            GUILayout.EndScrollView();
            return scroll;
        }
    }
}
