using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Plugin.Services;
using Umbra.Common;
using Umbra.Game;
using Umbra.Markers;
using Umbra.Markers.System;
using Umbra.MarePlayerMarker.Localization;

namespace Umbra.MarePlayerMarker;

[Service]
internal sealed class MarePlayerMarker(
    MarePlayerRepository repository,
    MarePlayerRenderer   renderer,
    IPlayer              player,
    IZoneManager         zoneManager
) : WorldMarkerFactory
{
    public const string DefaultVfxId = "vfx/common/eff/m0487_w3_mark0h.avfx";

    private readonly Dictionary<string, string> _anonymizedNames = [];
    private readonly Dictionary<ulong, Vector3> _markerPositions = [];
    private readonly List<string> _usedMarkerIds = [];
    private bool _hasActiveMarkers;
    private bool _isInitialized;

    public override string Id          => "Umbra_MarePlayerMarker";
    public override string Name        => LocalizationManager.GetText("Marker.Name");
    public override string Description => LocalizationManager.GetText("Marker.Description");

    private string AnonymizeName(string name)
    {
        if (string.IsNullOrEmpty(name)) return name;
        if (_anonymizedNames.TryGetValue(name, out var cached)) return cached;

        string result;
        if (name.Contains(' ')) {
            var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++) {
                parts[i] = parts[i].Length > 0 ? $"{parts[i][0]}." : "";
            }
            result = string.Join(" ", parts);
        } else {
            result = name.Length > 0 ? $"{name[0]}." : name;
        }

        if (_anonymizedNames.Count > 256) {
            _anonymizedNames.Clear();
        }
        _anonymizedNames[name] = result;
        return result;
    }

    private static Dictionary<string, string> BuildVfxOptions() => new() {
        { DefaultVfxId,                              LocalizationManager.GetText("Vfx.Tsukuyomi.White3") },
        { "vfx/common/eff/m0487_w6_mark0h.avfx",     LocalizationManager.GetText("Vfx.Tsukuyomi.White6") },
        { "vfx/common/eff/m0487_w10_mark0h.avfx",    LocalizationManager.GetText("Vfx.Tsukuyomi.White10") },
        { "vfx/common/eff/m0487_b3_mark0h.avfx",     LocalizationManager.GetText("Vfx.Tsukuyomi.Black3") },
        { "vfx/common/eff/m0487_b6_mark0h.avfx",     LocalizationManager.GetText("Vfx.Tsukuyomi.Black6") },
        { "vfx/common/eff/m0487_b10_mark0h.avfx",    LocalizationManager.GetText("Vfx.Tsukuyomi.Black10") },
        { "vfx/common/eff/cmrz_castx1c.avfx",        LocalizationManager.GetText("Vfx.Basic.Light") },
        { "vfx/common/eff/levitate0f.avfx",          LocalizationManager.GetText("Vfx.Basic.Levitate") },
        { "vfx/common/eff/dk10ht_cha0h.avfx",        LocalizationManager.GetText("Vfx.Basic.Admirer") },
        { "vfx/common/eff/dkst_evt01f.avfx",         LocalizationManager.GetText("Vfx.Surround.Mark1") },
        { "vfx/common/eff/x6fa_stlp01_c0a1.avfx",    LocalizationManager.GetText("Vfx.Surround.Mark2") },
        { "vfx/common/eff/x6fa_stlp02_c0a1.avfx",    LocalizationManager.GetText("Vfx.Surround.Mark3") },
        { "vfx/common/eff/m7105_stlp02_c0k1.avfx",   LocalizationManager.GetText("Vfx.Surround.Large") },
        { "vfx/common/eff/m0328sp10st0f.avfx",       LocalizationManager.GetText("Vfx.Surround.RotatingSphere") },
        { "vfx/common/eff/z6r1_b3_stlp05_c0t1.avfx", LocalizationManager.GetText("Vfx.Special.PrismaticCage") },
        { "vfx/common/eff/dk10ht_sdb0c.avfx",        LocalizationManager.GetText("Vfx.Special.Hands") },
        { "vfx/common/eff/dkst_over_p0f.avfx",       LocalizationManager.GetText("Vfx.Special.BlueAura") },
        { "vfx/common/eff/st_akama_kega0j.avfx",     LocalizationManager.GetText("Vfx.Special.RedVortex") },
        { "vfx/common/eff/n4g8_stlp_shlight1v.avfx", LocalizationManager.GetText("Vfx.Mark.HolyBombardment") }
    };

    public override List<IMarkerConfigVariable> GetConfigVariables()
    {
        var vfxOptions = BuildVfxOptions();

        // Workaround for Umbra's SettingsWindowMarkerSettingsModule passing
        // selectMarkerConfigVariable.Value directly into SelectNode.Value while
        // SelectNode.Choices is populated from Options.Values (display labels).
        // During Setup() (_isInitialized == false), DefaultValue must be the key
        // (DefaultVfxId); after Setup(), GetConfigVariables() is called by the
        // settings UI, so we supply the current option's display label instead.
        string vfxDefaultValue = DefaultVfxId;
        if (_isInitialized) {
            string currentKey = GetConfigValue<string>("VfxId");
            vfxDefaultValue = vfxOptions.TryGetValue(currentKey, out var label)
                ? label
                : vfxOptions[DefaultVfxId];
        }

        return [
            ..DefaultStateConfigVariables,
            new BooleanMarkerConfigVariable(
                "EnableWorldIcon",
                LocalizationManager.GetText("Marker.Config.EnableWorldIcon.Name"),
                LocalizationManager.GetText("Marker.Config.EnableWorldIcon.Description"),
                false
            ),
            new BooleanMarkerConfigVariable(
                "ShowName",
                LocalizationManager.GetText("Marker.Config.ShowName.Name"),
                LocalizationManager.GetText("Marker.Config.ShowName.Description"),
                true
            ),
            new BooleanMarkerConfigVariable(
                "AnonymizeName",
                LocalizationManager.GetText("Marker.Config.AnonymizeName.Name"),
                LocalizationManager.GetText("Marker.Config.AnonymizeName.Description"),
                false
            ),
            new BooleanMarkerConfigVariable(
                "ShowHomeWorld",
                LocalizationManager.GetText("Marker.Config.ShowHomeWorld.Name"),
                LocalizationManager.GetText("Marker.Config.ShowHomeWorld.Description"),
                false
            ),
            new BooleanMarkerConfigVariable(
                "UseUnicodeIcon",
                LocalizationManager.GetText("Marker.Config.UseUnicodeIcon.Name"),
                LocalizationManager.GetText("Marker.Config.UseUnicodeIcon.Description"),
                true
            ),
            new BooleanMarkerConfigVariable(
                "ShowCompassText",
                LocalizationManager.GetText("Marker.Config.ShowCompassText.Name"),
                LocalizationManager.GetText("Marker.Config.ShowCompassText.Description"),
                true
            ),
            new BooleanMarkerConfigVariable(
                "EnableVfx",
                LocalizationManager.GetText("Marker.Config.EnableVfx.Name"),
                LocalizationManager.GetText("Marker.Config.EnableVfx.Description"),
                true
            ),
            new SelectMarkerConfigVariable(
                "VfxId",
                LocalizationManager.GetText("Marker.Config.VfxId.Name"),
                LocalizationManager.GetText("Marker.Config.VfxId.Description"),
                vfxDefaultValue,
                vfxOptions,
                allowCustom: true
            ),
            new IntegerMarkerConfigVariable(
                "IconId",
                LocalizationManager.GetText("Marker.Config.IconId.Name"),
                LocalizationManager.GetText("Marker.Config.IconId.Description"),
                63936,
                0
            ),
            new IntegerMarkerConfigVariable(
                "MarkerHeight",
                LocalizationManager.GetText("Marker.Config.MarkerHeight.Name"),
                LocalizationManager.GetText("Marker.Config.MarkerHeight.Description"),
                2,
                -10,
                10
            ),
            new IntegerMarkerConfigVariable(
                "FadeDistance",
                LocalizationManager.GetText("Marker.Config.FadeDistance.Name"),
                LocalizationManager.GetText("Marker.Config.FadeDistance.Description"),
                10,
                0,
                100
            ),
            new IntegerMarkerConfigVariable(
                "FadeAttenuation",
                LocalizationManager.GetText("Marker.Config.FadeAttenuation.Name"),
                LocalizationManager.GetText("Marker.Config.FadeAttenuation.Description"),
                5,
                0,
                100
            ),
            new IntegerMarkerConfigVariable(
                "MaxVisibleDistance",
                LocalizationManager.GetText("Marker.Config.MaxVisibleDistance.Name"),
                LocalizationManager.GetText("Marker.Config.MaxVisibleDistance.Description"),
                0,
                0
            )
        ];
    }

    protected override void OnInitialized()
    {
        var vfxOptions = BuildVfxOptions();
        string current = GetConfigValue<string>("VfxId");
        if (string.IsNullOrEmpty(current) || !vfxOptions.ContainsKey(current)) {
            SetConfigValue("VfxId", DefaultVfxId);
        }
        _isInitialized = true;
    }

    [OnTick]
    private void OnTick()
    {
        try {
            bool masterEnabled = GetConfigValue<bool>("Enabled");
            bool showIcons     = masterEnabled && GetConfigValue<bool>("EnableWorldIcon");
            bool showVfx       = masterEnabled && GetConfigValue<bool>("EnableVfx");

            if (!zoneManager.HasCurrentZone
                || player.IsBetweenAreas
                || player.IsInCutscene
                || player.IsDead
                || player.IsOccupied
               ) {
                ClearMarkersIfNeeded();
                renderer.SetVfxId("");
                return;
            }

            renderer.SetVfxId(showVfx ? GetConfigValue<string>("VfxId") : "");

            if (!showIcons) {
                ClearMarkersIfNeeded();
                return;
            }

            List<SyncedPlayerSnapshot> targets = repository.GetSyncedPlayers();
            if (targets.Count == 0) {
                ClearMarkersIfNeeded();
                return;
            }

            uint zoneId             = zoneManager.CurrentZone.Id;
            var  iconId             = (uint)GetConfigValue<int>("IconId");
            var  markerHeight       = GetConfigValue<int>("MarkerHeight");
            var  showName           = GetConfigValue<bool>("ShowName");
            var  anonymizeName      = GetConfigValue<bool>("AnonymizeName");
            var  showHomeWorld      = GetConfigValue<bool>("ShowHomeWorld");
            var  showOnCompass      = GetConfigValue<bool>("ShowOnCompass");
            var  fadeDistance       = GetConfigValue<int>("FadeDistance");
            var  fadeAttenuation    = GetConfigValue<int>("FadeAttenuation");
            var  maxVisibleDistance = (float)GetConfigValue<int>("MaxVisibleDistance");
            var  useUnicodeIcon     = GetConfigValue<bool>("UseUnicodeIcon");
            var  showCompassText    = GetConfigValue<bool>("ShowCompassText");
            Vector2 fadeDist        = new(fadeDistance, fadeDistance + Math.Max(1, fadeAttenuation));

            if (!anonymizeName && _anonymizedNames.Count > 0) {
                _anonymizedNames.Clear();
            }

            targets.Sort(static (a, b) => a.Position.Y.CompareTo(b.Position.Y));

            _markerPositions.Clear();
            foreach (var snap in targets) {
                var basePos = snap.Position with { Y = snap.Position.Y + markerHeight };
                float maxNearbyY = float.MinValue;
                bool foundNearby = false;

                foreach (var existing in _markerPositions.Values) {
                    if (Vector3.Distance(existing, basePos) < 2.0f && existing.Y > maxNearbyY) {
                        maxNearbyY = existing.Y;
                        foundNearby = true;
                    }
                }

                if (foundNearby) {
                    basePos = basePos with { Y = maxNearbyY + 1.0f };
                }

                _markerPositions[snap.GameObjectId] = basePos;
            }

            _usedMarkerIds.Clear();

            foreach (var snap in targets) {
                var key = $"MarePlayerMarker_{zoneId}_{snap.GameObjectId:x8}";
                _usedMarkerIds.Add(key);

                string displayName = showName
                    ? (anonymizeName ? AnonymizeName(snap.Name) : snap.Name)
                    : "";

                string worldPart = showHomeWorld && !string.IsNullOrEmpty(snap.HomeWorldName)
                    ? snap.HomeWorldName
                    : "";

                string label = (displayName.Length > 0, worldPart.Length > 0) switch {
                    (true, true)  => $"{displayName} ({worldPart})",
                    (true, false) => displayName,
                    (false, true) => worldPart,
                    _             => ""
                };

                if (useUnicodeIcon) {
                    label = string.IsNullOrEmpty(label) ? "\uE044" : $"\uE044 {label}";
                }

                SetMarker(new WorldMarker {
                    Key                = key,
                    MapId              = zoneId,
                    IconId             = useUnicodeIcon ? 0u : iconId,
                    Position           = _markerPositions[snap.GameObjectId],
                    Label              = label,
                    FadeDistance       = fadeDist,
                    MaxVisibleDistance = maxVisibleDistance,
                    ShowOnCompass      = showOnCompass,
                    CompassText        = showOnCompass && showCompassText && !string.IsNullOrEmpty(label) ? label : null
                });
            }

            _hasActiveMarkers = true;
            RemoveMarkersExcept(_usedMarkerIds);
        } catch (Exception ex) {
            Framework.Service<IPluginLog>().Error(ex, "Error in MarePlayerMarker.OnTick");
            ClearMarkersIfNeeded();
        }
    }

    private void ClearMarkersIfNeeded()
    {
        if (!_hasActiveMarkers) return;
        RemoveAllMarkers();
        _hasActiveMarkers = false;
    }
}
