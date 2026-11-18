using System;
using System.Collections.Generic;
using Dalamud.Plugin.Services;
using Umbra.Common;
using Umbra.MarePlayerMarker.Interop;

namespace Umbra.MarePlayerMarker;

[Service]
internal sealed class MarePlayerRenderer : IDisposable
{
    private const int MaxConcurrentVfx = 15;

    private readonly MarePlayerRepository _repository;
    private readonly VfxManager _vfx;
    private readonly IObjectTable _objectTable;

    private readonly object _sync = new();
    private readonly Dictionary<ulong, nint> _vfxByObjectId = [];
    private readonly Dictionary<nint, ulong> _objectIdByVfx = [];
    private readonly List<(ulong Id, nint Ptr)> _cleanupBuffer = [];

    private string _currentVfxId = "";
    private string _lastVfxId = "";

    public MarePlayerRenderer(MarePlayerRepository repository, VfxManager vfx, IObjectTable objectTable)
    {
        _repository = repository;
        _vfx = vfx;
        _objectTable = objectTable;
        _vfx.OnVfxDestroyed += HandleGameDestroyedVfx;
    }

    public void SetVfxId(string vfxId)
    {
        _currentVfxId = vfxId;
    }

    private void HandleGameDestroyedVfx(nint ptr)
    {
        lock (_sync) {
            if (_objectIdByVfx.Remove(ptr, out ulong objId)) {
                _vfxByObjectId.Remove(objId);
            }
        }
    }

    [OnTick]
    private void OnTick()
    {
        string currentVfxId = _currentVfxId;
        bool validVfxPath = !string.IsNullOrEmpty(currentVfxId)
            && currentVfxId.StartsWith("vfx/common/eff/", StringComparison.Ordinal);

        _cleanupBuffer.Clear();
        lock (_sync) {
            foreach (var kv in _vfxByObjectId) {
                _cleanupBuffer.Add((kv.Key, kv.Value));
            }
        }

        if (_cleanupBuffer.Count == 0 && !validVfxPath) {
            _lastVfxId = currentVfxId;
            return;
        }

        if (_cleanupBuffer.Count > 0) {
            bool vfxChanged = !validVfxPath || currentVfxId != _lastVfxId;

            foreach (var (id, ptr) in _cleanupBuffer) {
                if (ptr == 0) {
                    RemoveTracking(id, 0);
                    continue;
                }

                var liveObj = _objectTable.SearchById(id);
                bool stillValid = liveObj != null && liveObj.IsValid() && !liveObj.IsDead;

                if (vfxChanged || !stillValid || !_repository.IsPlayerSynced(id)) {
                    RemoveTracking(id, ptr);
                    _vfx.RemoveVfx(ptr);
                }
            }
        }

        _lastVfxId = currentVfxId;
        if (!validVfxPath) return;

        foreach (var target in _repository.GetSyncedPlayers()) {
            lock (_sync) {
                if (_vfxByObjectId.Count >= MaxConcurrentVfx) break;
                if (_vfxByObjectId.ContainsKey(target.GameObjectId)) continue;
            }

            nint ptr = _vfx.PlayVfx(currentVfxId, target.GameObjectId);
            if (ptr != 0) {
                lock (_sync) {
                    _vfxByObjectId[target.GameObjectId] = ptr;
                    _objectIdByVfx[ptr] = target.GameObjectId;
                }
            }
        }
    }

    private void RemoveTracking(ulong id, nint ptr)
    {
        lock (_sync) {
            _vfxByObjectId.Remove(id);
            if (ptr != 0) {
                _objectIdByVfx.Remove(ptr);
            }
        }
    }

    public void Dispose()
    {
        _vfx.OnVfxDestroyed -= HandleGameDestroyedVfx;
        lock (_sync) {
            _vfxByObjectId.Clear();
            _objectIdByVfx.Clear();
        }
    }
}
