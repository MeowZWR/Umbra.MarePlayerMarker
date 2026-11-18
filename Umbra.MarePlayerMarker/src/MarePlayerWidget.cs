using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Plugin.Services;
using Umbra.Common;
using Umbra.Game;
using Umbra.Widgets;
using Umbra.MarePlayerMarker.Localization;
using Una.Drawing;

namespace Umbra.MarePlayerMarker;

internal sealed class MenuButtonManager
{
    private readonly record struct ButtonEntry(MenuPopup.Button Button, Node? IconNode);

    private readonly Dictionary<MenuPopup.Group, Dictionary<string, ButtonEntry>> _menuItems = [];
    private readonly List<string> _removeBuffer = [];

    public (MenuPopup.Button Button, Node? IconNode) GetOrCreateButton(
        MenuPopup.Group group,
        string          buttonId,
        string          label,
        Action          onClick,
        int             sortIndex       = 0,
        float           nameMinWidth    = 0f,
        float           altTextMinWidth = 0f
    )
    {
        if (!_menuItems.TryGetValue(group, out var items)) {
            items = [];
            _menuItems[group] = items;
        }

        if (!items.TryGetValue(buttonId, out var entry)) {
            var button = new MenuPopup.Button(label) {
                OnClick   = onClick,
                SortIndex = sortIndex
            };

            if (nameMinWidth > 0f) {
                var textNode = button.Node.QuerySelector(".text");
                if (textNode != null) {
                    textNode.Style.Size = new Size(nameMinWidth, 0f);
                }
            }

            if (altTextMinWidth > 0f) {
                var altNode = button.Node.QuerySelector(".alt-text");
                if (altNode != null) {
                    altNode.Style.TextAlign = Anchor.MiddleRight;
                    altNode.Style.Size      = new Size(altTextMinWidth, 0f);
                    altNode.Style.Padding   = new EdgeSize(0f, 0f, 0f, 16f);
                }
            }

            entry = new ButtonEntry(button, button.Node.QuerySelector(".icon"));
            items[buttonId] = entry;
            group.Add(button);
        } else {
            entry.Button.OnClick   = onClick;
            entry.Button.SortIndex = sortIndex;
        }

        return (entry.Button, entry.IconNode);
    }

    public static void UpdateButton(
        MenuPopup.Button button,
        string           label,
        bool             isDisabled   = false,
        string?          altText      = null,
        bool             closeOnClick = false,
        Color?           iconColor    = null,
        Color?           textColor    = null,
        Color?           altTextColor = null
    )
    {
        button.Label             = label;
        button.IsDisabled        = isDisabled;
        button.AltText           = altText;
        button.ClosePopupOnClick = closeOnClick;
        button.IconColor         = iconColor;
        button.TextColor         = textColor;
        button.AltTextColor      = altTextColor;
    }

    public void CleanupUnusedButtons(MenuPopup.Group group, HashSet<string> usedIds)
    {
        if (!_menuItems.TryGetValue(group, out var items) || items.Count == 0) return;

        _removeBuffer.Clear();
        foreach (var id in items.Keys) {
            if (!usedIds.Contains(id)) {
                _removeBuffer.Add(id);
            }
        }

        foreach (var id in _removeBuffer) {
            if (items.Remove(id, out var entry)) {
                group.Remove(entry.Button);
            }
        }
    }
}

internal sealed record QuickSettingItem(
    string                              Id,
    string                              Label,
    FontAwesomeIcon                     Icon,
    int                                 SortIndex,
    Action                              OnClick,
    Func<(string Status, bool IsOn)>    GetState
);

internal sealed class CachedPlayerInfo
{
    public ulong    GameObjectId     { get; set; }
    public string   Name             { get; set; } = string.Empty;
    public byte     ClassJobId       { get; set; }
    public bool     IsSynced         { get; set; }
    public bool     IsLocallyVisible { get; set; }
    public bool     IsTargetable     { get; set; }
    public float    Distance         { get; set; } = -1f;
    public DateTime LastSyncedAt     { get; set; }
}

[ToolbarWidget("Umbra_MarePlayerWidget", "Lightless同步玩家组件", "提供一个清单显示通过Lightless与你同步的玩家。")]
public class MarePlayerWidget(
    WidgetInfo                  info,
    string?                     guid         = null,
    Dictionary<string, object>? configValues = null
) : StandardToolbarWidget(info, guid, configValues)
{
    private const uint  JobFramedIconBase    = 62100u;
    private const float SixHanziNameMinWidth = 80f;
    private const float PlayerAltMinWidth    = 96f;
    private const float GroupMinWidth        = 238f;

    public override MenuPopup Popup { get; } = new();
    protected override StandardWidgetFeatures Features => StandardWidgetFeatures.Text;

    private static readonly Color ColorSafeMuted = new(165, 172, 182, 255);
    private static readonly Color ColorWarnAmber = new(255, 212, 96, 255);
    private static readonly Color ColorToggleOn  = new(110, 225, 145, 255);

    private readonly MenuButtonManager   _buttonManager = new();
    private readonly MenuPopup.Group     _settingsGroup = new("") { SortIndex = 0 };
    private readonly MenuPopup.Separator _separator     = new()   { SortIndex = 1 };
    private readonly MenuPopup.Group     _playerGroup   = new("") { SortIndex = 2 };

    private readonly IChatSender          _chatSender    = Framework.Service<IChatSender>();
    private readonly MarePlayerRepository _repository    = Framework.Service<MarePlayerRepository>();
    private readonly MarePlayerMarker     _marker        = Framework.Service<MarePlayerMarker>();
    private readonly ITargetManager       _targetManager = Framework.Service<ITargetManager>();

    private DateTime _lastUpdateTime = DateTime.MinValue;
    private readonly Dictionary<ulong, CachedPlayerInfo> _cachedPlayers = [];
    private readonly HashSet<ulong> _activeIdsBuffer = [];
    private readonly List<ulong> _removeKeysBuffer = [];
    private readonly List<CachedPlayerInfo> _sortedPlayers = [];
    private readonly HashSet<string> _playerUsedIds = [];
    private readonly HashSet<string> _settingsUsedIds = [];
    private readonly StringBuilder _tooltipBuilder = new();

    private QuickSettingItem[] _quickSettings = null!;

    private uint _lastZoneId;
    private string? _lastAppliedToolbarText;
    private string? _lastAppliedTooltip;
    private string _cachedTooltip = string.Empty;
    private int _lastSettingsSignature = -1;
    private bool _iconCleared;
    private bool _menuDirty = true;
    private bool _scrollDirty;

    private int _syncedCount;
    private int _totalCount;
    private int _scrollOffset;
    private int _pendingWheelSteps;

    protected override void OnLoad()
    {
        _quickSettings = [
            new("auto_clear_btn", LocalizationManager.GetText("AutoClear.Label"), FontAwesomeIcon.Broom, 0,
                () => SetConfigValue("AutoClearInvisible", !GetConfigValue<bool>("AutoClearInvisible")),
                () => {
                    bool on = GetConfigValue<bool>("AutoClearInvisible");
                    return (LocalizationManager.GetText(on ? "Status.On" : "Status.Off"), on);
                }),
            new("anonymize_btn", LocalizationManager.GetText("Anonymize.Label"), FontAwesomeIcon.EyeSlash, 1,
                () => _marker.SetConfigValue("AnonymizeName", !_marker.GetConfigValue<bool>("AnonymizeName")),
                () => {
                    bool on = _marker.GetConfigValue<bool>("AnonymizeName");
                    return (LocalizationManager.GetText(on ? "Status.On" : "Status.Off"), on);
                }),
            new("vfx_btn", LocalizationManager.GetText("VfxMarker.Label"), FontAwesomeIcon.Magic, 2,
                CycleMarkerVisualState,
                GetMarkerVisualState)
        ];

        _separator.Node.Style.Size = new Size(GroupMinWidth, 1f);

        Popup.Add(_settingsGroup);
        Popup.Add(_separator);
        Popup.Add(_playerGroup);

        _playerGroup.Node.BeforeDraw += OnPopupBeforeDraw;
        Node.OnRightClick += OnToolbarRightClick;

        _lastZoneId = _repository.CurrentZoneId;
        _menuDirty = true;
    }

    protected override void OnUnload()
    {
        _playerGroup.Node.BeforeDraw -= OnPopupBeforeDraw;
        Node.OnRightClick -= OnToolbarRightClick;
    }

    private void OnToolbarRightClick(Node n)
    {
        n.CancelEvent = true;
        Popup.Close();
        _chatSender.Send("/lightless");
    }

    private void CycleMarkerVisualState()
    {
        if (!_marker.GetConfigValue<bool>("Enabled")) {
            _marker.SetConfigValue("Enabled", true);
            _marker.SetConfigValue("EnableWorldIcon", false);
            _marker.SetConfigValue("EnableVfx", true);
            return;
        }

        bool icon = _marker.GetConfigValue<bool>("EnableWorldIcon");
        bool vfx  = _marker.GetConfigValue<bool>("EnableVfx");

        var (nextIcon, nextVfx) = (icon, vfx) switch {
            (true, true)   => (true, false),
            (true, false)  => (false, true),
            (false, true)  => (false, false),
            (false, false) => (true, true)
        };

        _marker.SetConfigValue("EnableWorldIcon", nextIcon);
        _marker.SetConfigValue("EnableVfx", nextVfx);
    }

    private (string Status, bool IsOn) GetMarkerVisualState()
    {
        if (!_marker.GetConfigValue<bool>("Enabled")) {
            return (LocalizationManager.GetText("Status.Off"), false);
        }

        bool icon = _marker.GetConfigValue<bool>("EnableWorldIcon");
        bool vfx  = _marker.GetConfigValue<bool>("EnableVfx");

        return (icon, vfx) switch {
            (true, true)   => (LocalizationManager.GetText("Status.On"), true),
            (true, false)  => (LocalizationManager.GetText("Status.IconOnly"), true),
            (false, true)  => (LocalizationManager.GetText("Status.VfxOnly"), true),
            (false, false) => (LocalizationManager.GetText("Status.Off"), false)
        };
    }

    protected override void OnDraw()
    {
        if (!_iconCleared) {
            ClearIcon();
            _iconCleared = true;
        }

        uint currentZoneId = _repository.CurrentZoneId;
        if (currentZoneId != 0 && _lastZoneId != 0 && currentZoneId != _lastZoneId) {
            if (GetConfigValue<bool>("ClearOnZoneChange") && _cachedPlayers.Count > 0) {
                _cachedPlayers.Clear();
                _sortedPlayers.Clear();
                _syncedCount = 0;
                _totalCount = 0;
                _scrollOffset = 0;
                _menuDirty = true;
            }
        }
        if (currentZoneId != 0) {
            _lastZoneId = currentZoneId;
        }

        int settingsSig = ComputeSettingsSignature();
        if (settingsSig != _lastSettingsSignature) {
            _lastSettingsSignature = settingsSig;
            _menuDirty = true;
        }

        if (UpdatePlayerCache()) {
            _menuDirty = true;
        }

        HandleMouseWheelScroll();

        IsVisible = !(_syncedCount == 0 && _totalCount == 0 && GetConfigValue<bool>("HideIfEmpty"));
        if (!IsVisible) return;

        bool autoClear = GetConfigValue<bool>("AutoClearInvisible");
        bool useUnicode = GetConfigValue<bool>("UseUnicodeIcon");
        string countPart = autoClear ? $"{_syncedCount}" : $"{_syncedCount}/{_totalCount}";
        SetToolbarTextIfChanged(useUnicode ? $"\uE044 {countPart}" : countPart);

        if (_menuDirty) {
            UpdateSettingsButtons();
            RebuildSortedPlayersAndTooltip(autoClear);
            RenderVisiblePlayerRows();
            _menuDirty = false;
            _scrollDirty = false;
        } else if (_scrollDirty) {
            RenderVisiblePlayerRows();
            _scrollDirty = false;
        }

        SetTooltipIfChanged(Popup.IsOpen ? string.Empty : _cachedTooltip);
    }

    private void OnPopupBeforeDraw(Node _)
    {
        if (!Popup.IsOpen) return;

        float wheel = ImGui.GetIO().MouseWheel;
        if (MathF.Abs(wheel) < 0.01f) return;

        var mousePos = ImGui.GetMousePos();
        var r1 = _settingsGroup.Node.Bounds.MarginRect;
        var r2 = _playerGroup.Node.Bounds.MarginRect;

        float minX = MathF.Min(r1.X1, r2.X1) - 6f;
        float maxX = MathF.Max(r1.X2, r2.X2) + 6f;
        float minY = MathF.Min(r1.Y1, r2.Y1) - 6f;
        float maxY = MathF.Max(r1.Y2, r2.Y2) + 6f;

        if (mousePos.X < minX || mousePos.X > maxX || mousePos.Y < minY || mousePos.Y > maxY) {
            return;
        }

        _pendingWheelSteps += wheel < 0f ? 2 : -2;
    }

    private void HandleMouseWheelScroll()
    {
        if (!Popup.IsOpen) {
            _pendingWheelSteps = 0;
            if (_scrollOffset != 0) {
                _scrollOffset = 0;
                _scrollDirty = true;
            }
            return;
        }

        int maxVisibleRows = Math.Clamp(GetConfigValue<int>("MaxVisibleRows"), 4, 25);
        if (_sortedPlayers.Count <= maxVisibleRows) {
            _pendingWheelSteps = 0;
            if (_scrollOffset != 0) {
                _scrollOffset = 0;
                _scrollDirty = true;
            }
            return;
        }

        if (_pendingWheelSteps == 0) return;

        int step = _pendingWheelSteps;
        _pendingWheelSteps = 0;

        int maxOffset = Math.Max(0, _sortedPlayers.Count - maxVisibleRows);
        int nextOffset = Math.Clamp(_scrollOffset + step, 0, maxOffset);
        if (nextOffset != _scrollOffset) {
            _scrollOffset = nextOffset;
            _scrollDirty = true;
        }
    }

    private bool UpdatePlayerCache()
    {
        var now = DateTime.Now;
        float interval = Math.Clamp(GetConfigValue<float>("UpdateIntervalSeconds"), 0.1f, 5.0f);
        if ((now - _lastUpdateTime).TotalSeconds < interval && !_menuDirty) {
            return false;
        }

        _lastUpdateTime = now;

        bool autoClear = GetConfigValue<bool>("AutoClearInvisible");
        var currentSynced = _repository.GetSyncedPlayers();
        _activeIdsBuffer.Clear();

        foreach (var snap in currentSynced) {
            _activeIdsBuffer.Add(snap.GameObjectId);

            if (!_cachedPlayers.TryGetValue(snap.GameObjectId, out var info)) {
                info = new CachedPlayerInfo { GameObjectId = snap.GameObjectId };
                _cachedPlayers[snap.GameObjectId] = info;
            }

            if (!string.IsNullOrEmpty(snap.Name)) info.Name = snap.Name;
            if (snap.ClassJobId > 0) info.ClassJobId = snap.ClassJobId;
            info.IsSynced         = true;
            info.IsLocallyVisible = true;
            info.IsTargetable     = snap.IsTargetable;
            info.Distance         = snap.Distance;
            info.LastSyncedAt     = now;
        }

        _removeKeysBuffer.Clear();
        if (autoClear) {
            foreach (var id in _cachedPlayers.Keys) {
                if (!_activeIdsBuffer.Contains(id)) {
                    _removeKeysBuffer.Add(id);
                }
            }
        } else {
            foreach (var (id, info) in _cachedPlayers) {
                if (_activeIdsBuffer.Contains(id)) continue;

                info.IsSynced = false;
                if (_repository.TryGetVisiblePlayer(id, out var visibleSnap)) {
                    if (!string.IsNullOrEmpty(visibleSnap.Name)) info.Name = visibleSnap.Name;
                    if (visibleSnap.ClassJobId > 0) info.ClassJobId = visibleSnap.ClassJobId;
                    info.IsLocallyVisible = true;
                    info.IsTargetable     = visibleSnap.IsTargetable;
                    info.Distance         = visibleSnap.Distance;
                } else {
                    info.IsLocallyVisible = false;
                    info.IsTargetable     = false;
                    info.Distance         = -1f;
                }
            }
        }

        foreach (var id in _removeKeysBuffer) {
            _cachedPlayers.Remove(id);
        }

        EnforceMaxRecordLimit();

        int synced = 0;
        foreach (var p in _cachedPlayers.Values) {
            if (p.IsSynced) synced++;
        }

        _syncedCount = synced;
        _totalCount = _cachedPlayers.Count;
        return true;
    }

    private void EnforceMaxRecordLimit()
    {
        int maxRecords = Math.Clamp(GetConfigValue<int>("MaxRecordCount"), 10, 200);
        if (_cachedPlayers.Count <= maxRecords) return;

        int excess = _cachedPlayers.Count - maxRecords;
        string rule = GetConfigValue<string>("OverflowCleanupRule");

        IEnumerable<CachedPlayerInfo> candidates = rule switch {
            "InvisibleFirst" => _cachedPlayers.Values
                .OrderBy(static p => p.IsSynced ? 1 : 0)
                .ThenBy(static p => p.IsLocallyVisible ? 1 : 0)
                .ThenBy(static p => p.LastSyncedAt),
            "FurthestFirst" => _cachedPlayers.Values
                .OrderBy(static p => p.IsSynced ? 1 : 0)
                .ThenBy(static p => p.IsLocallyVisible ? 1 : 0)
                .ThenByDescending(static p => p.Distance)
                .ThenBy(static p => p.LastSyncedAt),
            _ => _cachedPlayers.Values
                .OrderBy(static p => p.IsSynced ? 1 : 0)
                .ThenBy(static p => p.LastSyncedAt)
                .ThenByDescending(static p => p.Distance)
        };

        _removeKeysBuffer.Clear();
        foreach (var p in candidates.Take(excess)) {
            _removeKeysBuffer.Add(p.GameObjectId);
        }
        foreach (var id in _removeKeysBuffer) {
            _cachedPlayers.Remove(id);
        }
    }

    private static int ComparePlayerInfo(CachedPlayerInfo a, CachedPlayerInfo b)
    {
        if (a.IsSynced != b.IsSynced) {
            return b.IsSynced.CompareTo(a.IsSynced);
        }

        return a.IsSynced
            ? a.Distance.CompareTo(b.Distance)
            : b.LastSyncedAt.CompareTo(a.LastSyncedAt);
    }

    private void RebuildSortedPlayersAndTooltip(bool autoClear)
    {
        _sortedPlayers.Clear();
        foreach (var p in _cachedPlayers.Values) {
            if (!autoClear || p.IsSynced) {
                _sortedPlayers.Add(p);
            }
        }
        _sortedPlayers.Sort(ComparePlayerInfo);

        _tooltipBuilder.Clear();
        _tooltipBuilder.AppendFormat(LocalizationManager.GetText("Tooltip.Summary"), _syncedCount);
        if (!autoClear) {
            _tooltipBuilder.AppendFormat(LocalizationManager.GetText("Tooltip.History"), Math.Max(0, _totalCount - _syncedCount));
        }

        int shown = 0;
        string separator = LocalizationManager.IsChinese ? "、" : ", ";
        foreach (var p in _sortedPlayers) {
            if (!p.IsSynced) break;
            _tooltipBuilder.Append(shown == 0 ? LocalizationManager.GetText("Tooltip.SyncingPrefix") : separator);
            _tooltipBuilder.Append($"{p.Name}({p.Distance:N0}m)");
            if (++shown >= 4) break;
        }
        if (_syncedCount > shown && shown > 0) {
            _tooltipBuilder.AppendFormat(LocalizationManager.GetText("Tooltip.MoreSuffix"), _syncedCount);
        }

        _tooltipBuilder.Append(LocalizationManager.GetText("Tooltip.Hint"));
        _cachedTooltip = _tooltipBuilder.ToString();
    }

    private void RenderVisiblePlayerRows()
    {
        if (_sortedPlayers.Count == 0) {
            _scrollOffset = 0;
            ShowEmptyRow();
            return;
        }

        var now = DateTime.Now;
        int maxVisibleRows = Math.Clamp(GetConfigValue<int>("MaxVisibleRows"), 4, 25);
        int maxOffset = Math.Max(0, _sortedPlayers.Count - maxVisibleRows);
        _scrollOffset = Math.Clamp(_scrollOffset, 0, maxOffset);

        int visibleCount = Math.Min(maxVisibleRows, _sortedPlayers.Count - _scrollOffset);
        bool hasOverflow = _sortedPlayers.Count > maxVisibleRows;

        string unit = LocalizationManager.GetText("Distance.Meters");
        string syncingText = LocalizationManager.GetText("Status.Syncing");
        string notVisibleText = LocalizationManager.GetText("Distance.NotVisible");

        _playerUsedIds.Clear();

        for (int i = 0; i < visibleCount; i++) {
            var info = _sortedPlayers[_scrollOffset + i];
            ulong targetId = info.GameObjectId;
            string slotId = $"slot_{i}";

            string altText;
            Color? textCol;
            Color altCol;

            if (info.IsSynced) {
                altText = info.Distance >= 0 ? $"{info.Distance:N0}{unit} · {syncingText}" : syncingText;
                textCol = null;
                altCol  = ColorToggleOn;
            } else {
                string agoText = FormatRelativeTime(now - info.LastSyncedAt);
                altText = info.IsLocallyVisible && info.Distance >= 0
                    ? $"{info.Distance:N0}{unit} · {agoText}"
                    : $"{notVisibleText} · {agoText}";
                textCol = ColorSafeMuted;
                altCol  = ColorSafeMuted;
            }

            var (btn, iconNode) = _buttonManager.GetOrCreateButton(
                _playerGroup,
                slotId,
                info.Name,
                () => _repository.TryTargetObject(targetId, _targetManager),
                i,
                SixHanziNameMinWidth,
                PlayerAltMinWidth
            );

            MenuButtonManager.UpdateButton(
                btn,
                info.Name,
                isDisabled: !info.IsTargetable,
                altText: altText,
                closeOnClick: true,
                iconColor: info.ClassJobId > 0 ? null : ColorSafeMuted,
                textColor: textCol,
                altTextColor: altCol
            );

            btn.Icon = info.ClassJobId > 0
                ? JobFramedIconBase + info.ClassJobId
                : (info.IsLocallyVisible ? FontAwesomeIcon.User : FontAwesomeIcon.UserSlash);

            if (iconNode != null) {
                iconNode.Style.ImageGrayscale = !info.IsSynced;
                iconNode.Style.Opacity        = info.IsSynced ? 1f : (info.IsLocallyVisible ? 0.65f : 0.4f);
            }

            _playerUsedIds.Add(slotId);
        }

        if (hasOverflow) {
            const string moreId = "more_indicator";
            int remainingBelow = _sortedPlayers.Count - (_scrollOffset + visibleCount);
            string moreLabel = remainingBelow > 0
                ? string.Format(LocalizationManager.GetText("MorePlayers"), remainingBelow)
                : LocalizationManager.GetText("ReachedBottom");
            string rangeText = $"{_scrollOffset + 1}-{_scrollOffset + visibleCount} / {_sortedPlayers.Count}";

            var (moreBtn, _) = _buttonManager.GetOrCreateButton(
                _playerGroup,
                moreId,
                moreLabel,
                () => {
                    _scrollOffset = remainingBelow > 0
                        ? Math.Min(_scrollOffset + maxVisibleRows, maxOffset)
                        : 0;
                    _scrollDirty = true;
                },
                maxVisibleRows + 1,
                SixHanziNameMinWidth,
                PlayerAltMinWidth
            );

            MenuButtonManager.UpdateButton(
                moreBtn,
                moreLabel,
                isDisabled: false,
                altText: rangeText,
                closeOnClick: false,
                iconColor: remainingBelow > 0 ? ColorWarnAmber : ColorSafeMuted,
                textColor: ColorSafeMuted,
                altTextColor: ColorSafeMuted
            );
            moreBtn.Icon = remainingBelow > 0 ? FontAwesomeIcon.AngleDoubleDown : FontAwesomeIcon.AngleDoubleUp;

            _playerUsedIds.Add(moreId);
        }

        _buttonManager.CleanupUnusedButtons(_playerGroup, _playerUsedIds);
    }

    private void ShowEmptyRow()
    {
        const string emptyId = "empty_tip";
        string emptyText = LocalizationManager.GetText("NoSyncPlayers");

        _playerUsedIds.Clear();
        _playerUsedIds.Add(emptyId);

        var (btn, _) = _buttonManager.GetOrCreateButton(_playerGroup, emptyId, emptyText, static () => { }, 0);
        MenuButtonManager.UpdateButton(btn, emptyText, isDisabled: true, iconColor: ColorSafeMuted, textColor: ColorSafeMuted);
        btn.Icon = FontAwesomeIcon.UserSlash;
        _buttonManager.CleanupUnusedButtons(_playerGroup, _playerUsedIds);
    }

    private void UpdateSettingsButtons()
    {
        _settingsUsedIds.Clear();

        foreach (var item in _quickSettings) {
            var (statusText, isOn) = item.GetState();

            var (button, _) = _buttonManager.GetOrCreateButton(
                _settingsGroup,
                item.Id,
                item.Label,
                () => {
                    item.OnClick();
                    _menuDirty = true;
                },
                item.SortIndex
            );

            Color stateColor = isOn ? ColorToggleOn : ColorSafeMuted;

            MenuButtonManager.UpdateButton(
                button,
                item.Label,
                isDisabled: false,
                altText: statusText,
                closeOnClick: false,
                iconColor: stateColor,
                altTextColor: stateColor
            );
            button.Icon = item.Icon;
            _settingsUsedIds.Add(item.Id);
        }

        _buttonManager.CleanupUnusedButtons(_settingsGroup, _settingsUsedIds);
    }

    private void SetToolbarTextIfChanged(string text)
    {
        if (_lastAppliedToolbarText == text) return;
        _lastAppliedToolbarText = text;
        SetText(text);
    }

    private void SetTooltipIfChanged(string tooltip)
    {
        if (_lastAppliedTooltip == tooltip) return;
        _lastAppliedTooltip = tooltip;
        SetTooltip(tooltip);
    }

    private int ComputeSettingsSignature()
    {
        return HashCode.Combine(
            GetConfigValue<bool>("AutoClearInvisible"),
            GetConfigValue<bool>("UseUnicodeIcon"),
            _marker.GetConfigValue<bool>("AnonymizeName"),
            _marker.GetConfigValue<bool>("Enabled"),
            _marker.GetConfigValue<bool>("EnableWorldIcon"),
            _marker.GetConfigValue<bool>("EnableVfx"),
            GetConfigValue<int>("MaxVisibleRows")
        );
    }

    private static string FormatRelativeTime(TimeSpan elapsed)
    {
        int sec = Math.Max(1, (int)elapsed.TotalSeconds);
        if (sec < 60) return string.Format(LocalizationManager.GetText("Time.SecondsAgo"), sec);
        int min = (int)elapsed.TotalMinutes;
        if (min < 60) return string.Format(LocalizationManager.GetText("Time.MinutesAgo"), min);
        return string.Format(LocalizationManager.GetText("Time.HoursAgo"), (int)elapsed.TotalHours);
    }

    protected override IEnumerable<IWidgetConfigVariable> GetConfigVariables()
    {
        return [
            ..base.GetConfigVariables(),
            new BooleanWidgetConfigVariable(
                "HideIfEmpty",
                LocalizationManager.GetText("Config.HideIfEmpty.Name"),
                LocalizationManager.GetText("Config.HideIfEmpty.Description"),
                false
            ),
            new BooleanWidgetConfigVariable(
                "UseUnicodeIcon",
                LocalizationManager.GetText("Config.UseUnicodeIcon.Name"),
                LocalizationManager.GetText("Config.UseUnicodeIcon.Description"),
                true
            ),
            new BooleanWidgetConfigVariable(
                "AutoClearInvisible",
                LocalizationManager.GetText("Config.AutoClearInvisible.Name"),
                LocalizationManager.GetText("Config.AutoClearInvisible.Description"),
                false
            ),
            new BooleanWidgetConfigVariable(
                "ClearOnZoneChange",
                LocalizationManager.GetText("Config.ClearOnZoneChange.Name"),
                LocalizationManager.GetText("Config.ClearOnZoneChange.Description"),
                false
            ),
            new FloatWidgetConfigVariable(
                "UpdateIntervalSeconds",
                LocalizationManager.GetText("Config.UpdateInterval.Name"),
                LocalizationManager.GetText("Config.UpdateInterval.Description"),
                0.5f,
                0.1f,
                5.0f
            ),
            new IntegerWidgetConfigVariable(
                "MaxVisibleRows",
                LocalizationManager.GetText("Config.MaxVisibleRows.Name"),
                LocalizationManager.GetText("Config.MaxVisibleRows.Description"),
                10,
                4,
                25
            ),
            new IntegerWidgetConfigVariable(
                "MaxRecordCount",
                LocalizationManager.GetText("Config.MaxRecordCount.Name"),
                LocalizationManager.GetText("Config.MaxRecordCount.Description"),
                50,
                10,
                200
            ),
            new SelectWidgetConfigVariable(
                "OverflowCleanupRule",
                LocalizationManager.GetText("Config.OverflowRule.Name"),
                LocalizationManager.GetText("Config.OverflowRule.Description"),
                "InvisibleFirst",
                new() {
                    { "InvisibleFirst", LocalizationManager.GetText("Config.OverflowRule.InvisibleFirst") },
                    { "OldestFirst",    LocalizationManager.GetText("Config.OverflowRule.OldestFirst") },
                    { "FurthestFirst",  LocalizationManager.GetText("Config.OverflowRule.FurthestFirst") }
                }
            ),
        ];
    }
}
