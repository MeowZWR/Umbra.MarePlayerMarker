using System;
using System.Collections.Generic;
using System.Numerics;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using Umbra.Common;
using Umbra.Game;

namespace Umbra.MarePlayerMarker;

internal readonly record struct SyncedPlayerSnapshot(
    ulong   GameObjectId,
    string  Name,
    string  HomeWorldName,
    byte    ClassJobId,
    Vector3 Position,
    float   Distance,
    bool    IsTargetable
);

[Service]
internal sealed class MarePlayerRepository(
    IObjectTable   objectTable,
    IPlayer        player,
    IZoneManager   zoneManager,
    MareIpcService mareIpc
) : IDisposable
{
    private readonly object _sync = new();

    private List<SyncedPlayerSnapshot> _syncedPlayers = [];
    private List<SyncedPlayerSnapshot> _syncedBuffer = [];
    private Dictionary<ulong, SyncedPlayerSnapshot> _visiblePlayers = [];
    private Dictionary<ulong, SyncedPlayerSnapshot> _visibleBuffer = [];
    private readonly HashSet<ulong> _syncedIds = [];

    private readonly Dictionary<ulong, string> _nameCache = [];
    private readonly Dictionary<uint, string> _worldNameCache = [];
    private uint _cachedZoneId;

    public uint CurrentZoneId { get; private set; }

    public List<SyncedPlayerSnapshot> GetSyncedPlayers()
    {
        lock (_sync) {
            return [.. _syncedPlayers];
        }
    }

    public bool IsPlayerSynced(ulong id)
    {
        lock (_sync) {
            return _syncedIds.Contains(id);
        }
    }

    public bool TryGetVisiblePlayer(ulong id, out SyncedPlayerSnapshot snapshot)
    {
        lock (_sync) {
            return _visiblePlayers.TryGetValue(id, out snapshot);
        }
    }

    public bool TryTargetObject(ulong gameObjectId, ITargetManager targetManager)
    {
        if (gameObjectId == 0) return false;

        var obj = objectTable.SearchById(gameObjectId);
        if (obj != null && obj.IsValid() && obj.IsTargetable) {
            targetManager.Target = obj;
            return true;
        }

        return false;
    }

    [OnTick]
    private void OnTick()
    {
        uint zoneId = zoneManager.HasCurrentZone ? zoneManager.CurrentZone.Id : 0;
        CurrentZoneId = zoneId;
        if (zoneId != _cachedZoneId) {
            _cachedZoneId = zoneId;
            _nameCache.Clear();
        }

        var localPlayer = objectTable.LocalPlayer;
        if (!zoneManager.HasCurrentZone
            || player.IsBetweenAreas
            || player.IsInCutscene
            || localPlayer == null
            || !localPlayer.IsValid()) {
            ClearState();
            return;
        }

        ulong localPlayerId = localPlayer.GameObjectId;
        Vector3 localPos = localPlayer.Position;
        bool hasHandled = mareIpc.RefreshHandledAddresses();

        _syncedBuffer.Clear();
        _visibleBuffer.Clear();

        foreach (var obj in objectTable) {
            if (obj == null || !obj.IsValid()) continue;
            if (obj is not IPlayerCharacter pc) continue;

            ulong objId = pc.GameObjectId;
            if (objId == 0 || objId == localPlayerId) continue;

            var snap = CreateSnapshot(pc, objId, localPos);
            _visibleBuffer[objId] = snap;

            if (hasHandled && mareIpc.IsPlayerSynced(pc, objId, snap.Name)) {
                _syncedBuffer.Add(snap);
            }
        }

        _syncedBuffer.Sort(static (a, b) => a.Distance.CompareTo(b.Distance));

        lock (_sync) {
            (_syncedPlayers, _syncedBuffer) = (_syncedBuffer, _syncedPlayers);
            (_visiblePlayers, _visibleBuffer) = (_visibleBuffer, _visiblePlayers);

            _syncedIds.Clear();
            foreach (var snap in _syncedPlayers) {
                _syncedIds.Add(snap.GameObjectId);
            }
        }
    }

    private SyncedPlayerSnapshot CreateSnapshot(IPlayerCharacter pc, ulong objId, Vector3 localPos)
    {
        Vector3 pos = pc.Position;
        float dist = Vector3.Distance(localPos, pos);

        if (!_nameCache.TryGetValue(objId, out string? name) || string.IsNullOrEmpty(name)) {
            name = pc.Name.TextValue ?? string.Empty;
            if (!string.IsNullOrEmpty(name)) {
                _nameCache[objId] = name;
            }
        }

        string worldName = ResolveHomeWorldName(pc);
        byte jobId = (byte)pc.ClassJob.RowId;

        return new SyncedPlayerSnapshot(
            objId,
            name,
            worldName,
            jobId,
            pos,
            dist,
            pc.IsTargetable
        );
    }

    private string ResolveHomeWorldName(IPlayerCharacter pc)
    {
        try {
            uint rowId = pc.HomeWorld.RowId;
            if (rowId == 0) return string.Empty;

            if (_worldNameCache.TryGetValue(rowId, out string? cached)) {
                return cached;
            }

            string worldName = pc.HomeWorld.ValueNullable?.Name.ExtractText().Trim() ?? string.Empty;
            if (!string.IsNullOrEmpty(worldName)) {
                _worldNameCache[rowId] = worldName;
            }
            return worldName;
        } catch {
            return string.Empty;
        }
    }

    private void ClearState()
    {
        lock (_sync) {
            _syncedPlayers.Clear();
            _syncedIds.Clear();
            _visiblePlayers.Clear();
        }
    }

    public void Dispose()
    {
        ClearState();
        _nameCache.Clear();
        _worldNameCache.Clear();
    }
}
