using System;
using System.Collections.Generic;
using System.Text;

namespace GtaMp.Shared
{
    public sealed class ServerOptions
    {
        public int MaxPlayers = 32;
        public ushort ProtocolVersion = Protocol.Version;
        public double HandshakeTimeoutSeconds = 5.0;
        public double StateTimeoutSeconds = 10.0;
    }

    public sealed class PlayerInfo
    {
        public ushort PlayerId;
        public int ConnectionId;
        public string DisplayName;
        public GameVersionKind GameVersion;
        public double ConnectedAt;
        public double LastStateTime;

        public override string ToString()
        {
            return "#" + PlayerId + " '" + DisplayName + "' (" + GameVersion + ")";
        }
    }

    public sealed class OutboundMessage
    {
        public OutboundMessage(int connectionId, byte[] data, PacketDelivery delivery, bool closeConnection)
        {
            ConnectionId = connectionId;
            Data = data;
            Delivery = delivery;
            CloseConnection = closeConnection;
        }

        public int ConnectionId { get; private set; }

        public byte[] Data { get; private set; }

        public PacketDelivery Delivery { get; private set; }

        public bool CloseConnection { get; private set; }
    }

    /// <summary>
    /// Transport-independent server state machine. It owns player IDs, handshake
    /// validation, relay rules, disconnect notifications and timeouts. The LiteNetLib
    /// host only moves bytes in and out, which lets the relay logic be tested without UDP.
    ///
    /// The server is deliberately dumb: each client is authoritative for its own player
    /// state. No entity handles or server-side game objects ever appear on the wire.
    /// </summary>
    public sealed class ServerCore
    {
        private readonly ServerOptions _options;
        private readonly Dictionary<int, ServerConnection> _connections = new Dictionary<int, ServerConnection>();
        private readonly Dictionary<ushort, ServerConnection> _players = new Dictionary<ushort, ServerConnection>();
        private ushort _nextPlayerId = 1;

        public ServerCore(ServerOptions options)
        {
            _options = options ?? new ServerOptions();
            if (_options.MaxPlayers < 1)
            {
                _options.MaxPlayers = 1;
            }

            if (_options.HandshakeTimeoutSeconds <= 0.0)
            {
                _options.HandshakeTimeoutSeconds = 5.0;
            }

            if (_options.StateTimeoutSeconds <= 0.0)
            {
                _options.StateTimeoutSeconds = 10.0;
            }
        }

        public Action<string> Log { get; set; }

        public int PlayerCount
        {
            get { return _players.Count; }
        }

        public IReadOnlyList<PlayerInfo> Players
        {
            get
            {
                List<PlayerInfo> result = new List<PlayerInfo>(_players.Count);
                foreach (ServerConnection connection in _players.Values)
                {
                    result.Add(connection.ToInfo());
                }

                return result;
            }
        }

        public IReadOnlyList<OutboundMessage> OnConnected(int connectionId, double nowSeconds)
        {
            if (_connections.ContainsKey(connectionId))
            {
                return Empty();
            }

            _connections[connectionId] = new ServerConnection(connectionId, nowSeconds);
            LogMessage("Connection " + connectionId + " opened, waiting for handshake");
            return Empty();
        }

        public IReadOnlyList<OutboundMessage> HandlePacket(int connectionId, byte[] data, double nowSeconds)
        {
            ServerConnection connection;
            if (!_connections.TryGetValue(connectionId, out connection))
            {
                LogMessage("Packet from unknown connection " + connectionId);
                return Empty();
            }

            connection.LastPacketTime = nowSeconds;

            if (connection.Rejecting)
            {
                return Empty();
            }

            if (data == null || data.Length == 0 || data.Length > Protocol.MaxPacketBytes)
            {
                LogMessage("Connection " + connectionId + ": invalid packet size");
                return Empty();
            }

            PacketType type;
            if (!PacketCodec.TryGetType(data, out type))
            {
                return Empty();
            }

            if (!connection.Handshaken)
            {
                if (type != PacketType.HandshakeRequest)
                {
                    return Reject(connection, "Handshake required", nowSeconds);
                }

                return HandleHandshake(connection, data, nowSeconds);
            }

            switch (type)
            {
                case PacketType.StateUpdate:
                    return HandleState(connection, data, nowSeconds);

                case PacketType.Damage:
                    return HandleDamage(connection, data, nowSeconds);

                case PacketType.WorldState:
                    return HandleWorldState(connection, data);

                case PacketType.Explosion:
                case PacketType.Chat:
                    return RelayToOthers(connection, data);

                case PacketType.Ping:
                    return HandlePing(connection, data);

                case PacketType.HandshakeRequest:
                    LogMessage("Connection " + connectionId + ": duplicate handshake ignored");
                    return Empty();

                default:
                    LogMessage("Connection " + connectionId + ": unexpected packet " + type);
                    return Empty();
            }
        }

        public IReadOnlyList<OutboundMessage> OnDisconnected(int connectionId, double nowSeconds)
        {
            ServerConnection connection;
            if (!_connections.TryGetValue(connectionId, out connection))
            {
                return Empty();
            }

            List<OutboundMessage> messages = new List<OutboundMessage>();
            RemoveConnection(connection, "Disconnected", messages);
            LogMessage("Connection " + connectionId + " closed");
            return messages;
        }

        /// <summary>
        /// Drives handshake and state timeouts. Call this a few times per second from the
        /// server loop; all times are seconds from the same monotonic clock.
        /// </summary>
        public IReadOnlyList<OutboundMessage> Tick(double nowSeconds)
        {
            List<OutboundMessage> messages = new List<OutboundMessage>();
            List<ServerConnection> snapshot = new List<ServerConnection>(_connections.Values);

            for (int i = 0; i < snapshot.Count; i++)
            {
                ServerConnection connection = snapshot[i];
                if (connection.Rejecting)
                {
                    continue;
                }

                if (!connection.Handshaken)
                {
                    if (nowSeconds - connection.ConnectedAt > _options.HandshakeTimeoutSeconds)
                    {
                        _connections.Remove(connection.ConnectionId);
                        messages.Add(new OutboundMessage(
                            connection.ConnectionId,
                            null,
                            PacketDelivery.ReliableOrdered,
                            true));
                        LogMessage("Connection " + connection.ConnectionId + " handshake timed out");
                    }

                    continue;
                }

                if (nowSeconds - connection.LastStateTime > _options.StateTimeoutSeconds)
                {
                    LogMessage("Player " + connection.PlayerId + " '" + connection.DisplayName + "' timed out");
                    RemoveConnection(connection, "Timeout", messages);
                    messages.Add(new OutboundMessage(
                        connection.ConnectionId,
                        null,
                        PacketDelivery.ReliableOrdered,
                        true));
                }
            }

            return messages;
        }

        public bool TryGetPlayer(int connectionId, out PlayerInfo player)
        {
            ServerConnection connection;
            if (_connections.TryGetValue(connectionId, out connection) && connection.Handshaken)
            {
                player = connection.ToInfo();
                return true;
            }

            player = null;
            return false;
        }

        private IReadOnlyList<OutboundMessage> HandleHandshake(ServerConnection connection, byte[] data, double nowSeconds)
        {
            HandshakeRequest request;
            if (!PacketCodec.TryDecodeHandshakeRequest(data, out request))
            {
                return Reject(connection, "Malformed handshake", nowSeconds);
            }

            // Record the reported version before validation so rejection logs still show
            // which executable (Legacy/Enhanced) attempted to connect.
            connection.GameVersion = request.GameVersion;

            if (request.ProtocolVersion != _options.ProtocolVersion)
            {
                return Reject(
                    connection,
                    "Protocol mismatch: server " + _options.ProtocolVersion + ", client " + request.ProtocolVersion,
                    nowSeconds);
            }

            if (request.GameVersion != GameVersionKind.Legacy && request.GameVersion != GameVersionKind.Enhanced)
            {
                return Reject(connection, "Unknown game version", nowSeconds);
            }

            string name = (request.DisplayName ?? string.Empty).Trim();
            if (name.Length == 0)
            {
                return Reject(connection, "Empty display name", nowSeconds);
            }

            if (Encoding.UTF8.GetByteCount(name) > Protocol.MaxDisplayNameBytes)
            {
                return Reject(connection, "Display name too long", nowSeconds);
            }

            if (_players.Count >= _options.MaxPlayers)
            {
                return Reject(connection, "Server full", nowSeconds);
            }

            ushort playerId = AllocatePlayerId();
            if (playerId == 0)
            {
                return Reject(connection, "No free player IDs", nowSeconds);
            }

            connection.Handshaken = true;
            connection.PlayerId = playerId;
            connection.DisplayName = name;
            connection.GameVersion = request.GameVersion;
            connection.LastStateTime = nowSeconds;
            _players[playerId] = connection;

            LogMessage(
                "Player " + playerId + " '" + name + "' connected (" + request.GameVersion
                + ", protocol " + request.ProtocolVersion + ") from connection " + connection.ConnectionId);

            List<OutboundMessage> messages = new List<OutboundMessage>();

            messages.Add(new OutboundMessage(
                connection.ConnectionId,
                PacketCodec.EncodeHandshakeResponse(new HandshakeResponse
                {
                    Accepted = true,
                    PlayerId = playerId,
                    Reason = string.Empty
                }),
                PacketDelivery.ReliableOrdered,
                false));

            // Tell the new client about everyone already here, then tell everyone else
            // about the new client. Both directions use the reliable control channel.
            foreach (ServerConnection other in _players.Values)
            {
                if (other == connection)
                {
                    continue;
                }

                messages.Add(new OutboundMessage(
                    connection.ConnectionId,
                    PacketCodec.EncodePlayerJoined(new PlayerJoined
                    {
                        PlayerId = other.PlayerId,
                        DisplayName = other.DisplayName,
                        GameVersion = other.GameVersion
                    }),
                    PacketDelivery.ReliableOrdered,
                    false));

                messages.Add(new OutboundMessage(
                    other.ConnectionId,
                    PacketCodec.EncodePlayerJoined(new PlayerJoined
                    {
                        PlayerId = connection.PlayerId,
                        DisplayName = connection.DisplayName,
                        GameVersion = connection.GameVersion
                    }),
                    PacketDelivery.ReliableOrdered,
                    false));
            }

            return messages;
        }

        private IReadOnlyList<OutboundMessage> HandleState(ServerConnection connection, byte[] data, double nowSeconds)
        {
            StateUpdate update;
            if (!PacketCodec.TryDecodeStateUpdate(data, out update) || update.State == null)
            {
                LogMessage("Connection " + connection.ConnectionId + ": malformed state packet");
                return Empty();
            }

            if (update.PlayerId != connection.PlayerId)
            {
                LogMessage(
                    "Connection " + connection.ConnectionId + " tried to send state for player "
                    + update.PlayerId + " (own id " + connection.PlayerId + "); ignored");
                return Empty();
            }

            connection.LastStateTime = nowSeconds;
            connection.LastState = update.State;

            List<OutboundMessage> messages = new List<OutboundMessage>(_players.Count);
            foreach (ServerConnection other in _players.Values)
            {
                if (other == connection || !other.Handshaken)
                {
                    continue;
                }

                messages.Add(new OutboundMessage(
                    other.ConnectionId,
                    data,
                    PacketDelivery.UnreliableSequenced,
                    false));
            }

            return messages;
        }

        /// <summary>
        /// Milestone 4. Forwards a hit to the player it was addressed to. The server does
        /// not judge whether the hit was real; it only checks that the victim exists and
        /// that the sender is not claiming to have damaged themselves.
        /// </summary>
        private IReadOnlyList<OutboundMessage> HandleDamage(ServerConnection connection, byte[] data, double nowSeconds)
        {
            DamagePacket damage;
            if (!PacketCodec.TryDecodeDamage(data, out damage))
            {
                LogMessage("Connection " + connection.ConnectionId + ": malformed damage packet");
                return Empty();
            }

            if (damage.VictimPlayerId == connection.PlayerId)
            {
                return Empty();
            }

            foreach (ServerConnection other in _players.Values)
            {
                if (!other.Handshaken || other.PlayerId != damage.VictimPlayerId)
                {
                    continue;
                }

                return new[]
                {
                    new OutboundMessage(
                        other.ConnectionId,
                        data,
                        PacketDelivery.ReliableOrdered,
                        false)
                };
            }

            return Empty();
        }

        /// <summary>
        /// Milestone 6. Relays the shared clock and weather to every other player. The
        /// sender is skipped, otherwise they would fight their own broadcast.
        /// </summary>
        private IReadOnlyList<OutboundMessage> HandleWorldState(ServerConnection connection, byte[] data)
        {
            WorldStatePacket world;
            if (!PacketCodec.TryDecodeWorldState(data, out world))
            {
                LogMessage("Connection " + connection.ConnectionId + ": malformed world state packet");
                return Empty();
            }

            List<OutboundMessage> messages = new List<OutboundMessage>(_players.Count);
            foreach (ServerConnection other in _players.Values)
            {
                if (other == connection || !other.Handshaken)
                {
                    continue;
                }

                messages.Add(new OutboundMessage(
                    other.ConnectionId,
                    data,
                    PacketDelivery.ReliableOrdered,
                    false));
            }

            return messages;
        }

        /// <summary>
        /// Milestone 8. Explosions and chat are not addressed to anybody - everybody
        /// within earshot should see or read them, so they fan out to all peers.
        /// </summary>
        private IReadOnlyList<OutboundMessage> RelayToOthers(ServerConnection connection, byte[] data)
        {
            List<OutboundMessage> messages = new List<OutboundMessage>(_players.Count);
            foreach (ServerConnection other in _players.Values)
            {
                if (other == connection || !other.Handshaken)
                {
                    continue;
                }

                messages.Add(new OutboundMessage(
                    other.ConnectionId,
                    data,
                    PacketDelivery.ReliableOrdered,
                    false));
            }

            return messages;
        }

        private IReadOnlyList<OutboundMessage> HandlePing(ServerConnection connection, byte[] data)
        {
            PingPacket ping;
            if (!PacketCodec.TryDecodePing(data, out ping))
            {
                return Empty();
            }

            return new[]
            {
                new OutboundMessage(
                    connection.ConnectionId,
                    PacketCodec.EncodePong(new PongPacket { Nonce = ping.Nonce }),
                    PacketDelivery.ReliableOrdered,
                    false)
            };
        }

        private IReadOnlyList<OutboundMessage> Reject(ServerConnection connection, string reason, double nowSeconds)
        {
            connection.Rejecting = true;
            LogMessage(
                "Connection " + connection.ConnectionId + " rejected: " + reason
                + " (game " + connection.GameVersion + ")");

            return new[]
            {
                new OutboundMessage(
                    connection.ConnectionId,
                    PacketCodec.EncodeHandshakeResponse(new HandshakeResponse
                    {
                        Accepted = false,
                        PlayerId = 0,
                        Reason = reason
                    }),
                    PacketDelivery.ReliableOrdered,
                    true)
            };
        }

        private void RemoveConnection(ServerConnection connection, string reason, List<OutboundMessage> messages)
        {
            _connections.Remove(connection.ConnectionId);

            if (!connection.Handshaken)
            {
                return;
            }

            ServerConnection removed;
            if (!_players.TryGetValue(connection.PlayerId, out removed))
            {
                return;
            }

            _players.Remove(connection.PlayerId);

            byte[] packet = PacketCodec.EncodePlayerLeft(new PlayerLeft
            {
                PlayerId = connection.PlayerId,
                Reason = reason
            });

            foreach (ServerConnection other in _players.Values)
            {
                if (!other.Handshaken)
                {
                    continue;
                }

                messages.Add(new OutboundMessage(
                    other.ConnectionId,
                    packet,
                    PacketDelivery.ReliableOrdered,
                    false));
            }
        }

        private ushort AllocatePlayerId()
        {
            for (int attempt = 0; attempt < 65535; attempt++)
            {
                ushort candidate = _nextPlayerId++;
                if (_nextPlayerId == 0)
                {
                    _nextPlayerId = 1;
                }

                if (candidate == 0)
                {
                    continue;
                }

                if (!_players.ContainsKey(candidate))
                {
                    return candidate;
                }
            }

            return 0;
        }

        private void LogMessage(string message)
        {
            Action<string> handler = Log;
            if (handler != null)
            {
                handler(message);
            }
        }

        private static IReadOnlyList<OutboundMessage> Empty()
        {
            return new OutboundMessage[0];
        }

        private sealed class ServerConnection
        {
            public ServerConnection(int connectionId, double nowSeconds)
            {
                ConnectionId = connectionId;
                ConnectedAt = nowSeconds;
                LastPacketTime = nowSeconds;
                LastStateTime = nowSeconds;
            }

            public int ConnectionId;
            public bool Handshaken;
            public bool Rejecting;
            public ushort PlayerId;
            public string DisplayName;
            public GameVersionKind GameVersion;
            public double ConnectedAt;
            public double LastPacketTime;
            public double LastStateTime;
            public PlayerState LastState;

            public PlayerInfo ToInfo()
            {
                return new PlayerInfo
                {
                    PlayerId = PlayerId,
                    ConnectionId = ConnectionId,
                    DisplayName = DisplayName,
                    GameVersion = GameVersion,
                    ConnectedAt = ConnectedAt,
                    LastStateTime = LastStateTime
                };
            }
        }
    }
}
