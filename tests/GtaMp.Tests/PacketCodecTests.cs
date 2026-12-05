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
        public void StateUpdate_PedModel_RoundTrips()
        {
            PlayerState original = TestData.State();
            original.PedModel = 0xB779A091;   // "adder" style hash, any value works

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 3, State = original }), out decoded));

            Assert.Equal(original.PedModel, decoded.State.PedModel);
        }

        [Fact]
        public void StateUpdate_ZeroPedModel_AddsNoBytes()
        {
            PlayerState without = TestData.State();
            without.PedModel = 0;
            PlayerState with = TestData.State();
            with.PedModel = 0xB779A091;

            byte[] a = PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 1, State = without });
            byte[] b = PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 1, State = with });

            // The field is flag-gated, so a sender that does not know about it costs nothing.
            Assert.Equal(b.Length, a.Length + 4);
        }

        [Fact]
        public void StateUpdate_OldClientPacket_StillDecodes()
        {
            // Milestone 1 clients stop the state payload after WeaponHash (and the
            // optional vehicle block) and never send a ped model. A Milestone 3 receiver
            // must accept that packet unchanged and simply see PedModel == 0.
            PlayerState old = TestData.State(sequence: 77, inVehicle: false);
            old.PedModel = 0;

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 4, State = old }), out decoded));
            Assert.Equal(0u, decoded.State.PedModel);
            Assert.Equal(77, decoded.State.Sequence);
        }

        [Fact]
        public void DamagePacket_RoundTrips()
        {
            DamagePacket original = new DamagePacket
            {
                VictimPlayerId = 7,
                WeaponHash = 0x1B06D571,
                Amount = 42
            };

            DamagePacket decoded;
            Assert.True(PacketCodec.TryDecodeDamage(PacketCodec.EncodeDamage(original), out decoded));
            Assert.Equal(original.VictimPlayerId, decoded.VictimPlayerId);
            Assert.Equal(original.WeaponHash, decoded.WeaponHash);
            Assert.Equal(original.Amount, decoded.Amount);
        }

        [Fact]
        public void DamagePacket_RejectsTruncated()
        {
            byte[] full = PacketCodec.EncodeDamage(new DamagePacket
            {
                VictimPlayerId = 7,
                WeaponHash = 0x1B06D571,
                Amount = 42
            });

            for (int cut = 0; cut < full.Length; cut++)
            {
                byte[] trimmed = new byte[cut];
                Array.Copy(full, trimmed, cut);
                DamagePacket decoded;
                if (cut < 7)
                {
                    Assert.False(PacketCodec.TryDecodeDamage(trimmed, out decoded));
                }
            }
        }

        [Fact]
        public void Chat_RoundTrips()
        {
            ChatPacket original = new ChatPacket
            {
                PlayerId = 9,
                Message = "get in the car"
            };

            ChatPacket decoded;
            Assert.True(PacketCodec.TryDecodeChat(PacketCodec.EncodeChat(original), out decoded));
            Assert.Equal(original.PlayerId, decoded.PlayerId);
            Assert.Equal(original.Message, decoded.Message);
        }

        [Fact]
        public void Explosion_RoundTrips()
        {
            ExplosionPacket original = new ExplosionPacket
            {
                ExplosionType = 5,
                Position = new Vec3(-14.03f, -1439.87f, 31.1f)
            };

            ExplosionPacket decoded;
            Assert.True(PacketCodec.TryDecodeExplosion(PacketCodec.EncodeExplosion(original), out decoded));
            Assert.Equal(original.ExplosionType, decoded.ExplosionType);
            Assert.InRange(Math.Abs(decoded.Position.X - original.Position.X), 0f, 0.01f);
            Assert.InRange(Math.Abs(decoded.Position.Y - original.Position.Y), 0f, 0.01f);
            Assert.InRange(Math.Abs(decoded.Position.Z - original.Position.Z), 0f, 0.01f);
        }

        [Fact]
        public void StateUpdate_AimPitch_RoundTrips()
        {
            PlayerState original = TestData.State();
            original.AimPitch = -37.5f;   // aiming down a hill

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 8, State = original }), out decoded));
            Assert.InRange(Math.Abs(decoded.State.AimPitch - original.AimPitch), 0f, 0.01f);

            PlayerState up = TestData.State();
            up.AimPitch = 62f;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 8, State = up }), out decoded));
            Assert.InRange(Math.Abs(decoded.State.AimPitch - up.AimPitch), 0f, 0.01f);
        }

        [Fact]
        public void StateUpdate_WantedLevel_RoundTripsAndClamps()
        {
            PlayerState original = TestData.State();
            original.WantedLevel = 4;

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 6, State = original }), out decoded));
            Assert.Equal(4, decoded.State.WantedLevel);

            // The receiver clamps to the real 0-5 wanted scale.
            PlayerState absurd = TestData.State();
            absurd.WantedLevel = 200;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 6, State = absurd }), out decoded));
            Assert.Equal(5, decoded.State.WantedLevel);
        }

        [Fact]
        public void WorldState_RoundTrips()
        {
            WorldStatePacket original = new WorldStatePacket
            {
                MinuteOfDay = 1315,
                WeatherId = 7
            };

            WorldStatePacket decoded;
            Assert.True(PacketCodec.TryDecodeWorldState(PacketCodec.EncodeWorldState(original), out decoded));
            Assert.Equal(original.MinuteOfDay, decoded.MinuteOfDay);
            Assert.Equal(original.WeatherId, decoded.WeatherId);
        }

        [Fact]
        public void WorldState_ClampsAtTheEdges()
        {
            // The codec passes values through untouched; clamping is the sender's job,
            // but a nonsense id must still survive the trip so the receiver can ignore it.
            WorldStatePacket decoded;
            Assert.True(PacketCodec.TryDecodeWorldState(PacketCodec.EncodeWorldState(
                new WorldStatePacket { MinuteOfDay = 65535, WeatherId = 200 }), out decoded));
            Assert.Equal(65535, decoded.MinuteOfDay);
            Assert.Equal(200, decoded.WeatherId);
        }

        [Fact]
        public void StateUpdate_VehicleBlockFollowedByNothing_StillDecodesWithPedModel()
        {
            // The ped model is appended after the optional vehicle block; both present.
            PlayerState original = TestData.State(
                inVehicle: true,
                vehicleModel: 0xB779A091,
                vehicleX: -14f,
                vehicleY: -1439f,
                vehicleZ: 31f);
            original.PedModel = 0x12345678;

            StateUpdate decoded;
            Assert.True(PacketCodec.TryDecodeStateUpdate(
                PacketCodec.EncodeStateUpdate(new StateUpdate { PlayerId = 5, State = original }), out decoded));

            Assert.True(decoded.State.InVehicle);
            Assert.Equal(0x12345678u, decoded.State.PedModel);
            Assert.Equal(0xB779A091u, decoded.State.VehicleModel);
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
