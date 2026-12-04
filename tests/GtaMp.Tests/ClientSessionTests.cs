using System;
using System.Collections.Generic;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class ClientSessionTests
    {
        [Fact]
        public void OnConnected_SendsHandshake()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);

            session.OnConnected();

            Assert.Single(sent);
            HandshakeRequest request;
            Assert.True(PacketCodec.TryDecodeHandshakeRequest(sent[0].Data, out request));
            Assert.Equal(Protocol.Version, request.ProtocolVersion);
            Assert.Equal(GameVersionKind.Enhanced, request.GameVersion);
            Assert.Equal("Tester", request.DisplayName);
            Assert.True(session.HandshakeSent);
        }

        [Fact]
        public void AcceptsHandshakeResponse()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            HandshakeResponse observed = null;
            session.HandshakeCompleted += response => observed = response;

            session.OnConnected();
            session.OnPacket(Response(true, 7, string.Empty));

            Assert.True(session.IsHandshaken);
            Assert.Equal((ushort)7, session.LocalPlayerId);
            Assert.NotNull(observed);
            Assert.True(observed.Accepted);
        }

        [Fact]
        public void RejectedHandshakeSetsError()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);

            session.OnConnected();
            session.OnPacket(Response(false, 0, "Protocol mismatch"));

            Assert.False(session.IsHandshaken);
            Assert.True(session.IsRejected);
            Assert.Equal("Protocol mismatch", session.LastError);
        }

        [Fact]
        public void TracksJoinedPlayersAndRemoteStates()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);

            clock.NowSeconds = 1.0;
            session.OnPacket(PacketCodec.EncodePlayerJoined(new PlayerJoined
            {
                PlayerId = 2,
                DisplayName = "Bob",
                GameVersion = GameVersionKind.Legacy
            }));

            Assert.True(session.Players.ContainsKey(2));
            Assert.Equal("Bob", session.Players[2].DisplayName);

            int received = 0;
            session.RemoteStateReceived += (player, state) => received++;
            session.OnPacket(State(2, TestData.State(sequence: 1, x: 5f)));

            Assert.Equal(1, received);
            Assert.True(session.Players[2].HasSnapshot);
            Assert.NotNull(session.Players[2].Sample(1.0, 0.1, 0.5));
        }

        [Fact]
        public void PlayerLeftRemovesPlayer()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);

            session.OnPacket(PacketCodec.EncodePlayerJoined(new PlayerJoined
            {
                PlayerId = 2,
                DisplayName = "Bob",
                GameVersion = GameVersionKind.Legacy
            }));

            ushort leftId = 0;
            session.RemotePlayerLeft += (id, reason) => leftId = id;
            session.OnPacket(PacketCodec.EncodePlayerLeft(new PlayerLeft { PlayerId = 2, Reason = "Timeout" }));

            Assert.Equal((ushort)2, leftId);
            Assert.False(session.Players.ContainsKey(2));
        }

        [Fact]
        public void StateCanArriveBeforePlayerJoined()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);

            session.OnPacket(State(9, TestData.State(sequence: 1)));
            Assert.True(session.Players.ContainsKey(9));
            Assert.Equal(string.Empty, session.Players[9].DisplayName);

            session.OnPacket(PacketCodec.EncodePlayerJoined(new PlayerJoined
            {
                PlayerId = 9,
                DisplayName = "Late",
                GameVersion = GameVersionKind.Enhanced
            }));
            Assert.Equal("Late", session.Players[9].DisplayName);
        }

        [Fact]
        public void UpdateSendsStateAtConfiguredRate()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);
            sent.Clear();

            PlayerState local = TestData.State();
            session.Update(local);
            session.Update(local);
            clock.NowSeconds = 0.01;
            session.Update(local);

            int statePackets = CountType(sent, PacketType.StateUpdate);
            Assert.Equal(1, statePackets);

            clock.NowSeconds = 0.05;
            session.Update(local);
            Assert.Equal(2, CountType(sent, PacketType.StateUpdate));

            StateUpdate firstState = FirstStateUpdate(sent);
            Assert.Equal((ushort)1, firstState.State.Sequence);
        }

        [Fact]
        public void UpdateSendsPingAndMeasuresRoundTrip()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);
            sent.Clear();

            session.Update(TestData.State());
            PingPacket ping;
            Assert.True(PacketCodec.TryDecodePing(FindType(sent, PacketType.Ping), out ping));

            clock.NowSeconds = 0.05;
            session.OnPacket(PacketCodec.EncodePong(new PongPacket { Nonce = ping.Nonce }));
            Assert.InRange(session.PingMs, 49.9, 50.1);
        }

        [Fact]
        public void PacketLossPercentComesFromRemoteSequences()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);

            session.OnPacket(PacketCodec.EncodePlayerJoined(new PlayerJoined
            {
                PlayerId = 2,
                DisplayName = "Bob",
                GameVersion = GameVersionKind.Legacy
            }));

            session.OnPacket(State(2, TestData.State(sequence: 1)));
            session.OnPacket(State(2, TestData.State(sequence: 2)));
            session.OnPacket(State(2, TestData.State(sequence: 5)));

            Assert.InRange(session.PacketLossPercent, 39.9, 40.1);
        }

        [Fact]
        public void DisconnectClearsPlayers()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);
            session.OnPacket(PacketCodec.EncodePlayerJoined(new PlayerJoined
            {
                PlayerId = 2,
                DisplayName = "Bob",
                GameVersion = GameVersionKind.Legacy
            }));

            bool closed = false;
            session.ConnectionClosed += reason => closed = true;
            session.OnDisconnected();

            Assert.True(closed);
            Assert.False(session.IsHandshaken);
            Assert.Empty(session.Players);
        }

        [Fact]
        public void IgnoresMalformedAndOwnState()
        {
            FakeClock clock = new FakeClock();
            List<SentPacket> sent = new List<SentPacket>();
            ClientSession session = CreateSession(clock, sent);
            Handshake(session);

            session.OnPacket(new byte[] { 255, 1, 2, 3 });
            session.OnPacket(State(session.LocalPlayerId, TestData.State(sequence: 1)));

            Assert.Empty(session.Players);
        }

        private static ClientSession CreateSession(FakeClock clock, List<SentPacket> sent)
        {
            return new ClientSession(
                new ClientSessionOptions
                {
                    DisplayName = "Tester",
                    GameVersion = GameVersionKind.Enhanced
                },
                clock,
                (data, delivery) =>
                {
                    sent.Add(new SentPacket(data, delivery));
                    return true;
                });
        }

        private static void Handshake(ClientSession session)
        {
            session.OnConnected();
            session.OnPacket(Response(true, 1, string.Empty));
        }

        private static byte[] Response(bool accepted, ushort playerId, string reason)
        {
            return PacketCodec.EncodeHandshakeResponse(new HandshakeResponse
            {
                Accepted = accepted,
                PlayerId = playerId,
                Reason = reason
            });
        }

        private static byte[] State(ushort playerId, PlayerState state)
        {
            return PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = playerId, State = state });
        }

        private static int CountType(List<SentPacket> sent, PacketType type)
        {
            int count = 0;
            for (int i = 0; i < sent.Count; i++)
            {
                PacketType actual;
                if (PacketCodec.TryGetType(sent[i].Data, out actual) && actual == type)
                {
                    count++;
                }
            }

            return count;
        }

        private static byte[] FindType(List<SentPacket> sent, PacketType type)
        {
            for (int i = 0; i < sent.Count; i++)
            {
                PacketType actual;
                if (PacketCodec.TryGetType(sent[i].Data, out actual) && actual == type)
                {
                    return sent[i].Data;
                }
            }

            return null;
        }

        private static StateUpdate FirstStateUpdate(List<SentPacket> sent)
        {
            for (int i = 0; i < sent.Count; i++)
            {
                StateUpdate update;
                if (PacketCodec.TryDecodeStateUpdate(sent[i].Data, out update))
                {
                    return update;
                }
            }

            return null;
        }

        private sealed class SentPacket
        {
            public SentPacket(byte[] data, PacketDelivery delivery)
            {
                Data = data;
                Delivery = delivery;
            }

            public byte[] Data { get; private set; }

            public PacketDelivery Delivery { get; private set; }
        }
    }
}
