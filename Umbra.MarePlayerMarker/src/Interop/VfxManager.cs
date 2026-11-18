using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Dalamud.Game;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using Umbra.Common;

namespace Umbra.MarePlayerMarker.Interop;

[Service]
internal sealed unsafe class VfxManager : IDisposable
{
    private const string ActorVfxCreateSig =
        "40 53 55 56 57 48 81 EC ?? ?? ?? ?? 0F 29 B4 24 ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ?? 48 33 C4 48 89 84 24 ?? ?? ?? ?? 0F B6 AC 24 ?? ?? ?? ?? 0F 28 F3 49 8B F8";

    private const string ActorVfxRemoveSig = "0F 11 48 10 48 8D 05";

    private readonly delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint> _actorVfxCreate;

    private delegate nint ActorVfxRemoveDelegate(nint vfx, byte freeMemory);

    private readonly Hook<ActorVfxRemoveDelegate>? _actorVfxRemoveHook;
    private readonly IObjectTable _objectTable;

    private readonly object _sync = new();
    private readonly HashSet<nint> _ownedVfx = [];
    private volatile int _ownedCount;

    public event Action<nint>? OnVfxDestroyed;

    public VfxManager(IGameInteropProvider interop, ISigScanner sigScanner, IObjectTable objectTable)
    {
        _objectTable = objectTable;

        _actorVfxCreate = (delegate* unmanaged<byte*, nint, nint, float, byte, ushort, byte, nint>)
            sigScanner.ScanText(ActorVfxCreateSig);

        nint removeTemp = sigScanner.ScanText(ActorVfxRemoveSig) + 7;
        nint removeAddr = Marshal.ReadIntPtr(removeTemp + Marshal.ReadInt32(removeTemp) + 4);

        _actorVfxRemoveHook = interop.HookFromAddress<ActorVfxRemoveDelegate>(removeAddr, ActorVfxRemoveDetour);
        _actorVfxRemoveHook.Enable();
    }

    public nint PlayVfx(string path, ulong gameObjectId)
    {
        if (_actorVfxCreate == null || _actorVfxRemoveHook == null || _actorVfxRemoveHook.IsDisposed) return 0;
        if (string.IsNullOrEmpty(path) || path.Length >= 120) return 0;

        var obj = _objectTable.SearchById(gameObjectId);
        if (obj == null || !obj.IsValid() || obj.Address == 0) return 0;

        Span<byte> pathBytes = stackalloc byte[128];
        int written = Encoding.ASCII.GetBytes(path.AsSpan(), pathBytes[..127]);
        pathBytes[written] = 0;

        nint ptr;
        fixed (byte* pPath = pathBytes) {
            ptr = _actorVfxCreate(pPath, obj.Address, obj.Address, -1f, 0, 0, 0);
        }

        if (ptr != 0) {
            lock (_sync) {
                _ownedVfx.Add(ptr);
                _ownedCount = _ownedVfx.Count;
            }
        }

        return ptr;
    }

    public void RemoveVfx(nint ptr)
    {
        if (_actorVfxRemoveHook == null || _actorVfxRemoveHook.IsDisposed || ptr == 0) return;

        bool shouldRemove;
        lock (_sync) {
            shouldRemove = _ownedVfx.Remove(ptr);
            _ownedCount = _ownedVfx.Count;
        }

        if (shouldRemove) {
            _actorVfxRemoveHook.Original(ptr, 1);
        }
    }

    private nint ActorVfxRemoveDetour(nint vfx, byte freeMemory)
    {
        if (_ownedCount > 0 && vfx != 0) {
            bool removed;
            lock (_sync) {
                removed = _ownedVfx.Remove(vfx);
                _ownedCount = _ownedVfx.Count;
            }

            if (removed) {
                try { OnVfxDestroyed?.Invoke(vfx); } catch { }
            }
        }

        return _actorVfxRemoveHook != null && !_actorVfxRemoveHook.IsDisposed
            ? _actorVfxRemoveHook.Original(vfx, freeMemory)
            : 0;
    }

    public void Dispose()
    {
        nint[] remaining;
        lock (_sync) {
            remaining = [.. _ownedVfx];
            _ownedVfx.Clear();
            _ownedCount = 0;
        }

        if (_actorVfxRemoveHook != null && !_actorVfxRemoveHook.IsDisposed) {
            foreach (nint ptr in remaining) {
                if (ptr != 0) {
                    _actorVfxRemoveHook.Original(ptr, 1);
                }
            }

            _actorVfxRemoveHook.Dispose();
        }
    }
}
