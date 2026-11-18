using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Ipc.Exceptions;
using Dalamud.Plugin.Services;
using Umbra.Common;

namespace Umbra.MarePlayerMarker;

[Service]
internal sealed class MareIpcService : IDisposable
{
    private const string LightlessHandledAddressesIpc = "LightlessSync.GetHandledAddresses";

    private sealed class AddressBinding
    {
        public ulong  GameObjectId  { get; set; }
        public uint   HomeWorldId   { get; set; }
        public string DisplayName   { get; set; } = string.Empty;
        public bool   IsQuarantined { get; set; }
    }

    private readonly IPluginLog _logger;
    private ICallGateSubscriber<List<nint>>? _getHandledAddresses;
    private readonly Dictionary<nint, AddressBinding> _addressBindings = [];
    private readonly HashSet<nint> _handledAddressSet = [];
    private readonly List<nint> _staleAddresses = [];

    private bool _isInitialized;
    private DateTime _nextInitAttemptUtc = DateTime.MinValue;
    private DateTime _lastWarnLogTime = DateTime.MinValue;
    private static readonly TimeSpan WarnLogInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan InitRetryInterval = TimeSpan.FromSeconds(5);

    public MareIpcService(IPluginLog logger)
    {
        _logger = logger;
        InitializeIpc();
    }

    public bool IsEnabled => _isInitialized && _getHandledAddresses != null;

    private void InitializeIpc()
    {
        var now = DateTime.UtcNow;
        if (now < _nextInitAttemptUtc) return;

        try {
            _getHandledAddresses = Framework.DalamudPlugin.GetIpcSubscriber<List<nint>>(LightlessHandledAddressesIpc);
            _isInitialized = true;
            _nextInitAttemptUtc = DateTime.MinValue;
        } catch (Exception ex) {
            _isInitialized = false;
            _nextInitAttemptUtc = now + InitRetryInterval;
            LogWarningThrottled(ex, "Failed to initialize Lightless IPC subscribers, will retry later");
        }
    }

    public bool RefreshHandledAddresses()
    {
        _handledAddressSet.Clear();

        if (!IsEnabled) {
            if (!_isInitialized) {
                InitializeIpc();
            }
            if (!IsEnabled) {
                _addressBindings.Clear();
                return false;
            }
        }

        try {
            var addresses = _getHandledAddresses!.InvokeFunc();
            if (addresses != null) {
                foreach (var addr in addresses) {
                    if (addr != 0) {
                        _handledAddressSet.Add(addr);
                    }
                }
            }

            _staleAddresses.Clear();
            foreach (var addr in _addressBindings.Keys) {
                if (!_handledAddressSet.Contains(addr)) {
                    _staleAddresses.Add(addr);
                }
            }
            foreach (var addr in _staleAddresses) {
                _addressBindings.Remove(addr);
            }

            return _handledAddressSet.Count > 0;
        } catch (IpcNotReadyError) {
            _isInitialized = false;
            _nextInitAttemptUtc = DateTime.UtcNow + InitRetryInterval;
            _addressBindings.Clear();
            return false;
        } catch (Exception ex) {
            LogWarningThrottled(ex, "Failed to query handled addresses from Lightless IPC");
            return false;
        }
    }

    public bool IsPlayerSynced(IPlayerCharacter player, ulong objId, string resolvedName)
    {
        nint address = player.Address;
        if (address == 0 || !_handledAddressSet.Contains(address)) {
            return false;
        }

        if (_addressBindings.TryGetValue(address, out var binding) && binding.GameObjectId == objId && !binding.IsQuarantined) {
            return true;
        }

        uint homeWorldId = 0;
        try {
            homeWorldId = player.HomeWorld.RowId;
        } catch { }

        if (binding == null) {
            _addressBindings[address] = new AddressBinding {
                GameObjectId = objId,
                HomeWorldId  = homeWorldId,
                DisplayName  = resolvedName
            };
            return true;
        }

        if (binding.HomeWorldId == homeWorldId && string.Equals(binding.DisplayName, resolvedName, StringComparison.Ordinal)) {
            binding.GameObjectId  = objId;
            binding.IsQuarantined = false;
            return true;
        }

        if (!binding.IsQuarantined) {
            binding.IsQuarantined = true;
            _logger.Warning(
                "Ignoring reused Lightless handled address 0x{Address:X}: previously matched {PreviousPlayer}, now points to {CurrentPlayer}",
                (long)address,
                binding.DisplayName,
                resolvedName
            );
        }

        return false;
    }

    private void LogWarningThrottled(Exception ex, string message)
    {
        var now = DateTime.UtcNow;
        if ((now - _lastWarnLogTime) >= WarnLogInterval) {
            _lastWarnLogTime = now;
            _logger.Warning(ex, message);
        }
    }

    public void Dispose()
    {
        _addressBindings.Clear();
        _handledAddressSet.Clear();
    }
}
