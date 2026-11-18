using System;
using System.Collections.Generic;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Umbra.Common;

namespace Umbra.MarePlayerMarker;

[Service]
internal sealed class MareIpcService : IDisposable
{
    private const string LightlessHandledAddressesIpc = "LightlessSync.GetHandledAddresses";

    private readonly IPluginLog _logger;
    private readonly IObjectTable _objectTable;
    private ICallGateSubscriber<List<nint>>? _getHandledAddresses;
    private readonly Dictionary<nint, AddressBinding> _addressBindings = [];
	private bool _isInitialized;
	private DateTime _nextInitAttemptUtc = DateTime.MinValue;
	private DateTime _lastWarnLogTime = DateTime.MinValue;
	private readonly TimeSpan _warnLogInterval = TimeSpan.FromSeconds(5);
	private readonly TimeSpan _initRetryInterval = TimeSpan.FromSeconds(5);

    private sealed class AddressBinding
    {
        public ulong GameObjectId { get; set; }
        public string StableKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public bool IsQuarantined { get; set; }
    }

    public MareIpcService(
        IPluginLog logger,
        IObjectTable objectTable
    )
    {
        _logger = logger;
        _objectTable = objectTable;
        InitializeIpc();
    }

	private void InitializeIpc()
	{
		var now = DateTime.UtcNow;
		if (now < _nextInitAttemptUtc) return;

		try {
			var pluginInterface = Framework.DalamudPlugin;
			_getHandledAddresses = pluginInterface.GetIpcSubscriber<List<nint>>(LightlessHandledAddressesIpc);
			_isInitialized = true;
			_nextInitAttemptUtc = DateTime.MinValue;
			_logger.Information("Lightless IPC subscribers initialized successfully");
		}
		catch (Exception ex) {
			_isInitialized = false;
			_nextInitAttemptUtc = DateTime.UtcNow + _initRetryInterval;
			LogWarningThrottled(ex, "Failed to initialize Lightless IPC subscribers, will retry later");
		}
	}

	private void LogWarningThrottled(string message)
	{
		var now = DateTime.UtcNow;
		if ((now - _lastWarnLogTime) >= _warnLogInterval) {
			_lastWarnLogTime = now;
			_logger.Warning(message);
		}
	}

	private void LogWarningThrottled(Exception ex, string message)
	{
		var now = DateTime.UtcNow;
		if ((now - _lastWarnLogTime) >= _warnLogInterval) {
			_lastWarnLogTime = now;
			_logger.Warning(ex, message);
		}
	}

    public bool IsEnabled => _isInitialized && _getHandledAddresses != null;

    public IEnumerable<IGameObject> GetSyncedPlayers()
    {
        if (!IsEnabled) {
            if (!_isInitialized) {
                InitializeIpc();
            }
            return [];
        }

        try {
            var handledAddresses = GetHandledAddressSet();
            var result = new List<IGameObject>();
            var localPlayer = _objectTable.LocalPlayer;

            foreach (var obj in _objectTable) {
                if (obj is not IPlayerCharacter player) continue;
                
                if (localPlayer != null && player.GameObjectId == localPlayer.GameObjectId) {
                    continue;
                }
                
                var address = (nint)player.Address;
                if (handledAddresses.Contains(address) && TryAcceptHandledPlayer(address, player)) {
                    result.Add(player);
                }
            }

            return result;
        }
		catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) {
			_isInitialized = false;
			_nextInitAttemptUtc = DateTime.UtcNow + _initRetryInterval;
			LogWarningThrottled("Lightless IPC is not ready yet, will retry later");
			return [];
		}
        catch (Exception ex) {
            _logger.Error(ex, "Failed to get synced players from Lightless");
            return [];
        }
    }

    public bool IsPlayerSynced(ulong objectId)
    {
        if (!IsEnabled) {
            if (!_isInitialized) {
                InitializeIpc();
            }
            return false;
        }

        try {
            var obj = _objectTable.SearchById(objectId);
            if (obj is not IPlayerCharacter player) return false;
            
            var localPlayer = _objectTable.LocalPlayer;
            if (localPlayer != null && player.GameObjectId == localPlayer.GameObjectId) {
                return false;
            }
            
            var address = (nint)player.Address;
            var handledAddresses = GetHandledAddressSet();
            return handledAddresses.Contains(address) && TryAcceptHandledPlayer(address, player);
        }
		catch (Dalamud.Plugin.Ipc.Exceptions.IpcNotReadyError) {
			_isInitialized = false;
			_nextInitAttemptUtc = DateTime.UtcNow + _initRetryInterval;
			LogWarningThrottled("Lightless IPC is not ready yet, will retry later");
			return false;
		}
        catch (Exception ex) {
            _logger.Error(ex, "Failed to check if player is synced with Lightless");
            return false;
        }
    }

    private HashSet<nint> GetHandledAddressSet()
    {
        var handledAddresses = _getHandledAddresses!.InvokeFunc();
        var handledAddressSet = new HashSet<nint>();

        foreach (var address in handledAddresses) {
            if (address != nint.Zero) {
                handledAddressSet.Add(address);
            }
        }

        PruneAddressBindings(handledAddressSet);
        return handledAddressSet;
    }

    private void PruneAddressBindings(HashSet<nint> handledAddresses)
    {
        var staleAddresses = new List<nint>();

        foreach (var address in _addressBindings.Keys) {
            if (!handledAddresses.Contains(address)) {
                staleAddresses.Add(address);
            }
        }

        foreach (var address in staleAddresses) {
            _addressBindings.Remove(address);
        }
    }

    private bool TryAcceptHandledPlayer(nint address, IPlayerCharacter player)
    {
        var stableKey = GetStablePlayerKey(player);
        var displayName = player.Name?.TextValue ?? string.Empty;

        if (!_addressBindings.TryGetValue(address, out var binding)) {
            _addressBindings[address] = new AddressBinding {
                GameObjectId = player.GameObjectId,
                StableKey = stableKey,
                DisplayName = displayName,
            };
            return true;
        }

        if (string.Equals(binding.StableKey, stableKey, StringComparison.Ordinal)) {
            binding.GameObjectId = player.GameObjectId;
            binding.DisplayName = displayName;
            binding.IsQuarantined = false;
            return true;
        }

        if (!binding.IsQuarantined) {
            binding.IsQuarantined = true;
            _logger.Warning(
                "Ignoring reused Lightless handled address 0x{Address:X}: previously matched {PreviousPlayer}, now points to {CurrentPlayer}",
                (long)address,
                binding.DisplayName,
                displayName
            );
        }

        return false;
    }

    private static string GetStablePlayerKey(IPlayerCharacter player)
    {
        var name = player.Name?.TextValue ?? string.Empty;
        uint homeWorldId = 0;

        try {
            homeWorldId = player.HomeWorld.RowId;
        }
        catch {
            // Home world can be unavailable while the object is being rebuilt.
        }

        return $"{name}@{homeWorldId}";
    }

    public string GetPlayerUid(ulong objectId)
    {
        try {
            var obj = _objectTable.SearchById(objectId);
            if (obj is not IPlayerCharacter player) {
                _logger.Warning("Object {ObjectId} is not a player character", objectId);
                return string.Empty;
            }
            
            // 使用游戏UID
            return player.OwnerId.ToString();
        }
        catch (Exception ex) {
            _logger.Error(ex, "Failed to get player UID");
            return string.Empty;
        }
    }

    public void Dispose()
    {
        _addressBindings.Clear();
        // IPC subscribers are managed by Dalamud, no need to dispose them
    }
} 