using System;
using System.Text;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class PacketCodecTests
    {
        [Fact]
        public void HandshakeRequest_RoundTrips()
        {
            HandshakeRequest original = new HandshakeRequest
            {
                ProtocolVersion = 7,
                GameVersion = GameVersionKind.Enhanced,
                DisplayName = "Alice"
            };

            HandshakeRequest decoded;
            Assert.True(PacketCodec.TryDecodeHandshakeRequest(
                PacketCodec.EncodeHandshakeRequest(original), out decoded));

            Assert.Equal(original.ProtocolVersion, decoded.ProtocolVersion);
            Assert.Equal(original.GameVersion, decoded.GameVersion);
            Assert.Equal(original.DisplayName, decoded.DisplayName);
        }

        [Fact]
        public void HandshakeRequest_LongNameIsTruncatedOnUtf8Boundary()
        {
            HandshakeRequest original = new HandshakeRequest
            {
                ProtocolVersion = Protocol.Version,
                GameVersion = GameVersionKind.Legacy,
                DisplayName = new string('A', 100)
            };

            HandshakeRequest decoded;
            Assert.True(PacketCodec.TryDecodeHandshakeRequest(
                PacketCodec.EncodeHandshakeRequest(original), out decoded));
            Assert.Equal(Protocol.MaxDisplayNameBytes, decoded.DisplayName.Length);

            original.DisplayName = "Player\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9\u00e9";
            Assert.True(PacketCodec.TryDecodeHandshakeRequest(
                PacketCodec.EncodeHandshakeRequest(original), out decoded));
            Assert.True(Encoding.UTF8.GetByteCount(decoded.DisplayName) <= Protocol.MaxDisplayNameBytes);
        }

        [Fact]
        public void HandshakeResponse_RoundTrips()
        {
            HandshakeResponse original = new HandshakeResponse
            {
                Accepted = false,
                PlayerId = 0,
                Reason = "Protocol mismatch"
            };

            HandshakeResponse decoded;
            Assert.True(PacketCodec.TryDecodeHandshakeResponse(
                PacketCodec.EncodeHandshakeResponse(original), out decoded));

            Assert.False(decoded.Accepted);
            Assert.Equal(0, decoded.PlayerId);
            Assert.Equal(original.Reason, decoded.Reason);
        }

        [Fact]
        public void StateUpdate_OnFoot_RoundTrips()
        {
            PlayerState original = TestData.State(
                sequence: 123,
                x: -123.456f,
                y: 44.25f,
                z: 78.5f,
                heading: 359.5f,
                vx: 1.25f,
                vy: -2.5f,
                health: 187,
                movement: MovementState.Sprint,
                weapon: 0xCAFEBABE);

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 9, State = original }), out decoded));

            Assert.Equal(9, decoded.PlayerId);
            Assert.Equal(original.Sequence, decoded.State.Sequence);
            Assert.InRange(Math.Abs(decoded.State.Position.X - original.Position.X), 0f, 0.002f);
            Assert.InRange(Math.Abs(decoded.State.Position.Y - original.Position.Y), 0f, 0.002f);
            Assert.InRange(Math.Abs(decoded.State.Position.Z - original.Position.Z), 0f, 0.002f);
            Assert.InRange(Math.Abs(Quantization.ShortestAngleDelta(decoded.State.Heading, original.Heading)), 0f, 0.02f);
            Assert.InRange(Math.Abs(decoded.State.Velocity.X - original.Velocity.X), 0f, 0.02f);
            Assert.InRange(Math.Abs(decoded.State.Velocity.Y - original.Velocity.Y), 0f, 0.02f);
            Assert.Equal(original.Health, decoded.State.Health);
            Assert.Equal(original.Movement, decoded.State.Movement);
            Assert.Equal(original.WeaponHash, decoded.State.WeaponHash);
            Assert.False(decoded.State.InVehicle);
        }

        [Fact]
        public void StateUpdate_InVehicle_RoundTrips()
        {
            PlayerState original = TestData.State(
                sequence: 500,
                inVehicle: true,
                vehicleModel: 0x12345678,
                seat: 3,
                vehicleX: 10f,
                vehicleY: 20f,
                vehicleZ: 30f,
                vehicleRx: 5f,
                vehicleRy: 350f,
                vehicleSpeed: 42.5f);

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 2, State = original }), out decoded));

            Assert.True(decoded.State.InVehicle);
            Assert.Equal(original.VehicleModel, decoded.State.VehicleModel);
            Assert.Equal(original.SeatIndex, decoded.State.SeatIndex);
            Assert.InRange(Math.Abs(decoded.State.VehiclePosition.X - original.VehiclePosition.X), 0f, 0.002f);
            Assert.InRange(Math.Abs(decoded.State.VehiclePosition.Y - original.VehiclePosition.Y), 0f, 0.002f);
            Assert.InRange(Math.Abs(decoded.State.VehiclePosition.Z - original.VehiclePosition.Z), 0f, 0.002f);
            Assert.InRange(Math.Abs(decoded.State.VehicleSpeed - original.VehicleSpeed), 0f, 0.02f);
        }

        [Fact]
        public void PlayerJoinedAndLeft_RoundTrip()
        {
            PlayerJoined joined;
            Assert.True(PacketCodec.TryDecodePlayerJoined(
                PacketCodec.EncodePlayerJoined(new PlayerJoined
                {
                    PlayerId = 12,
                    DisplayName = "Bob",
                    GameVersion = GameVersionKind.Legacy
                }), out joined));

            Assert.Equal(12, joined.PlayerId);
            Assert.Equal("Bob", joined.DisplayName);
            Assert.Equal(GameVersionKind.Legacy, joined.GameVersion);

            PlayerLeft left;
            Assert.True(PacketCodec.TryDecodePlayerLeft(
                PacketCodec.EncodePlayerLeft(new PlayerLeft { PlayerId = 12, Reason = "Timeout" }), out left));
            Assert.Equal(12, left.PlayerId);
            Assert.Equal("Timeout", left.Reason);
        }

        [Fact]
        public void PingAndPong_RoundTrip()
        {
            PingPacket ping;
            Assert.True(PacketCodec.TryDecodePing(
                PacketCodec.EncodePing(new PingPacket { Nonce = 0xDEADBEEF }), out ping));
            Assert.Equal(0xDEADBEEF, ping.Nonce);

            PongPacket pong;
            Assert.True(PacketCodec.TryDecodePong(
                PacketCodec.EncodePong(new PongPacket { Nonce = 0xDEADBEEF }), out pong));
            Assert.Equal(0xDEADBEEF, pong.Nonce);
        }

        [Fact]
        public void MalformedPackets_ReturnFalseInsteadOfThrowing()
        {
            StateUpdate state;
            Assert.False(PacketCodec.TryDecodeStateUpdate(null, out state));
            Assert.False(PacketCodec.TryDecodeStateUpdate(new byte[0], out state));
            Assert.False(PacketCodec.TryDecodeStateUpdate(new byte[] { (byte)PacketType.StateUpdate, 1, 0 }, out state));
            Assert.False(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodePing(new PingPacket { Nonce = 1 }), out state));

            HandshakeRequest handshake;
            Assert.False(PacketCodec.TryDecodeHandshakeRequest(
                new byte[] { (byte)PacketType.HandshakeRequest, 1, 0, 1 }, out handshake));

            PacketType type;
            Assert.False(PacketCodec.TryGetType(null, out type));
            Assert.False(PacketCodec.TryGetType(new byte[0], out type));
        }

        [Fact]
        public void Reader_RejectsStringLongerThanDeclaredBuffer()
        {
            PacketReader reader = new PacketReader(new byte[] { 10, (byte)'a' });
            string value;
            Assert.False(reader.TryReadString(32, out value));
        }

        [Fact]
        public void Reader_RejectsOversizedString()
        {
            PacketWriter writer = new PacketWriter();
            writer.WriteString("abcdef", 32);
            PacketReader reader = new PacketReader(writer.ToArray());
            string value;
            Assert.False(reader.TryReadString(2, out value));
        }

        [Fact]
        public void LongReason_IsTruncated()
        {
            HandshakeResponse decoded;
            Assert.True(PacketCodec.TryDecodeHandshakeResponse(
                PacketCodec.EncodeHandshakeResponse(new HandshakeResponse
                {
                    Accepted = false,
                    Reason = new string('x', 500)
                }), out decoded));
            Assert.Equal(Protocol.MaxReasonBytes, decoded.Reason.Length);
        }
    }
}
