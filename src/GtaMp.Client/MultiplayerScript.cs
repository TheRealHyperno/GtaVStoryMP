using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;
using GtaMp.Client.Net;
using GtaMp.Shared;

namespace GtaMp.Client
{
    /// <summary>
    /// ScriptHookVDotNet entry point. This class is deliberately thin: it wires the game
    /// to the shared ClientSession, spawns/updates remote peds, and draws the overlay.
    ///
    /// Story mode only. There are no NETWORK_* natives, no Rockstar services, and no
    /// GTA Online session calls anywhere in this project.
    /// </summary>
    public sealed class MultiplayerScript : Script
    {
        private readonly ClientConfig _config;
        private readonly StopwatchClock _clock;
        private readonly FileLogger _logger;
        private readonly IGameEnvironment _gameEnvironment;
        private readonly IPlayerSource _playerSource;
        private readonly IPedSpawner _pedSpawner;
        private readonly IVehicleSpawner _vehicleSpawner;
        private readonly IDamageSource _damageSource;
        private readonly IPlayerDamage _playerDamage;
        private readonly IGunfireSource _gunfire;
        private readonly IWorldState _worldState;
        private readonly IPoliceResponse _police;
        private readonly IChat _chat;
        private readonly INameplates _nameplates;
        private readonly IExplosionDetector _explosionDetector;
        private readonly IOverlay _overlay;
        private readonly ClientSession _session;
        private readonly LiteNetClient _net;

        private readonly Dictionary<ushort, IRemotePed> _peds = new Dictionary<ushort, IRemotePed>();
        private readonly Dictionary<ushort, IRemoteVehicle> _vehicles = new Dictionary<ushort, IRemoteVehicle>();
        private readonly HashSet<ushort> _seated = new HashSet<ushort>();
        private readonly Dictionary<ushort, double> _nextSpawnAttempt = new Dictionary<ushort, double>();
        private readonly Dictionary<ushort, double> _nextVehicleSpawnAttempt = new Dictionary<ushort, double>();
        private readonly HashSet<ushort> _spawnFailureLogged = new HashSet<ushort>();
        private readonly HashSet<ushort> _vehicleFailureLogged = new HashSet<ushort>();

        /// <summary>Model hash each remote ped proxy was spawned with (Milestone 3).</summary>
        private readonly Dictionary<ushort, uint> _pedModels = new Dictionary<ushort, uint>();

        /// <summary>Milestone 6. How often the world owner broadcasts clock and weather.</summary>
        private const double WorldSendInterval = 5.0;
        private double _nextWorldSend;

        public MultiplayerScript()
        {
            string baseDirectory = GetBaseDirectory();
            string configPath = Path.Combine(baseDirectory, "GtaMpClient.ini");

            _logger = new FileLogger(Path.Combine(baseDirectory, "GtaMpClient.log"));
            _clock = new StopwatchClock();

            ClientConfig config;
            try
            {
                ClientConfig.SaveDefault(configPath);
                config = ClientConfig.Load(configPath);
            }
            catch (Exception ex)
            {
                _logger.Log("Could not load config, using defaults: " + ex.Message);
                config = new ClientConfig();
            }

            _config = config;
            _gameEnvironment = new ShvdnGameEnvironment(_config.GameVersion, _logger.Log);
            _playerSource = new ShvdnPlayerSource(_logger.Log);
            _pedSpawner = new ShvdnPedSpawner(_config.RemotePedModel, _logger.Log);
            _vehicleSpawner = new ShvdnVehicleSpawner(_logger.Log);
            _damageSource = new ShvdnDamageSource();
            _playerDamage = new ShvdnPlayerDamage(_logger.Log);
            _gunfire = new ShvdnGunfire(_config.RemoteGunfire, _logger.Log);
            _worldState = new ShvdnWorldState(_logger.Log);
            _police = new ShvdnPoliceResponse(_logger.Log);
            _chat = new ShvdnChat(_logger.Log);
            _nameplates = new ShvdnNameplates();
            _explosionDetector = new ShvdnExplosionDetector(_logger.Log);
            _overlay = new ShvdnOverlay();

            _session = new ClientSession(
                new ClientSessionOptions
                {
                    DisplayName = _config.PlayerName,
                    GameVersion = _gameEnvironment.GameVersion,
                    StateSendHz = _config.StateSendHz,
                    InterpolationDelaySeconds = _config.InterpolationDelayMs / 1000.0,
                    MaxExtrapolationSeconds = _config.MaxExtrapolationMs / 1000.0
                },
                _clock,
                SendPacket);

            _session.Log += _logger.Log;
            _session.HandshakeCompleted += OnHandshakeCompleted;
            _session.RemotePlayerLeft += OnRemotePlayerLeft;
            _session.ConnectionClosed += OnConnectionClosed;
            _session.DamageReceived += OnDamageReceived;
            _session.WorldStateReceived += OnWorldStateReceived;
            _session.ChatReceived += OnChatReceived;
            _session.ExplosionReceived += OnExplosionReceived;

            KeyDown += OnKeyDown;

            _net = new LiteNetClient(_config, _clock, _session, _logger.Log);

            _logger.Log("=== GTA V Story Mode Multiplayer starting ===");
            _logger.Log("Config: " + configPath);
            _logger.Log("Game: " + _gameEnvironment.Detail);
            _logger.Log("Server: " + _config.ServerHost + ":" + _config.ServerPort);

            Tick += OnTick;
            Aborted += OnAbort;
            Interval = 0;

            _net.Start();
        }

        private void OnTick(object sender, EventArgs e)
        {
            _net.Poll();

            if (_session.IsHandshaken)
            {
                PlayerState state;
                if (_playerSource.TryGetState(out state))
                {
                    _session.Update(state);
                    SendPendingDamage(state.WeaponHash);
                    SendPendingExplosions();
                }

                UpdateRemotePeds();
                SendWorldStateIfOwner(_clock.NowSeconds);

                if (_config.ShowNameplates)
                {
                    _nameplates.Draw(_peds, _session.Players);
                }
            }

            // Chat draws whether connected or not, so you can still see the prompt.
            string chatMessage = _chat.Update(_clock.NowSeconds);
            if (chatMessage != null)
            {
                _session.SendChat(chatMessage);
                _chat.AddLocalLine(_config.PlayerName, chatMessage);
            }
            else if (_peds.Count > 0)
            {
                RemoveAllPeds();
            }

            DrawOverlay();
        }

        private void OnAbort(object sender, EventArgs e)
        {
            _logger.Log("=== GTA V Story Mode Multiplayer stopping ===");
            _net.Stop();
            RemoveAllPeds();
        }

        private bool SendPacket(byte[] data, PacketDelivery delivery)
        {
            return _net.Send(data, delivery);
        }

        private void UpdateRemotePeds()
        {
            double now = _clock.NowSeconds;
            double interpolationDelay = _config.InterpolationDelayMs / 1000.0;
            double maxExtrapolation = _config.MaxExtrapolationMs / 1000.0;

            foreach (RemotePlayer player in _session.Players.Values)
            {
                if (!player.HasSnapshot)
                {
                    continue;
                }

                PlayerState sampled = player.Sample(now, interpolationDelay, maxExtrapolation);
                if (sampled == null)
                {
                    continue;
                }

                IRemotePed ped = GetOrUpdatePed(player.Id, sampled, now);
                if (ped == null)
                {
                    // No proxy this tick: forget its weapon state so a respawn starts clean.
                    _gunfire.Forget(player.Id);
                    continue;
                }

                UpdateRemoteVehicle(player.Id, ped, sampled, now);
                _gunfire.Update(player.Id, ped.PedHandle, sampled, now);

                // Milestone 7: police hunt this proxy while its player is wanted.
                if (_config.RemotePolice)
                {
                    _police.Update(player.Id, ped.PedHandle, sampled.WantedLevel, now);
                }
                else
                {
                    _police.Forget(player.Id);
                }
            }

            List<ushort> stale = null;
            foreach (ushort playerId in _peds.Keys)
            {
                if (!_session.Players.ContainsKey(playerId))
                {
                    if (stale == null)
                    {
                        stale = new List<ushort>();
                    }

                    stale.Add(playerId);
                }
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    RemovePed(stale[i]);
                }
            }

            // A vehicle whose player left the session is dropped by RemovePed above, but
            // the dictionary can also drift if a player id is reused after a reconnect.
            List<ushort> staleVehicles = null;
            foreach (ushort playerId in _vehicles.Keys)
            {
                if (!_session.Players.ContainsKey(playerId))
                {
                    if (staleVehicles == null)
                    {
                        staleVehicles = new List<ushort>();
                    }

                    staleVehicles.Add(playerId);
                }
            }

            if (staleVehicles != null)
            {
                for (int i = 0; i < staleVehicles.Count; i++)
                {
                    RemovePed(staleVehicles[i]);
                }
            }
        }

        /// <summary>
        /// Returns the ped proxy for this player, spawning one if needed. Null means the
        /// spawn is backing off and should be retried later.
        /// </summary>
        private IRemotePed GetOrUpdatePed(ushort playerId, PlayerState sampled, double now)
        {
            IRemotePed existing;
            if (_peds.TryGetValue(playerId, out existing))
            {
                uint knownModel;
                _pedModels.TryGetValue(playerId, out knownModel);

                // Milestone 3: story mode players can switch character at any time, so a
                // changed model hash means the proxy has to be rebuilt. The vehicle proxy
                // survives this - only the ped is replaced, and it is re-seated next tick.
                if (!existing.IsValid || (sampled.PedModel != 0 && knownModel != sampled.PedModel))
                {
                    _peds.Remove(playerId);
                    if (_seated.Remove(playerId))
                    {
                        existing.SetSeated(false);
                    }

                    _pedSpawner.Delete(existing);
                    _pedModels.Remove(playerId);
                    _nextSpawnAttempt.Remove(playerId);
                    return null;
                }

                existing.Apply(sampled, now);
                return existing;
            }

            double retryAt;
            if (_nextSpawnAttempt.TryGetValue(playerId, out retryAt) && now < retryAt)
            {
                return null;
            }

            IRemotePed spawned = _pedSpawner.TrySpawn(playerId, sampled);
            if (spawned != null)
            {
                _peds[playerId] = spawned;
                _pedModels[playerId] = sampled.PedModel;
                _nextSpawnAttempt.Remove(playerId);
                _spawnFailureLogged.Remove(playerId);
                return spawned;
            }

            _nextSpawnAttempt[playerId] = now + 2.0;
            if (_spawnFailureLogged.Add(playerId))
            {
                _logger.Log(
                    "Could not spawn a remote ped for player " + playerId
                    + "; will retry. Check RemotePedModel in GtaMpClient.ini.");
            }

            return null;
        }

        /// <summary>
        /// Milestone 2: keep one vehicle proxy per remote player, spawn it when they enter
        /// a vehicle and delete it when they get out.
        /// </summary>
        private void UpdateRemoteVehicle(ushort playerId, IRemotePed ped, PlayerState sampled, double now)
        {
            if (!_config.RemoteVehicles)
            {
                RemoveVehicle(playerId, ped, sampled);
                return;
            }

            if (sampled.InVehicle)
            {
                IRemoteVehicle vehicle;
                bool have = _vehicles.TryGetValue(playerId, out vehicle) && vehicle.IsValid;
                if (!have)
                {
                    if (vehicle != null)
                    {
                        _vehicles.Remove(playerId);
                        _vehicleSpawner.Delete(vehicle);
                    }

                    double retryAt;
                    if (_nextVehicleSpawnAttempt.TryGetValue(playerId, out retryAt) && now < retryAt)
                    {
                        return;
                    }

                    IRemoteVehicle spawned = _vehicleSpawner.TrySpawn(sampled);
                    if (spawned == null)
                    {
                        _nextVehicleSpawnAttempt[playerId] = now + 2.0;
                        if (_vehicleFailureLogged.Add(playerId))
                        {
                            _logger.Log(
                                "Could not spawn the remote vehicle for player " + playerId
                                + "; will retry.");
                        }

                        return;
                    }

                    _vehicles[playerId] = spawned;
                    _nextVehicleSpawnAttempt.Remove(playerId);
                    _vehicleFailureLogged.Remove(playerId);
                    vehicle = spawned;
                }

                if (_seated.Add(playerId))
                {
                    vehicle.Seat(ped, sampled.SeatIndex);
                    ped.SetSeated(true);
                }

                vehicle.Apply(sampled);
                return;
            }

            RemoveVehicle(playerId, ped, sampled);
        }

        private void RemoveVehicle(ushort playerId, IRemotePed ped, PlayerState sampled)
        {
            IRemoteVehicle vehicle;
            if (_vehicles.TryGetValue(playerId, out vehicle))
            {
                _vehicles.Remove(playerId);
                _vehicleSpawner.Delete(vehicle);
            }

            if (_seated.Remove(playerId))
            {
                ped.SetSeated(false);
                if (sampled != null)
                {
                    ped.Apply(sampled, _clock.NowSeconds);
                }
            }

            _nextVehicleSpawnAttempt.Remove(playerId);
            _vehicleFailureLogged.Remove(playerId);
        }

        private void OnHandshakeCompleted(HandshakeResponse response)
        {
            if (response.Accepted)
            {
                Notify("GTA MP: connected as player " + response.PlayerId + " (" + _gameEnvironment.GameVersion + ")");
            }
            else
            {
                Notify("GTA MP: rejected - " + response.Reason);
            }
        }

        private void OnRemotePlayerLeft(ushort playerId, string reason)
        {
            RemovePed(playerId);
        }

        /// <summary>
        /// Milestone 4. Another player reports having hit the local player. Applying it
        /// here subtracts from our own health, and our next state packet broadcasts the
        /// result - so death, ragdoll and the health bar all follow from our own client.
        /// </summary>
        private void OnDamageReceived(ushort fromPlayerId, uint weaponHash, int amount)
        {
            bool applied = _playerDamage.Apply(amount, weaponHash);
            if (!applied)
            {
                _logger.Log(
                    "Ignored " + amount + " damage from player " + fromPlayerId
                    + " (dead, in a cutscene, or arriving too fast).");
            }
        }

        /// <summary>
        /// Milestone 4. Report every hit the local player landed this tick.
        /// </summary>
        private void SendPendingDamage(uint localWeaponHash)
        {
            List<OutgoingDamage> hits = _damageSource.Collect(_peds, localWeaponHash);
            if (hits == null || hits.Count == 0)
            {
                return;
            }

            for (int i = 0; i < hits.Count; i++)
            {
                _session.SendDamage(hits[i].VictimPlayerId, hits[i].WeaponHash, hits[i].Amount);
            }
        }

        /// <summary>
        /// Milestone 6. Whoever joined first owns the shared clock and weather, so a
        /// session can never end up with two clients broadcasting different weather.
        /// </summary>
        private bool IsWorldOwner()
        {
            if (!_session.IsHandshaken || !_config.RemoteWorld)
            {
                return false;
            }

            ushort mine = _session.LocalPlayerId;
            foreach (ushort id in _session.Players.Keys)
            {
                if (id < mine)
                {
                    return false;
                }
            }

            return true;
        }

        private void SendWorldStateIfOwner(double now)
        {
            if (!IsWorldOwner())
            {
                return;
            }

            if (now < _nextWorldSend)
            {
                return;
            }

            _nextWorldSend = now + WorldSendInterval;
            int minuteOfDay;
            byte weatherId;
            _worldState.Read(out minuteOfDay, out weatherId);
            _session.SendWorldState(minuteOfDay, weatherId);
        }

        private void OnWorldStateReceived(WorldStatePacket world)
        {
            if (!_config.RemoteWorld)
            {
                return;
            }

            // The owner's own broadcast loops back to them; applying it is harmless but
            // pointless, so skip it and leave the local clock running.
            if (IsWorldOwner())
            {
                return;
            }

            _worldState.Apply(world.MinuteOfDay, world.WeatherId);
        }

        private void OnChatReceived(ChatPacket chat)
        {
            RemotePlayer sender;
            string name = _session.Players.TryGetValue(chat.PlayerId, out sender)
                ? sender.DisplayName
                : "Player " + chat.PlayerId;

            _chat.AddLine(name, chat.Message);
        }

        private void OnExplosionReceived(ExplosionPacket explosion)
        {
            if (!_config.RemoteExplosions)
            {
                return;
            }

            try
            {
                // Zero damage scale: the sender's world is the only one that decided what
                // the blast actually hurt, so this is seen and heard but never hits twice.
                Function.Call(Hash.ADD_EXPLOSION,
                    explosion.Position.X, explosion.Position.Y, explosion.Position.Z,
                    explosion.ExplosionType, 0f, true, false, 0f);
            }
            catch
            {
                // Cosmetic; never break the tick on a replayed effect.
            }
        }

        /// <summary>
        /// Milestone 8. Share explosions this world produced, so other players see the
        /// car you blew up instead of just hearing about it afterwards.
        /// </summary>
        private void SendPendingExplosions()
        {
            if (!_config.RemoteExplosions)
            {
                return;
            }

            List<ExplosionPacket> explosions = _explosionDetector.Collect();
            if (explosions == null)
            {
                return;
            }

            for (int i = 0; i < explosions.Count; i++)
            {
                _session.SendExplosion(explosions[i].ExplosionType, explosions[i].Position);
            }
        }

        private void OnKeyDown(object sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.T && !_chat.IsTyping)
            {
                _chat.Open();
            }
        }

        private void OnConnectionClosed(string reason)
        {
            RemoveAllPeds();
            Notify("GTA MP: " + reason);
        }

        private void RemovePed(ushort playerId)
        {
            IRemotePed ped;
            if (_peds.TryGetValue(playerId, out ped))
            {
                _peds.Remove(playerId);
                RemoveVehicle(playerId, ped, null);
                _pedSpawner.Delete(ped);
            }

            _gunfire.Forget(playerId);
            _police.Forget(playerId);
            _pedModels.Remove(playerId);
            _nextSpawnAttempt.Remove(playerId);
            _spawnFailureLogged.Remove(playerId);
        }

        private void RemoveAllPeds()
        {
            if (_peds.Count == 0)
            {
                return;
            }

            List<ushort> ids = new List<ushort>(_peds.Keys);
            for (int i = 0; i < ids.Count; i++)
            {
                RemovePed(ids[i]);
            }

            _nextSpawnAttempt.Clear();
            _spawnFailureLogged.Clear();
            _pedModels.Clear();
        }

        private void DrawOverlay()
        {
            if (!_config.ShowDebugOverlay)
            {
                return;
            }

            List<string> lines = new List<string>();
            string status = _session.IsHandshaken
                ? "connected"
                : (_session.IsRejected ? "rejected" : "connecting...");

            lines.Add("GTA V Story MP | " + status);
            lines.Add("Server: " + _config.ServerHost + ":" + _config.ServerPort);
            lines.Add("Game: " + _gameEnvironment.GameVersion + " | Name: " + _config.PlayerName);
            lines.Add(
                "Ping: " + _session.PingMs.ToString("0", CultureInfo.InvariantCulture) + " ms"
                + " | Loss: " + _session.PacketLossPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            lines.Add("Players: " + _session.ConnectedPlayerCount + " | Remote peds: " + _peds.Count
                + " | Cars: " + _vehicles.Count);

            foreach (RemotePlayer player in _session.Players.Values)
            {
                string name = string.IsNullOrEmpty(player.DisplayName) ? "?" : player.DisplayName;
                lines.Add("  #" + player.Id + " " + name + " (" + player.GameVersion + ")");
            }

            _overlay.Draw(lines);
        }

        private void Notify(string message)
        {
            _logger.Log(message);
            try
            {
                GTA.UI.Notification.PostTicker(message, false, false);
            }
            catch
            {
                // Notifications are cosmetic; never let them break the tick.
            }
        }

        private static string GetBaseDirectory()
        {
            try
            {
                string location = typeof(MultiplayerScript).Assembly.Location;
                if (!string.IsNullOrEmpty(location))
                {
                    string directory = Path.GetDirectoryName(location);
                    if (!string.IsNullOrEmpty(directory))
                    {
                        return directory;
                    }
                }
            }
            catch
            {
                // Fall through.
            }

            return AppDomain.CurrentDomain.BaseDirectory ?? ".";
        }
    }
}
