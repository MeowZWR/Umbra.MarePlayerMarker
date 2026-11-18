using System.Collections.Generic;
using Umbra.Common;

namespace Umbra.MarePlayerMarker.Localization;

public static class LocalizationManager
{
    private static readonly Dictionary<string, Dictionary<string, string>> Translations = new();
    private static string _currentLanguage = "zh";

    static LocalizationManager()
    {
        LoadTranslations();
        SetLanguageFromUmbra();
    }

    public static bool IsChinese => _currentLanguage == "zh";

    private static void SetLanguageFromUmbra()
    {
        try {
            var umbraLang = I18N.GetCurrentLanguage();
            _currentLanguage = umbraLang == "zh" ? "zh" : "en";
        } catch {
            _currentLanguage = "en";
        }
    }

    private static void LoadTranslations()
    {
        var zhTranslations = new Dictionary<string, string> {
            ["AutoClear.Label"]                  = "自动清理",
            ["Anonymize.Label"]                  = "角色匿名",
            ["VfxMarker.Label"]                  = "特效标记",
            ["Status.On"]                        = "开启",
            ["Status.Off"]                       = "关闭",
            ["Status.IconOnly"]                  = "图标",
            ["Status.VfxOnly"]                   = "特效",
            ["Status.Syncing"]                   = "同步中",
            ["NoSyncPlayers"]                    = "暂无同步玩家",
            ["Distance.Meters"]                  = "米",
            ["Distance.NotVisible"]              = "不可见",
            ["MorePlayers"]                      = "还有 {0} 名玩家",
            ["ReachedBottom"]                    = "已到底部",
            ["Time.SecondsAgo"]                  = "{0}秒前",
            ["Time.MinutesAgo"]                  = "{0}分前",
            ["Time.HoursAgo"]                    = "{0}小时前",
            ["Tooltip.Summary"]                  = "当前同步: {0} 人",
            ["Tooltip.History"]                  = "  |  历史记录: {0} 人",
            ["Tooltip.SyncingPrefix"]            = "\n正在同步: ",
            ["Tooltip.MoreSuffix"]               = " 等{0}人",
            ["Tooltip.Hint"]                     = "\n右键打开 Lightless",

            ["Config.HideIfEmpty.Name"]          = "无同步且无记录时隐藏",
            ["Config.HideIfEmpty.Description"]   = "当没有正在通过 Lightless 同步的玩家且历史列表为空时，自动隐藏组件。",
            ["Config.UseUnicodeIcon.Name"]       = "使用星标字符前缀",
            ["Config.UseUnicodeIcon.Description"]= "在工具栏文本前显示字符 \uE044。",
            ["Config.UpdateInterval.Name"]       = "列表刷新间隔(秒)",
            ["Config.UpdateInterval.Description"]= "更新计数与玩家列表的时间间隔（0.1~5.0 秒）。",
            ["Config.AutoClearInvisible.Name"]   = "自动清理离线/断连玩家",
            ["Config.AutoClearInvisible.Description"] = "开启后列表仅展示当前正在同步的玩家；关闭后保留历史同步记录。",
            ["Config.ClearOnZoneChange.Name"]    = "切换地图时清空历史",
            ["Config.ClearOnZoneChange.Description"] = "切换地图时自动清空上一张地图遗留的历史同步玩家记录。",
            ["Config.MaxVisibleRows.Name"]       = "列表单屏最大行数",
            ["Config.MaxVisibleRows.Description"]= "弹出菜单单屏直接展示的玩家行数；超出时显示底部翻页指示并支持鼠标滚轮滚动。",
            ["Config.MaxRecordCount.Name"]       = "最大记录人数上限",
            ["Config.MaxRecordCount.Description"]= "列表最多保存的玩家总数；超出上限后将按淘汰规则自动清理旧条目。",
            ["Config.OverflowRule.Name"]         = "超出上限淘汰规则",
            ["Config.OverflowRule.Description"]  = "当记录人数超过“最大记录人数上限”时的自动清理优先级（正在同步的玩家始终优先保留）。",
            ["Config.OverflowRule.InvisibleFirst"]= "优先清理不可见玩家，其次最早记录",
            ["Config.OverflowRule.OldestFirst"]  = "优先清理最早的历史记录",
            ["Config.OverflowRule.FurthestFirst"]= "优先清理不可见与距离最远的玩家",

            ["Marker.Name"]                      = "Lightless同步玩家标记",
            ["Marker.Description"]               = "显示通过 Lightless 与你同步的玩家的世界标记。",
            ["Marker.Config.EnableWorldIcon.Name"] = "显示世界图标标记",
            ["Marker.Config.EnableWorldIcon.Description"] = "在同步玩家头顶显示 3D 世界图标或文字标记。",
            ["Marker.Config.ShowName.Name"]      = "显示名称",
            ["Marker.Config.ShowName.Description"]= "在世界标记上显示同步玩家的名字。",
            ["Marker.Config.AnonymizeName.Name"] = "角色名称匿名",
            ["Marker.Config.AnonymizeName.Description"] = "仅对 3D 世界标记上的角色名称打码缩写。",
            ["Marker.Config.ShowHomeWorld.Name"] = "显示服务器",
            ["Marker.Config.ShowHomeWorld.Description"] = "在世界标记上显示玩家的原始服务器名称。",
            ["Marker.Config.UseUnicodeIcon.Name"]= "使用字符图标",
            ["Marker.Config.UseUnicodeIcon.Description"] = "在世界标记文本前使用字符 \uE044 替代游戏图标。",
            ["Marker.Config.ShowCompassText.Name"]= "在罗盘上显示文本",
            ["Marker.Config.ShowCompassText.Description"] = "在罗盘上显示标记文本而不仅仅是图标。",
            ["Marker.Config.EnableVfx.Name"]     = "角色视觉特效",
            ["Marker.Config.EnableVfx.Description"]= "在同步玩家身上显示角色视觉特效。",
            ["Marker.Config.VfxId.Name"]         = "角色视觉特效样式",
            ["Marker.Config.VfxId.Description"]  = "选择启用“角色视觉特效”时播放的特效样式。",
            ["Marker.Config.IconId.Name"]        = "同步玩家图标 ID",
            ["Marker.Config.IconId.Description"] = "用于世界标记的图标 ID。设为 0 可禁用图标，输入“/xldata icons”可打开图标浏览器。",
            ["Marker.Config.MarkerHeight.Name"]  = "标记相对高度(米)",
            ["Marker.Config.MarkerHeight.Description"] = "指定世界标记相对于同步玩家位置的高度偏移；设为 0 时放置在目标脚下。",
            ["Marker.Config.FadeDistance.Name"]  = "消失距离",
            ["Marker.Config.FadeDistance.Description"] = "标记开始渐隐的距离。",
            ["Marker.Config.FadeAttenuation.Name"] = "渐隐缓冲距离",
            ["Marker.Config.FadeAttenuation.Description"] = "标记从开始渐隐到完全透明的距离。",
            ["Marker.Config.MaxVisibleDistance.Name"] = "最大可见距离",
            ["Marker.Config.MaxVisibleDistance.Description"] = "标记的最大可见距离，设为 0 表示无限制。",

            ["Vfx.Basic.Light"]                  = "【基础】光",
            ["Vfx.Basic.Levitate"]               = "【基础】悬浮",
            ["Vfx.Basic.Admirer"]                = "【基础】爱慕者",
            ["Vfx.Surround.Mark1"]               = "【环绕】环绕标记1",
            ["Vfx.Surround.Mark2"]               = "【环绕】环绕标记2",
            ["Vfx.Surround.Mark3"]               = "【环绕】环绕标记3",
            ["Vfx.Surround.Large"]               = "【环绕】大型环绕",
            ["Vfx.Surround.RotatingSphere"]      = "【环绕】旋转球",
            ["Vfx.Tsukuyomi.White3"]             = "【月读】白3层",
            ["Vfx.Tsukuyomi.White6"]             = "【月读】白6层",
            ["Vfx.Tsukuyomi.White10"]            = "【月读】白10层",
            ["Vfx.Tsukuyomi.Black3"]             = "【月读】黑3层",
            ["Vfx.Tsukuyomi.Black6"]             = "【月读】黑6层",
            ["Vfx.Tsukuyomi.Black10"]            = "【月读】黑10层",
            ["Vfx.Special.PrismaticCage"]        = "【特殊】棱形牢笼",
            ["Vfx.Special.Hands"]                = "【特殊】地下冒出很多手",
            ["Vfx.Special.BlueAura"]             = "【特殊】蓝色光晕",
            ["Vfx.Special.RedVortex"]            = "【特殊】红色漩涡",
            ["Vfx.Mark.HolyBombardment"]         = "【标记】圣光轰炸"
        };

        var enTranslations = new Dictionary<string, string> {
            ["AutoClear.Label"]                  = "Auto Clear",
            ["Anonymize.Label"]                  = "Anonymize",
            ["VfxMarker.Label"]                  = "Markers",
            ["Status.On"]                        = "On",
            ["Status.Off"]                       = "Off",
            ["Status.IconOnly"]                  = "Icon",
            ["Status.VfxOnly"]                   = "VFX",
            ["Status.Syncing"]                   = "Synced",
            ["NoSyncPlayers"]                    = "No synced players",
            ["Distance.Meters"]                  = "m",
            ["Distance.NotVisible"]              = "Hidden",
            ["MorePlayers"]                      = "{0} more players",
            ["ReachedBottom"]                    = "End of list",
            ["Time.SecondsAgo"]                  = "{0}s ago",
            ["Time.MinutesAgo"]                  = "{0}m ago",
            ["Time.HoursAgo"]                    = "{0}h ago",
            ["Tooltip.Summary"]                  = "Synced: {0}",
            ["Tooltip.History"]                  = "  |  History: {0}",
            ["Tooltip.SyncingPrefix"]            = "\nActive: ",
            ["Tooltip.MoreSuffix"]               = " (+{0})",
            ["Tooltip.Hint"]                     = "\nRight-click to open Lightless",

            ["Config.HideIfEmpty.Name"]          = "Hide when empty",
            ["Config.HideIfEmpty.Description"]   = "Hide the widget when there are no active or historical synced players.",
            ["Config.UseUnicodeIcon.Name"]       = "Use Unicode Star Prefix",
            ["Config.UseUnicodeIcon.Description"]= "Prepend Unicode character \uE044 to toolbar text.",
            ["Config.UpdateInterval.Name"]       = "Update Interval (s)",
            ["Config.UpdateInterval.Description"]= "Refresh interval for counter and player list (0.1~5.0s).",
            ["Config.AutoClearInvisible.Name"]   = "Auto clear unsynced players",
            ["Config.AutoClearInvisible.Description"] = "Only keep actively synced players in the list.",
            ["Config.ClearOnZoneChange.Name"]    = "Clear history on zone change",
            ["Config.ClearOnZoneChange.Description"] = "Clear historical entries automatically when changing zones.",
            ["Config.MaxVisibleRows.Name"]       = "Max visible rows",
            ["Config.MaxVisibleRows.Description"]= "Maximum player rows visible at once before scrolling is enabled.",
            ["Config.MaxRecordCount.Name"]       = "Max recorded players",
            ["Config.MaxRecordCount.Description"]= "Maximum total players retained before evicting older records.",
            ["Config.OverflowRule.Name"]         = "Overflow cleanup rule",
            ["Config.OverflowRule.Description"]  = "Eviction priority when exceeding max recorded players (active synced players are always kept first).",
            ["Config.OverflowRule.InvisibleFirst"]= "Invisible players first, then oldest",
            ["Config.OverflowRule.OldestFirst"]  = "Oldest historical records first",
            ["Config.OverflowRule.FurthestFirst"]= "Invisible and furthest players first",

            ["Marker.Name"]                      = "Lightless Synced Players Marker",
            ["Marker.Description"]               = "Shows world markers for players synced with you through Lightless.",
            ["Marker.Config.EnableWorldIcon.Name"] = "Show World Icon Marker",
            ["Marker.Config.EnableWorldIcon.Description"] = "Display 3D overhead world icon/label markers on synced players.",
            ["Marker.Config.ShowName.Name"]      = "Show Name",
            ["Marker.Config.ShowName.Description"]= "Display the synced player's name on the world marker.",
            ["Marker.Config.AnonymizeName.Name"] = "Anonymize Name",
            ["Marker.Config.AnonymizeName.Description"] = "Abbreviate character names on 3D world markers.",
            ["Marker.Config.ShowHomeWorld.Name"] = "Show Home World",
            ["Marker.Config.ShowHomeWorld.Description"] = "Display the player's home world name on the world marker.",
            ["Marker.Config.UseUnicodeIcon.Name"]= "Use Unicode Icon",
            ["Marker.Config.UseUnicodeIcon.Description"] = "Use character \uE044 instead of a game icon ID.",
            ["Marker.Config.ShowCompassText.Name"]= "Show Text on Compass",
            ["Marker.Config.ShowCompassText.Description"] = "Display marker label on the compass.",
            ["Marker.Config.EnableVfx.Name"]     = "Character VFX",
            ["Marker.Config.EnableVfx.Description"]= "Display visual effects on synced players.",
            ["Marker.Config.VfxId.Name"]         = "Character VFX Style",
            ["Marker.Config.VfxId.Description"]  = "Visual effect played when Character VFX is enabled.",
            ["Marker.Config.IconId.Name"]        = "Synced Players Icon ID",
            ["Marker.Config.IconId.Description"] = "Icon ID for world markers. Set to 0 to disable. Use \"/xldata icons\" to browse.",
            ["Marker.Config.MarkerHeight.Name"]  = "Marker Height (m)",
            ["Marker.Config.MarkerHeight.Description"] = "Vertical offset relative to player position.",
            ["Marker.Config.FadeDistance.Name"]  = "Fade Distance",
            ["Marker.Config.FadeDistance.Description"] = "Distance at which markers begin to fade.",
            ["Marker.Config.FadeAttenuation.Name"] = "Fade Attenuation",
            ["Marker.Config.FadeAttenuation.Description"] = "Distance range over which markers fade out.",
            ["Marker.Config.MaxVisibleDistance.Name"] = "Max Visible Distance",
            ["Marker.Config.MaxVisibleDistance.Description"] = "Maximum visible distance for markers (0 = unlimited).",

            ["Vfx.Basic.Light"]                  = "[Basic] Light",
            ["Vfx.Basic.Levitate"]               = "[Basic] Levitate",
            ["Vfx.Basic.Admirer"]                = "[Basic] Admirer",
            ["Vfx.Surround.Mark1"]               = "[Surround] Mark 1",
            ["Vfx.Surround.Mark2"]               = "[Surround] Mark 2",
            ["Vfx.Surround.Mark3"]               = "[Surround] Mark 3",
            ["Vfx.Surround.Large"]               = "[Surround] Large Ring",
            ["Vfx.Surround.RotatingSphere"]      = "[Surround] Rotating Sphere",
            ["Vfx.Tsukuyomi.White3"]             = "[Tsukuyomi] White 3-Stack",
            ["Vfx.Tsukuyomi.White6"]             = "[Tsukuyomi] White 6-Stack",
            ["Vfx.Tsukuyomi.White10"]            = "[Tsukuyomi] White 10-Stack",
            ["Vfx.Tsukuyomi.Black3"]             = "[Tsukuyomi] Black 3-Stack",
            ["Vfx.Tsukuyomi.Black6"]             = "[Tsukuyomi] Black 6-Stack",
            ["Vfx.Tsukuyomi.Black10"]            = "[Tsukuyomi] Black 10-Stack",
            ["Vfx.Special.PrismaticCage"]        = "[Special] Prismatic Cage",
            ["Vfx.Special.Hands"]                = "[Special] Underground Hands",
            ["Vfx.Special.BlueAura"]             = "[Special] Blue Aura",
            ["Vfx.Special.RedVortex"]            = "[Special] Red Vortex",
            ["Vfx.Mark.HolyBombardment"]         = "[Mark] Holy Bombardment"
        };

        Translations["zh"] = zhTranslations;
        Translations["en"] = enTranslations;
    }

    public static string GetText(string key)
    {
        if (Translations.TryGetValue(_currentLanguage, out var langDict) &&
            langDict.TryGetValue(key, out var translation)) {
            return translation;
        }

        if (Translations.TryGetValue("en", out var enDict) &&
            enDict.TryGetValue(key, out var enTranslation)) {
            return enTranslation;
        }

        return $"[{key}]";
    }

    public static void SetLanguage(string language)
    {
        if (Translations.ContainsKey(language)) {
            _currentLanguage = language;
        }
    }
}
