using System;
using System.Collections.Generic;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class ServerCoreTests
    {
        [Fact]
        public void AcceptsHandshakeAndLogsGameVersion()
        {
            List<string> logs = new List<string>();
            ServerCore server = CreateServer(logs);
            server.OnConnected(1, 0.0);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                Handshake("Alice", GameVersionKind.Enhanced),
                0.1);

            HandshakeResponse response = DecodeHandshakeResponse(messages);
            Assert.NotNull(response);
            Assert.True(response.Accepted);
            Assert.Equal((ushort)1, response.PlayerId);
            Assert.Equal(1, server.PlayerCount);
            Assert.Contains(logs, line => line.Contains("Alice") && line.Contains("Enhanced"));
        }

        [Fact]
        public void RejectsProtocolMismatch()
        {
            List<string> logs = new List<string>();
            ServerCore server = CreateServer(logs);
            server.OnConnected(1, 0.0);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                Handshake("Alice", GameVersionKind.Legacy, (ushort)(Protocol.Version + 1)),
                0.1);

            HandshakeResponse response = DecodeHandshakeResponse(messages);
            Assert.NotNull(response);
            Assert.False(response.Accepted);
            Assert.Contains("Protocol mismatch", response.Reason);
            Assert.True(messages[0].CloseConnection);
            Assert.Equal(0, server.PlayerCount);
            Assert.Contains(
                logs,
                line => line.Contains("Protocol mismatch") && line.Contains("Legacy"));
        }

        [Fact]
        public void RejectsWhenServerIsFull()
        {
            ServerCore server = CreateServer(null, maxPlayers: 1);
            server.OnConnected(1, 0.0);
            server.OnConnected(2, 0.0);

            Assert.True(DecodeHandshakeResponse(server.HandlePacket(1, Handshake("A", GameVersionKind.Legacy), 0.1)).Accepted);

            HandshakeResponse second = DecodeHandshakeResponse(
                server.HandlePacket(2, Handshake("B", GameVersionKind.Legacy), 0.1));
            Assert.NotNull(second);
            Assert.False(second.Accepted);
            Assert.Contains("full", second.Reason);
            Assert.Equal(1, server.PlayerCount);
        }

        [Fact]
        public void RejectsStateBeforeHandshake()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 1, State = TestData.State() }),
                0.1);

            HandshakeResponse response = DecodeHandshakeResponse(messages);
            Assert.NotNull(response);
            Assert.False(response.Accepted);
            Assert.Contains("Handshake", response.Reason);
        }

        [Fact]
        public void SendsExistingPlayersToNewPlayerAndNewPlayerToExisting()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            server.HandlePacket(1, Handshake("Alice", GameVersionKind.Legacy), 0.1);

            server.OnConnected(2, 0.2);
            IReadOnlyList<OutboundMessage> secondMessages = server.HandlePacket(
                2,
                Handshake("Bob", GameVersionKind.Enhanced),
                0.3);

            PlayerJoined joinedForSecond = DecodePlayerJoined(secondMessages);
            Assert.NotNull(joinedForSecond);
            Assert.Equal((ushort)1, joinedForSecond.PlayerId);
            Assert.Equal("Alice", joinedForSecond.DisplayName);

            // The new player's join is also broadcast to the first connection.
            // (It was returned in the same call, targeted at connection 1.)
            bool sawJoinForFirst = false;
            for (int i = 0; i < secondMessages.Count; i++)
            {
                PlayerJoined joined;
                if (secondMessages[i].ConnectionId == 1
                    && secondMessages[i].Data != null
                    && PacketCodec.TryDecodePlayerJoined(secondMessages[i].Data, out joined)
                    && joined.PlayerId == 2)
                {
                    sawJoinForFirst = true;
                }
            }

            Assert.True(sawJoinForFirst);
        }

        [Fact]
        public void RelaysStateOnlyToOtherPlayers()
        {
            ServerCore server = CreateServer(null);
            HandshakeBoth(server);

            PlayerState state = TestData.State(sequence: 77, x: 123f, y: 45f, z: 6f);
            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 1, State = state }),
                1.0);

            Assert.Single(messages);
            Assert.Equal(2, messages[0].ConnectionId);
            Assert.Equal(PacketDelivery.UnreliableSequenced, messages[0].Delivery);

            StateUpdate relayed;
            Assert.True(PacketCodec.TryDecodeStateUpdate(messages[0].Data, out relayed));
            Assert.Equal((ushort)1, relayed.PlayerId);
            Assert.Equal((ushort)77, relayed.State.Sequence);
            Assert.InRange(relayed.State.Position.X, 122.9f, 123.1f);
        }

        [Fact]
        public void RejectsStateForAnotherPlayer()
        {
            List<string> logs = new List<string>();
            ServerCore server = CreateServer(logs);
            HandshakeBoth(server);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 2, State = TestData.State() }),
                1.0);

            Assert.Empty(messages);
            Assert.Contains(logs, line => line.Contains("tried to send state"));
        }

        [Fact]
        public void DisconnectNotifiesRemainingPlayers()
        {
            ServerCore server = CreateServer(null);
            HandshakeBoth(server);

            IReadOnlyList<OutboundMessage> messages = server.OnDisconnected(1, 2.0);

            Assert.Single(messages);
            Assert.Equal(2, messages[0].ConnectionId);
            PlayerLeft left;
            Assert.True(PacketCodec.TryDecodePlayerLeft(messages[0].Data, out left));
            Assert.Equal((ushort)1, left.PlayerId);
            Assert.Equal(1, server.PlayerCount);
        }

        [Fact]
        public void StateTimeoutDisconnectsPlayerAndNotifiesOthers()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            server.HandlePacket(1, Handshake("Alice", GameVersionKind.Legacy), 0.0);
            server.OnConnected(2, 5.0);
            server.HandlePacket(2, Handshake("Bob", GameVersionKind.Legacy), 5.0);

            IReadOnlyList<OutboundMessage> messages = server.Tick(10.5);

            bool sawLeft = false;
            bool sawClose = false;
            for (int i = 0; i < messages.Count; i++)
            {
                if (messages[i].ConnectionId == 2 && messages[i].Data != null)
                {
                    PlayerLeft left;
                    if (PacketCodec.TryDecodePlayerLeft(messages[i].Data, out left) && left.PlayerId == 1)
                    {
                        sawLeft = true;
                    }
                }

                if (messages[i].ConnectionId == 1 && messages[i].CloseConnection)
                {
                    sawClose = true;
                }
            }

            Assert.True(sawLeft);
            Assert.True(sawClose);
            Assert.Equal(1, server.PlayerCount);
        }

        [Fact]
        public void HandshakeTimeoutClosesConnection()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);

            IReadOnlyList<OutboundMessage> messages = server.Tick(6.0);

            Assert.Single(messages);
            Assert.True(messages[0].CloseConnection);
            Assert.Null(messages[0].Data);
            Assert.Equal(0, server.PlayerCount);
        }

        [Fact]
        public void DuplicateHandshakeIsIgnored()
        {
            List<string> logs = new List<string>();
            ServerCore server = CreateServer(logs);
            server.OnConnected(1, 0.0);
            server.HandlePacket(1, Handshake("Alice", GameVersionKind.Legacy), 0.1);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                Handshake("Alice", GameVersionKind.Legacy),
                0.2);

            Assert.Empty(messages);
            Assert.Contains(logs, line => line.Contains("duplicate handshake"));
        }

        [Fact]
        public void PingGetsPong()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            server.HandlePacket(1, Handshake("Alice", GameVersionKind.Legacy), 0.1);

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(
                1,
                PacketCodec.EncodePing(new PingPacket { Nonce = 42 }),
                0.2);

            Assert.Single(messages);
            PongPacket pong;
            Assert.True(PacketCodec.TryDecodePong(messages[0].Data, out pong));
            Assert.Equal(42u, pong.Nonce);
        }

        [Fact]
        public void RejectsEmptyName()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);

            HandshakeResponse response = DecodeHandshakeResponse(
                server.HandlePacket(1, Handshake("   ", GameVersionKind.Legacy), 0.1));

            Assert.NotNull(response);
            Assert.False(response.Accepted);
            Assert.Contains("Empty", response.Reason);
        }

        [Fact]
        public void DamageIsRoutedToTheVictimOnly()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            server.OnConnected(2, 0.0);
            server.OnConnected(3, 0.0);
            HandshakeBoth(server);

            byte[] packet = PacketCodec.EncodeDamage(new DamagePacket
            {
                VictimPlayerId = 2,
                WeaponHash = 0x1B06D571,
                Amount = 30
            });

            IReadOnlyList<OutboundMessage> messages = server.HandlePacket(1, packet, 1.0);

            // Player 2 is the victim; player 3 must not be copied on the hit.
            Assert.Equal(1, messages.Count);
            Assert.Equal(2, messages[0].ConnectionId);
            Assert.False(messages[0].CloseConnection);
            Assert.Equal(PacketDelivery.ReliableOrdered, messages[0].Delivery);
        }

        [Fact]
        public void DamageAddressedToYourselfIsDropped()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            HandshakeBoth(server);

            byte[] packet = PacketCodec.EncodeDamage(new DamagePacket
            {
                VictimPlayerId = 1,
                WeaponHash = 0x1B06D571,
                Amount = 30
            });

            Assert.Empty(server.HandlePacket(1, packet, 1.0));
        }

        [Fact]
        public void DamageToAnUnknownPlayerIsDropped()
        {
            ServerCore server = CreateServer(null);
            server.OnConnected(1, 0.0);
            HandshakeBoth(server);

            byte[] packet = PacketCodec.EncodeDamage(new DamagePacket
            {
                VictimPlayerId = 99,
                WeaponHash = 0x1B06D571,
                Amount = 30
            });

            Assert.Empty(server.HandlePacket(1, packet, 1.0));
        }

        private static ServerCore CreateServer(List<string> logs, int maxPlayers = 32)
        {
            ServerCore server = new ServerCore(new ServerOptions
            {
                MaxPlayers = maxPlayers,
                StateTimeoutSeconds = 10.0,
                HandshakeTimeoutSeconds = 5.0
            });

            if (logs != null)
            {
                server.Log = logs.Add;
            }

            return server;
        }

        private static void HandshakeBoth(ServerCore server)
        {
            server.OnConnected(1, 0.0);
            server.HandlePacket(1, Handshake("Alice", GameVersionKind.Legacy), 0.1);
            server.OnConnected(2, 0.1);
            server.HandlePacket(2, Handshake("Bob", GameVersionKind.Enhanced), 0.2);
        }

        private static byte[] Handshake(string name, GameVersionKind gameVersion, ushort protocol = Protocol.Version)
        {
            return PacketCodec.EncodeHandshakeRequest(new HandshakeRequest
            {
                ProtocolVersion = protocol,
                GameVersion = gameVersion,
                DisplayName = name
            });
        }

        private static HandshakeResponse DecodeHandshakeResponse(IReadOnlyList<OutboundMessage> messages)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                HandshakeResponse response;
                if (messages[i].Data != null
                    && PacketCodec.TryDecodeHandshakeResponse(messages[i].Data, out response))
                {
                    return response;
                }
            }

            return null;
        }

        private static PlayerJoined DecodePlayerJoined(IReadOnlyList<OutboundMessage> messages)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                PlayerJoined joined;
                if (messages[i].Data != null
                    && PacketCodec.TryDecodePlayerJoined(messages[i].Data, out joined))
                {
                    return joined;
                }
            }

            return null;
        }
    }
}
