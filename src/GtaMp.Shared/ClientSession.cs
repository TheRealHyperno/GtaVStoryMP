using System;
using System.Collections.Generic;

namespace GtaMp.Shared
{
    public sealed class ClientSessionOptions
    {
        public string DisplayName = "Player";
        public GameVersionKind GameVersion = GameVersionKind.Legacy;
        public ushort ProtocolVersion = Protocol.Version;
        public double StateSendHz = Protocol.DefaultStateSendHz;
        public double PingIntervalSeconds = Protocol.DefaultPingIntervalSeconds;
        public double PacketLossWindowSeconds = Protocol.DefaultPacketLossWindowSeconds;
        public double InterpolationDelaySeconds = Protocol.DefaultInterpolationDelaySeconds;
        public double MaxExtrapolationSeconds = Protocol.DefaultMaxExtrapolationSeconds;
    }

    /// <summary>
    /// Transport-independent client protocol state machine.
    ///
    /// LiteNetLib only calls OnConnected/OnDisconnected/OnPacket and supplies a Send
    /// callback. Everything else (handshake, 25 Hz state scheduling, ping, player list,
    /// interpolation buffer, loss accounting) is testable without a game or a network.
    /// </summary>
    public sealed class ClientSession
    {
        private readonly ClientSessionOptions _options;
        private readonly IClock _clock;
        private readonly Func<byte[], PacketDelivery, bool> _send;
        private readonly Dictionary<ushort, RemotePlayer> _players = new Dictionary<ushort, RemotePlayer>();
        private readonly PingTracker _ping = new PingTracker();
        private ushort _sequence;
        private double _lastStateSent = double.NegativeInfinity;
        private double _lastPingSent = double.NegativeInfinity;

        public ClientSession(ClientSessionOptions options, IClock clock, Func<byte[], PacketDelivery, bool> send)
        {
            _options = options ?? new ClientSessionOptions();
            _clock = clock ?? new StopwatchClock();
            _send = send;

            if (_options.StateSendHz <= 0.0)
            {
                _options.StateSendHz = Protocol.DefaultStateSendHz;
            }

            if (_options.PacketLossWindowSeconds <= 0.0)
            {
                _options.PacketLossWindowSeconds = Protocol.DefaultPacketLossWindowSeconds;
            }
        }

        public event Action<HandshakeResponse> HandshakeCompleted;

        public event Action<RemotePlayer> RemotePlayerJoined;

        public event Action<ushort, string> RemotePlayerLeft;

        public event Action<RemotePlayer, PlayerState> RemoteStateReceived;

        /// <summary>
        /// Milestone 4. Raised when another player reports having damaged the local
        /// player. The receiver decides whether to apply it.
        /// </summary>
        public event Action<ushort, uint, int> DamageReceived;

        public event Action<string> ConnectionClosed;

        /// <summary>
        /// Milestone 6. Raised when the current world owner reports time and weather.
        /// Raised for the owner's own packet too, which the script simply ignores.
        /// </summary>
        public event Action<WorldStatePacket> WorldStateReceived;

        /// <summary>Milestone 8. Chat from another player.</summary>
        public event Action<ChatPacket> ChatReceived;

        /// <summary>Milestone 8. An explosion in another player's world.</summary>
        public event Action<ExplosionPacket> ExplosionReceived;

        public event Action<string> Log;

        public ushort LocalPlayerId { get; private set; }

        public bool IsHandshaken { get; private set; }

        public bool IsRejected { get; private set; }

        public bool HandshakeSent { get; private set; }

        public string LastError { get; private set; }

        public ClientSessionOptions Options
        {
            get { return _options; }
        }

        public IReadOnlyDictionary<ushort, RemotePlayer> Players
        {
            get { return _players; }
        }

        public double PingMs
        {
            get { return _ping.AverageRttMs; }
        }

        public double PacketLossPercent
        {
            get
            {
                int count = 0;
                double total = 0.0;
                foreach (RemotePlayer player in _players.Values)
                {
                    if (player.Loss.Received > 0)
                    {
                        total += player.Loss.LossPercent;
                        count++;
                    }
                }

                return count == 0 ? 0.0 : total / count;
            }
        }

        public int ConnectedPlayerCount
        {
            get { return _players.Count + (IsHandshaken ? 1 : 0); }
        }

        public void OnConnected()
        {
            ResetForConnect();

            HandshakeRequest request = new HandshakeRequest
            {
                ProtocolVersion = _options.ProtocolVersion,
                GameVersion = _options.GameVersion,
                DisplayName = _options.DisplayName
            };

            HandshakeSent = Send(PacketCodec.EncodeHandshakeRequest(request), PacketDelivery.ReliableOrdered);
            if (!HandshakeSent)
            {
                LastError = "Could not send handshake";
                LogMessage(LastError);
            }
        }

        public void OnDisconnected()
        {
            bool wasConnected = IsHandshaken || _players.Count > 0;
            IsHandshaken = false;
            HandshakeSent = false;
            ClearPlayers("Disconnected");

            if (wasConnected)
            {
                Action<string> handler = ConnectionClosed;
                if (handler != null)
                {
                    handler("Disconnected from server");
                }
            }
        }

        public void OnPacket(byte[] data)
        {
            if (data == null || data.Length == 0 || data.Length > Protocol.MaxPacketBytes)
            {
                return;
            }

            try
            {
                PacketType type;
                if (!PacketCodec.TryGetType(data, out type))
                {
                    return;
                }

                switch (type)
                {
                    case PacketType.HandshakeResponse:
                        HandleHandshakeResponse(data);
                        break;

                    case PacketType.PlayerJoined:
                        HandlePlayerJoined(data);
                        break;

                    case PacketType.PlayerLeft:
                        HandlePlayerLeft(data);
                        break;

                    case PacketType.StateUpdate:
                        HandleStateUpdate(data);
                        break;

                    case PacketType.Ping:
                        HandlePing(data);
                        break;

                    case PacketType.Pong:
                        HandlePong(data);
                        break;

                    case PacketType.Damage:
                        HandleDamage(data);
                        break;

                    case PacketType.WorldState:
                        HandleWorldState(data);
                        break;

                    case PacketType.Explosion:
                        HandleExplosion(data);
                        break;

                    case PacketType.Chat:
                        HandleChat(data);
                        break;

                    default:
                        break;
                }
            }
            catch (Exception ex)
            {
                LogMessage("Packet handling error: " + ex.Message);
            }
        }

        /// <summary>
        /// Sends the local state at the configured rate and a ping once per interval.
        /// The state object is serialized immediately, so the caller may reuse it.
        /// </summary>
        public void Update(PlayerState localState)
        {
            if (!IsHandshaken || localState == null)
            {
                return;
            }

            double now = _clock.NowSeconds;

            double stateInterval = 1.0 / _options.StateSendHz;
            if (now - _lastStateSent >= stateInterval)
            {
                _sequence++;
                localState.Sequence = _sequence;

                StateUpdate update = new StateUpdate
                {
                    PlayerId = LocalPlayerId,
                    State = localState
                };

                Send(PacketCodec.EncodeStateUpdate(update), PacketDelivery.UnreliableSequenced);
                _lastStateSent = now;
            }

            double pingInterval = _options.PingIntervalSeconds > 0.0
                ? _options.PingIntervalSeconds
                : Protocol.DefaultPingIntervalSeconds;

            if (now - _lastPingSent >= pingInterval)
            {
                uint nonce = _ping.BeginPing(now);
                Send(PacketCodec.EncodePing(new PingPacket { Nonce = nonce }), PacketDelivery.ReliableOrdered);
                _lastPingSent = now;
            }
        }

        private void HandleHandshakeResponse(byte[] data)
        {
            HandshakeResponse response;
            if (!PacketCodec.TryDecodeHandshakeResponse(data, out response))
            {
                LogMessage("Malformed handshake response");
                return;
            }

            if (response.Accepted)
            {
                LocalPlayerId = response.PlayerId;
                IsHandshaken = true;
                IsRejected = false;
                LastError = string.Empty;
                LogMessage("Handshake accepted as player " + LocalPlayerId);
            }
            else
            {
                IsHandshaken = false;
                IsRejected = true;
                LastError = string.IsNullOrEmpty(response.Reason) ? "Rejected by server" : response.Reason;
                LogMessage("Handshake rejected: " + LastError);
            }

            Action<HandshakeResponse> handler = HandshakeCompleted;
            if (handler != null)
            {
                handler(response);
            }
        }

        private void HandlePlayerJoined(byte[] data)
        {
            if (!IsHandshaken)
            {
                return;
            }

            PlayerJoined joined;
            if (!PacketCodec.TryDecodePlayerJoined(data, out joined))
            {
                LogMessage("Malformed player-joined packet");
                return;
            }

            if (joined.PlayerId == LocalPlayerId)
            {
                return;
            }

            RemotePlayer player;
            if (_players.TryGetValue(joined.PlayerId, out player))
            {
                player.DisplayName = joined.DisplayName;
                player.GameVersion = joined.GameVersion;
                return;
            }

            player = new RemotePlayer(
                joined.PlayerId,
                joined.DisplayName,
                joined.GameVersion,
                _options.PacketLossWindowSeconds);
            _players[joined.PlayerId] = player;

            LogMessage("Player " + joined.PlayerId + " '" + joined.DisplayName + "' joined (" + joined.GameVersion + ")");

            Action<RemotePlayer> handler = RemotePlayerJoined;
            if (handler != null)
            {
                handler(player);
            }
        }

        private void HandlePlayerLeft(byte[] data)
        {
            PlayerLeft left;
            if (!PacketCodec.TryDecodePlayerLeft(data, out left))
            {
                LogMessage("Malformed player-left packet");
                return;
            }

            RemotePlayer removed;
            if (!_players.TryGetValue(left.PlayerId, out removed))
            {
                return;
            }

            _players.Remove(left.PlayerId);
            LogMessage("Player " + left.PlayerId + " left: " + left.Reason);

            Action<ushort, string> handler = RemotePlayerLeft;
            if (handler != null)
            {
                handler(left.PlayerId, left.Reason);
            }
        }

        private void HandleStateUpdate(byte[] data)
        {
            if (!IsHandshaken)
            {
                return;
            }

            StateUpdate update;
            if (!PacketCodec.TryDecodeStateUpdate(data, out update))
            {
                return;
            }

            if (update.PlayerId == LocalPlayerId || update.State == null)
            {
                return;
            }

            RemotePlayer player;
            if (!_players.TryGetValue(update.PlayerId, out player))
            {
                // State can arrive on the unreliable channel before the reliable
                // PlayerJoined message. Create a placeholder and fill in the name later.
                player = new RemotePlayer(
                    update.PlayerId,
                    string.Empty,
                    GameVersionKind.Unknown,
                    _options.PacketLossWindowSeconds);
                _players[update.PlayerId] = player;
            }

            player.OnState(update.State, _clock.NowSeconds);

            Action<RemotePlayer, PlayerState> handler = RemoteStateReceived;
            if (handler != null)
            {
                handler(player, update.State);
            }
        }

        private void HandlePing(byte[] data)
        {
            PingPacket ping;
            if (!PacketCodec.TryDecodePing(data, out ping))
            {
                return;
            }

            Send(PacketCodec.EncodePong(new PongPacket { Nonce = ping.Nonce }), PacketDelivery.ReliableOrdered);
        }

        private void HandlePong(byte[] data)
        {
            PongPacket pong;
            if (!PacketCodec.TryDecodePong(data, out pong))
            {
                return;
            }

            _ping.OnPong(pong.Nonce, _clock.NowSeconds);
        }

        /// <summary>
        /// Milestone 4. Report a hit the local player landed on a remote player. Reliable
        /// ordered, because losing a hit would be far more noticeable than receiving one
        /// a few milliseconds late. No-op when not handshaken.
        /// </summary>
        public void SendDamage(ushort victimPlayerId, uint weaponHash, int amount)
        {
            if (!IsHandshaken || victimPlayerId == LocalPlayerId || amount <= 0)
            {
                return;
            }

            if (amount > Protocol.MaxDamagePerHit)
            {
                amount = Protocol.MaxDamagePerHit;
            }

            DamagePacket packet = new DamagePacket
            {
                VictimPlayerId = victimPlayerId,
                WeaponHash = weaponHash,
                Amount = (ushort)amount
            };

            Send(PacketCodec.EncodeDamage(packet), PacketDelivery.ReliableOrdered);
        }

        /// <summary>
        /// Milestone 6. Broadcast the shared time and weather. Called only by the current
        /// world owner; the server relays it to everybody else.
        /// </summary>
        public void SendWorldState(int minuteOfDay, byte weatherId)
        {
            if (!IsHandshaken)
            {
                return;
            }

            if (minuteOfDay < 0)
            {
                minuteOfDay = 0;
            }

            if (minuteOfDay > 1439)
            {
                minuteOfDay = 1439;
            }

            WorldStatePacket packet = new WorldStatePacket
            {
                MinuteOfDay = (ushort)minuteOfDay,
                WeatherId = weatherId
            };

            Send(PacketCodec.EncodeWorldState(packet), PacketDelivery.ReliableOrdered);
        }

        private void HandleWorldState(byte[] data)
        {
            WorldStatePacket world;
            if (!PacketCodec.TryDecodeWorldState(data, out world))
            {
                LogMessage("Malformed world state packet");
                return;
            }

            Action<WorldStatePacket> handler = WorldStateReceived;
            if (handler != null)
            {
                handler(world);
            }
        }

        /// <summary>
        /// Milestone 8. Say something in chat. Reliable ordered - losing a line is far
        /// more annoying than it arriving late. No-op when not handshaken or empty.
        /// </summary>
        public void SendChat(string message)
        {
            if (!IsHandshaken || string.IsNullOrEmpty(message))
            {
                return;
            }

            message = message.Trim();
            if (message.Length == 0)
            {
                return;
            }

            Send(PacketCodec.EncodeChat(new ChatPacket
            {
                PlayerId = LocalPlayerId,
                Message = message
            }), PacketDelivery.ReliableOrdered);
        }

        /// <summary>
        /// Milestone 8. Broadcast an explosion from this world. Zero damage on replay,
        /// so the sender's own world remains the only one that actually hurts.
        /// </summary>
        public void SendExplosion(byte explosionType, Vec3 position)
        {
            if (!IsHandshaken)
            {
                return;
            }

            Send(PacketCodec.EncodeExplosion(new ExplosionPacket
            {
                ExplosionType = explosionType,
                Position = position
            }), PacketDelivery.ReliableOrdered);
        }

        private void HandleChat(byte[] data)
        {
            ChatPacket chat;
            if (!PacketCodec.TryDecodeChat(data, out chat))
            {
                LogMessage("Malformed chat packet");
                return;
            }

            Action<ChatPacket> handler = ChatReceived;
            if (handler != null)
            {
                handler(chat);
            }
        }

        private void HandleExplosion(byte[] data)
        {
            ExplosionPacket explosion;
            if (!PacketCodec.TryDecodeExplosion(data, out explosion))
            {
                LogMessage("Malformed explosion packet");
                return;
            }

            Action<ExplosionPacket> handler = ExplosionReceived;
            if (handler != null)
            {
                handler(explosion);
            }
        }

        private void HandleDamage(byte[] data)
        {
            DamagePacket damage;
            if (!PacketCodec.TryDecodeDamage(data, out damage))
            {
                LogMessage("Malformed damage packet");
                return;
            }

            if (damage.VictimPlayerId != LocalPlayerId)
            {
                LogMessage(
                    "Damage packet was addressed to player " + damage.VictimPlayerId
                    + " but this client is " + LocalPlayerId + "; ignored");
                return;
            }

            Action<ushort, uint, int> handler = DamageReceived;
            if (handler != null)
            {
                handler(damage.VictimPlayerId, damage.WeaponHash, damage.Amount);
            }
        }

        private void ResetForConnect()
        {
            ClearPlayers("Reconnecting");
            _ping.Reset();
            _sequence = 0;
            _lastStateSent = double.NegativeInfinity;
            _lastPingSent = double.NegativeInfinity;
            LocalPlayerId = 0;
            IsHandshaken = false;
            IsRejected = false;
            HandshakeSent = false;
            LastError = string.Empty;
        }

        private void ClearPlayers(string reason)
        {
            if (_players.Count == 0)
            {
                return;
            }

            List<ushort> ids = new List<ushort>(_players.Keys);
            _players.Clear();

            Action<ushort, string> handler = RemotePlayerLeft;
            if (handler != null)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    handler(ids[i], reason);
                }
            }
        }

        private bool Send(byte[] data, PacketDelivery delivery)
        {
            if (_send == null)
            {
                return false;
            }

            try
            {
                return _send(data, delivery);
            }
            catch (Exception ex)
            {
                LogMessage("Send error: " + ex.Message);
                return false;
            }
        }

        private void LogMessage(string message)
        {
            Action<string> handler = Log;
            if (handler != null)
            {
                handler(message);
            }
        }
    }
}
