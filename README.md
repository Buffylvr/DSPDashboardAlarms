# Dashboard Alarms

Alarms for the Dyson Sphere Program **Dashboard**. Pick a production or storage chart, set a rule,
and the mod warns you when it breaks, with a flashing chart border, a banner at the top of the
screen and a sound. The banner and sound work even when the Dashboard is closed.

Example: *"Warn me when Space Warper demand reaches 90% of what my warper factories can make."*

**Shortcut: Left Ctrl + Left Shift + A** opens the list of every alarm. The right Ctrl and Shift keys don't
work for it. It can be changed in the config (`UI.AlarmListHotkey`).

**Works with Route Optimizer.** Neither mod depends on the other, but they are designed to work together.
[Route Optimizer](https://thunderstore.io/c/dyson-sphere-program/p/buffy5490/RouteOptimizer/) (Ctrl+Shift+I)
finds ILS shortages and shorter routes. With both installed:
- Route Optimizer's window gets a **Dashboard alarms** tab;
- the alarm list gets a **Route Optimizer** button;
- Route Optimizer's ILS shortage notice sits under the alarm banner;
- both use the same game-style look.

**中文：** 支持游戏的全部语言（跟随游戏语言自动切换，缺省为英文），见下方 [中文说明](#中文说明)。中文由 AI 语言模型生成，作者不懂中文。快捷键：**左 Ctrl + 左 Shift + A** 打开警报列表（右侧的 Ctrl 和 Shift 无效）。

**The alarm banner** lists every alarm with its current value. It shows even when the Dashboard is
closed.

![Alarm banner with two alarms](https://raw.githubusercontent.com/Buffylvr/DSPDashboardAlarms/main/docs/screenshots/banner.png)

**Add an alarm** from any production or storage chart's menu, then set it up in the alarm window.

![Add alarm... in a Dashboard chart's menu](https://raw.githubusercontent.com/Buffylvr/DSPDashboardAlarms/main/docs/screenshots/chart-menu.png)

![The alarm editor](https://raw.githubusercontent.com/Buffylvr/DSPDashboardAlarms/main/docs/screenshots/editor.png)

## Features

- **Watch** production, consumption, net, **max production** or **use % of max** on item production
  charts, and total stock on item storage charts.
- **Trigger** when the value is above or below a number, or when it drops a set % below its recent
  average.
- **Hold time** so short dips don't set it off.
- **Alerts:** a flashing chart border, a banner listing every alarm, and one or more of the game's own
  sounds. They play even with the game's sound turned off, if you want that.
- **Snooze** silences an alarm for a set time. There's no permanent mute, so an alarm can't be
  silenced and forgotten.
- **Saved** with each save file.
- **Styled** to match the game's UI.
- **Every language the game offers** (English, Simplified Chinese, French, German, Japanese, Korean, Spanish,
  Russian), following the game's language, with English as the fallback. Everything but English was written by an
  AI language model, best effort (a small note at the foot of the window says so); corrections are very welcome.

## Install

Install from [Thunderstore](https://thunderstore.io/c/dyson-sphere-program/p/buffy5490/DashboardAlarms/) with **r2modman** (or the Thunderstore app). BepInEx and DSPModSave are installed with it
automatically.

To install by hand, copy `DashboardAlarms.dll` to `BepInEx/plugins/DashboardAlarms/`. You also need
BepInEx 5 and [DSPModSave](https://thunderstore.io/c/dyson-sphere-program/p/CommonAPI/DSPModSave/).

## Using it

1. Open the Dashboard and add an item production or item storage chart the normal way.
2. Open the chart's menu and choose **Add alarm...** at the bottom.
3. Pick what to watch, the trigger, the threshold, the hold time and the sounds, then press **Create**.
4. To change or delete it later, choose **Edit alarm...** from the same menu.

**Ctrl+Shift+A** opens a list of every alarm. From the list you can turn alarms on or off, edit them
or delete them. If Route Optimizer is installed, the list also has a **Route Optimizer** button.

Each alarm covers the same area as its chart. Set the chart to the whole cluster to watch every
planet.

## What you can watch

| Chart | Watch |
|---|---|
| Item production | **Production/min**, **Consumption/min**, **Net/min** (production − consumption), **Max production/min**, **Use % of max** |
| Item storage | **Stock**: total items in every storage category the chart shows |

- **Rates** use the chart's own time setting (1 minute, 10 minutes, 1 hour, ...), so the alarm sees the
  same number the chart shows. A chart set to "total" uses 1 minute.
- **Max production** is the game's reference rate: the most that every powered machine making the item
  can output per minute, counting proliferator. It's the "reference speed" in the game's statistics
  tooltips. It stays steady when output is held back by full belts or low demand.
- **Use % of max** is consumption ÷ max production, so it shows how close demand is to what your
  factories can make. For example, Space Warper, Use % of max, Above 90.

## Triggers

- **Below**: fires when the value is under a number, for example white science production < 300k/min.
- **Above**: fires when the value is over a number, for example hydrogen stock > 5M.
- **% drop from average**: fires when the value falls a set % below its own recent average. While a
  drop is happening the average stays frozen, so a long drop keeps alarming. **Reset average**
  accepts the new level as normal.

Every alarm has a **hold time**: the rule has to stay broken for that many seconds before the alarm
fires. Number fields accept `300000`, `300,000`, `300k`, `1.5M` and `2G`.

## When an alarm fires

- **Chart border:** flashes red on the Dashboard. It's amber while the hold time is running.
- **Banner:** a red banner at the top of the screen lists every alarm and its current value.
- **Sound:** the sounds you picked play together, and repeat every N seconds if you set a repeat
  interval.

Each banner line has three buttons:

- **Snooze**: silences that alarm for its snooze length and takes it off the banner. When every
  alarm is snoozed, the banner disappears. Snoozed alarms stay in the alarm list with a countdown.
  - If the value recovers during the snooze, the alarm clears.
  - If it's still bad when the snooze ends, the alarm sounds again.
  - **Unsnooze** in the alarm list (Left Ctrl + Left Shift + A) ends the snooze early.
- **Edit**: opens the alarm's settings.
- **Remove...**: deletes the alarm after you confirm. The chart stays on your Dashboard.

**Moving the banner:** drag it by its body to anywhere on screen. The spot is saved and kept from game to game.
Double-click the banner to put it back at the top centre.

**Snooze all** appears when two or more alarms are going off. **List** opens the alarm list.

## Settings

In the game's **Settings > Audio** tab:

- **Dashboard alarms play with sound off** (on by default): alarms play even when the game's master or
  sound effects volume is down or off. Turn it off to have alarms follow the game's volume instead.
- **Dashboard alarm volume** (default 50%), with a **Test** button.

Other options are in `BepInEx/config/buffylvr.dsp.dashboardalarms.cfg`:

| Setting | Default | Meaning |
|---|---|---|
| `General.SampleSeconds` | 2 | How often each alarm checks its chart's value. |
| `General.StockRefreshSeconds` | 30 | How often stock alarms recount storage and max-production alarms recount machines (both spread over frames, no game recount). Minimum 5. |
| `Debug.VerifyStockCount` | false | Logs the mod's stock count next to the game's own recount (for bug reports; the game's recount stutters on big saves). |
| `Debug.VerifyMax` | false | Logs the mod's max-production count next to the game's own recount (for bug reports; the game's recount stutters on big saves). |
| `Sound.AlarmVolumePercent` | 50 | Alarm volume, the same as the Settings slider. |
| `Sound.PlayWithSoundOff` | true | The same as the Settings checkbox. |
| `UI.Scale` | 1 | Size of the alarm windows and banner. |
| `UI.BannerPosition` | (empty) | Where you dragged the banner. Empty: top centre. |
| `UI.AlarmListHotkey` | Left Ctrl + Left Shift + A | Opens and closes the alarm list. |

## Notes

- Only item production and item storage charts can have alarms for now. Power, Dyson sphere and other
  charts can't yet.
- **Storage counts:** the game only counts storage and machines when something asks. Stock alarms count
  their own items every `StockRefreshSeconds`, spread over frames at a small fixed time per frame, so there
  is no stutter; on very large saves a whole-cluster stock alarm may refresh every couple of minutes.
  Max-production alarms do the same with their own machine count (the same formulas the game uses; only powered
  machines), so they no longer trigger the game's recount either.
- **Deleted charts:** if you delete a chart's stat plan, its alarm is deleted too.
- Tested on game version 0.10.35.29151.

Report bugs and ideas at <https://github.com/Buffylvr/DSPDashboardAlarms/issues>.

## 中文说明

> **注意：本节及游戏内的中文由 AI 语言模型生成，作者不懂中文。** 如有错误或不通顺之处，欢迎在
> <https://github.com/Buffylvr/DSPDashboardAlarms/issues> 提出更正。

游戏语言设为**简体中文**时，警报窗口、图表菜单、设置 > 音频中的选项以及配置文件说明都会显示中文；
其他语言显示英文。如果游戏界面字体没有中文字形，模组会自动改用 Windows 中文字体（微软雅黑等）。

**仪表盘警报**
- 在仪表盘中点击生产或仓储图表的菜单按钮，选择“添加警报……”。
- 可监视：产量、消耗、净产量、最大产能、占最大产能 %、库存。
- 触发条件：高于、低于某个数值，或低于近期平均值一定百分比；可设置持续时间，避免短暂波动触发。
- 警报时：图表边框闪烁、屏幕顶部横幅、游戏自带音效（可在音效关闭时仍播放）。可暂停一段时间，但没有永久静音。
- 暂停后该警报会从横幅中移除；所有警报都暂停时横幅完全消失。已暂停的警报仍在警报列表中显示倒计时，可在列表中取消暂停。
- 横幅可用鼠标拖动到屏幕任意位置，位置会保存并在之后的游戏中保留；双击横幅可恢复到屏幕顶部居中。
- **左 Ctrl + 左 Shift + A** 打开/关闭警报列表（右侧的 Ctrl 和 Shift 无效）。

**与 Route Optimizer（航线优化器）配合使用：** 两个模组互不依赖，但设计为配合使用。Route Optimizer（Ctrl+Shift+I）
用于查找星际物流短缺和更短的航线。同时安装时，航线优化器窗口会多出“仪表盘警报”标签页，警报列表会多出“Route Optimizer”按钮，
星际物流短缺提示显示在警报横幅下方，两者外观一致。

快捷键使用键盘上的物理按键，与输入法无关；可在 `BepInEx/config/buffylvr.dsp.dashboardalarms.cfg` 中修改。

## Building from source

```
dotnet build -c Release
```

The build references DLLs from your game folder and your BepInEx profile, and none of those DLLs
are in this repo. The default paths are the Steam install location and the r2modman `Default`
profile. To use other paths, create a `Directory.Build.user.props` file (it's git-ignored):

```xml
<Project>
  <PropertyGroup>
    <DSPDir>D:\SteamLibrary\steamapps\common\Dyson Sphere Program</DSPDir>
    <BepInExDir>$(APPDATA)\r2modmanPlus-local\DysonSphereProgram\profiles\MyProfile\BepInEx</BepInExDir>
  </PropertyGroup>
</Project>
```

Offline logic tests (no game needed):

```
cd tests/LogicTests && dotnet build -c Release && bin/Release/net472/DashboardAlarms.LogicTests.exe
```

`package.ps1` builds the Thunderstore zip into `dist/`.

## License

MIT
