using System;

namespace GtaMp.Shared
{
    /// <summary>
    /// Authoritative snapshot of one player, as produced by that player's own client.
    /// The server never simulates or rewrites these values; it only relays them.
    /// </summary>
    public sealed class PlayerState
    {
        public ushort Sequence;
        public Vec3 Position;
        public float Heading;
        public Vec3 Velocity;
        public byte Health;
        public MovementState Movement;
        public uint WeaponHash;

        /// <summary>
        /// Model hash of the sender's own ped, or 0 when the sender predates Milestone 3.
        /// Story mode lets a player switch between Franklin, Michael and Trevor, so this
        /// changes at runtime and the receiver respawns its proxy to match.
        /// </summary>
        public uint PedModel;

        /// <summary>
        /// Milestone 7. The sender's wanted level, 0-5. Receivers spawn their own police
        /// to chase that player's proxy with it - cops are spawned entities, so they are
        /// recreated per machine rather than streamed.
        /// </summary>
        public byte WantedLevel;

        /// <summary>
        /// Milestone 8. Aim pitch in degrees, -90 (straight down) to +90 (straight up).
        /// Heading already gives the horizontal, so together they are a full aim
        /// direction - which is what makes remote tracers point where the sender points.
        /// </summary>
        public float AimPitch;

        public bool InVehicle;
        public uint VehicleModel;
        public byte SeatIndex;
        public Vec3 VehiclePosition;
        public Vec3 VehicleRotation;
        public float VehicleSpeed;

        public PlayerState Clone()
        {
            return new PlayerState
            {
                Sequence = Sequence,
                Position = Position,
                Heading = Heading,
                Velocity = Velocity,
                Health = Health,
                Movement = Movement,
                WeaponHash = WeaponHash,
                PedModel = PedModel,
                WantedLevel = WantedLevel,
                InVehicle = InVehicle,
                VehicleModel = VehicleModel,
                SeatIndex = SeatIndex,
                VehiclePosition = VehiclePosition,
                VehicleRotation = VehicleRotation,
                VehicleSpeed = VehicleSpeed
            };
        }
    }

    public sealed class HandshakeRequest
    {
        public ushort ProtocolVersion;
        public GameVersionKind GameVersion;
        public string DisplayName;
    }

    public sealed class HandshakeResponse
    {
        public bool Accepted;
        public ushort PlayerId;
        public string Reason;
    }

    public sealed class StateUpdate
    {
        public ushort PlayerId;
        public PlayerState State;
    }

    public sealed class PlayerJoined
    {
        public ushort PlayerId;
        public string DisplayName;
        public GameVersionKind GameVersion;
    }

    public sealed class PlayerLeft
    {
        public ushort PlayerId;
        public string Reason;
    }

    public sealed class PingPacket
    {
        public uint Nonce;
    }

    public sealed class PongPacket
    {
        public uint Nonce;
    }

    /// <summary>
    /// Milestone 4. One landed hit. The victim's client decides how to apply it, so a
    /// hostile sender can at worst report a large number - clamped by
    /// <see cref="Protocol.MaxDamagePerHit"/> on receipt.
    /// </summary>
    public sealed class DamagePacket
    {
        public ushort VictimPlayerId;
        public uint WeaponHash;
        public ushort Amount;
    }

    /// <summary>
    /// Milestone 6. The shared time of day and weather. Only the current world owner
    /// sends it, so a session cannot end up with two clocks fighting.
    /// </summary>
    public sealed class WorldStatePacket
    {
        /// <summary>Minutes since midnight, 0..1439.</summary>
        public ushort MinuteOfDay;
        /// <summary>Index into the client's fixed weather name table.</summary>
        public byte WeatherId;
    }

    /// <summary>Milestone 8. One line of chat from a player.</summary>
    public sealed class ChatPacket
    {
        public ushort PlayerId;
        public string Message;
    }

    /// <summary>
    /// Milestone 8. An explosion the sender's world produced. The receiver plays it with
    /// zero damage, so a shared explosion is seen and heard but only ever hurts the
    /// people the sender's own world actually damaged.
    /// </summary>
    public sealed class ExplosionPacket
    {
        public byte ExplosionType;
        public Vec3 Position;
    }

    public static class PacketCodec
    {
        public static bool TryGetType(byte[] data, out PacketType type)
        {
            if (data == null || data.Length < 1)
            {
                type = default(PacketType);
                return false;
            }

            type = (PacketType)data[0];
            return true;
        }

        public static byte[] EncodeHandshakeRequest(HandshakeRequest packet)
        {
            PacketWriter writer = new PacketWriter(64);
            writer.WriteByte((byte)PacketType.HandshakeRequest);
            writer.WriteUInt16(packet.ProtocolVersion);
            writer.WriteByte((byte)packet.GameVersion);
            writer.WriteString(packet.DisplayName, Protocol.MaxDisplayNameBytes);
            return writer.ToArray();
        }

        public static bool TryDecodeHandshakeRequest(byte[] data, out HandshakeRequest packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort protocol;
                byte gameVersion;
                string name;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.HandshakeRequest
                    || !reader.TryReadUInt16(out protocol)
                    || !reader.TryReadByte(out gameVersion)
                    || !reader.TryReadString(Protocol.MaxDisplayNameBytes, out name))
                {
                    return false;
                }

                packet = new HandshakeRequest
                {
                    ProtocolVersion = protocol,
                    GameVersion = (GameVersionKind)gameVersion,
                    DisplayName = name ?? string.Empty
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeHandshakeResponse(HandshakeResponse packet)
        {
            PacketWriter writer = new PacketWriter(160);
            writer.WriteByte((byte)PacketType.HandshakeResponse);
            writer.WriteByte(packet.Accepted ? (byte)1 : (byte)0);
            writer.WriteUInt16(packet.PlayerId);
            writer.WriteString(packet.Reason, Protocol.MaxReasonBytes);
            return writer.ToArray();
        }

        public static bool TryDecodeHandshakeResponse(byte[] data, out HandshakeResponse packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                byte accepted;
                ushort playerId;
                string reason;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.HandshakeResponse
                    || !reader.TryReadByte(out accepted)
                    || !reader.TryReadUInt16(out playerId)
                    || !reader.TryReadString(Protocol.MaxReasonBytes, out reason))
                {
                    return false;
                }

                packet = new HandshakeResponse
                {
                    Accepted = accepted != 0,
                    PlayerId = playerId,
                    Reason = reason ?? string.Empty
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeStateUpdate(StateUpdate packet)
        {
            PacketWriter writer = new PacketWriter(96);
            writer.WriteByte((byte)PacketType.StateUpdate);
            writer.WriteUInt16(packet.PlayerId);
            WriteState(writer, packet.State);
            return writer.ToArray();
        }

        public static bool TryDecodeStateUpdate(byte[] data, out StateUpdate packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort playerId;
                PlayerState state;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.StateUpdate
                    || !reader.TryReadUInt16(out playerId)
                    || !TryReadState(reader, out state))
                {
                    return false;
                }

                packet = new StateUpdate
                {
                    PlayerId = playerId,
                    State = state
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodePlayerJoined(PlayerJoined packet)
        {
            PacketWriter writer = new PacketWriter(64);
            writer.WriteByte((byte)PacketType.PlayerJoined);
            writer.WriteUInt16(packet.PlayerId);
            writer.WriteString(packet.DisplayName, Protocol.MaxDisplayNameBytes);
            writer.WriteByte((byte)packet.GameVersion);
            return writer.ToArray();
        }

        public static bool TryDecodePlayerJoined(byte[] data, out PlayerJoined packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort playerId;
                string name;
                byte gameVersion;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.PlayerJoined
                    || !reader.TryReadUInt16(out playerId)
                    || !reader.TryReadString(Protocol.MaxDisplayNameBytes, out name)
                    || !reader.TryReadByte(out gameVersion))
                {
                    return false;
                }

                packet = new PlayerJoined
                {
                    PlayerId = playerId,
                    DisplayName = name ?? string.Empty,
                    GameVersion = (GameVersionKind)gameVersion
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodePlayerLeft(PlayerLeft packet)
        {
            PacketWriter writer = new PacketWriter(160);
            writer.WriteByte((byte)PacketType.PlayerLeft);
            writer.WriteUInt16(packet.PlayerId);
            writer.WriteString(packet.Reason, Protocol.MaxReasonBytes);
            return writer.ToArray();
        }

        public static bool TryDecodePlayerLeft(byte[] data, out PlayerLeft packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort playerId;
                string reason;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.PlayerLeft
                    || !reader.TryReadUInt16(out playerId)
                    || !reader.TryReadString(Protocol.MaxReasonBytes, out reason))
                {
                    return false;
                }

                packet = new PlayerLeft
                {
                    PlayerId = playerId,
                    Reason = reason ?? string.Empty
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodePing(PingPacket packet)
        {
            PacketWriter writer = new PacketWriter(8);
            writer.WriteByte((byte)PacketType.Ping);
            writer.WriteUInt32(packet.Nonce);
            return writer.ToArray();
        }

        public static bool TryDecodePing(byte[] data, out PingPacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                uint nonce;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.Ping
                    || !reader.TryReadUInt32(out nonce))
                {
                    return false;
                }

                packet = new PingPacket { Nonce = nonce };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodePong(PongPacket packet)
        {
            PacketWriter writer = new PacketWriter(8);
            writer.WriteByte((byte)PacketType.Pong);
            writer.WriteUInt32(packet.Nonce);
            return writer.ToArray();
        }

        public static bool TryDecodePong(byte[] data, out PongPacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                uint nonce;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.Pong
                    || !reader.TryReadUInt32(out nonce))
                {
                    return false;
                }

                packet = new PongPacket { Nonce = nonce };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeDamage(DamagePacket packet)
        {
            PacketWriter writer = new PacketWriter(16);
            writer.WriteByte((byte)PacketType.Damage);
            writer.WriteUInt16(packet.VictimPlayerId);
            writer.WriteUInt32(packet.WeaponHash);
            writer.WriteUInt16(packet.Amount);
            return writer.ToArray();
        }

        public static bool TryDecodeDamage(byte[] data, out DamagePacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort victim;
                uint weapon;
                ushort amount;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.Damage
                    || !reader.TryReadUInt16(out victim)
                    || !reader.TryReadUInt32(out weapon)
                    || !reader.TryReadUInt16(out amount))
                {
                    return false;
                }

                packet = new DamagePacket
                {
                    VictimPlayerId = victim,
                    WeaponHash = weapon,
                    Amount = amount
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeWorldState(WorldStatePacket packet)
        {
            PacketWriter writer = new PacketWriter(8);
            writer.WriteByte((byte)PacketType.WorldState);
            writer.WriteUInt16(packet.MinuteOfDay);
            writer.WriteByte(packet.WeatherId);
            return writer.ToArray();
        }

        public static bool TryDecodeWorldState(byte[] data, out WorldStatePacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort minute;
                byte weather;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.WorldState
                    || !reader.TryReadUInt16(out minute)
                    || !reader.TryReadByte(out weather))
                {
                    return false;
                }

                packet = new WorldStatePacket
                {
                    MinuteOfDay = minute,
                    WeatherId = weather
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeChat(ChatPacket packet)
        {
            PacketWriter writer = new PacketWriter(16 + Protocol.MaxChatBytes);
            writer.WriteByte((byte)PacketType.Chat);
            writer.WriteUInt16(packet.PlayerId);
            writer.WriteString(packet.Message, Protocol.MaxChatBytes);
            return writer.ToArray();
        }

        public static bool TryDecodeChat(byte[] data, out ChatPacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                ushort playerId;
                string message;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.Chat
                    || !reader.TryReadUInt16(out playerId)
                    || !reader.TryReadString(Protocol.MaxChatBytes, out message))
                {
                    return false;
                }

                packet = new ChatPacket
                {
                    PlayerId = playerId,
                    Message = message ?? string.Empty
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static byte[] EncodeExplosion(ExplosionPacket packet)
        {
            PacketWriter writer = new PacketWriter(24);
            writer.WriteByte((byte)PacketType.Explosion);
            writer.WriteByte(packet.ExplosionType);
            Quantization.WritePosition(writer, packet.Position);
            return writer.ToArray();
        }

        public static bool TryDecodeExplosion(byte[] data, out ExplosionPacket packet)
        {
            packet = null;
            try
            {
                PacketReader reader = new PacketReader(data);
                byte type;
                byte explosionType;
                Vec3 position;
                if (!reader.TryReadByte(out type) || type != (byte)PacketType.Explosion
                    || !reader.TryReadByte(out explosionType)
                    || !Quantization.TryReadPosition(reader, out position))
                {
                    return false;
                }

                packet = new ExplosionPacket
                {
                    ExplosionType = explosionType,
                    Position = position
                };
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void WriteState(PacketWriter writer, PlayerState state)
        {
            if (state == null)
            {
                state = new PlayerState();
            }

            byte flags = 0;
            if (state.InVehicle)
            {
                flags |= 1;
            }

            // Bit 1 marks the appended ped model. Clients older than Milestone 3 stop
            // reading after WeaponHash, so trailing bytes are simply ignored by them and
            // the two versions stay interoperable. The server relays the raw bytes.
            if (state.PedModel != 0)
            {
                flags |= 2;
            }

            // Bit 3 marks the appended wanted level (Milestone 7).
            if (state.WantedLevel != 0)
            {
                flags |= 4;
            }

            // Bit 4 marks the appended aim pitch (Milestone 8).
            if (state.AimPitch != 0f)
            {
                flags |= 8;
            }

            writer.WriteByte(flags);
            writer.WriteByte((byte)state.Movement);
            writer.WriteUInt16(state.Sequence);
            Quantization.WritePosition(writer, state.Position);
            writer.WriteUInt16(Quantization.QuantizeAngle(state.Heading));
            Quantization.WriteVelocity(writer, state.Velocity);
            writer.WriteByte(Quantization.QuantizeHealth(state.Health));
            writer.WriteUInt32(state.WeaponHash);

            if (state.InVehicle)
            {
                writer.WriteUInt32(state.VehicleModel);
                writer.WriteByte(state.SeatIndex);
                Quantization.WritePosition(writer, state.VehiclePosition);
                Quantization.WriteRotation(writer, state.VehicleRotation);
                writer.WriteInt16(Quantization.QuantizeSpeed(state.VehicleSpeed));
            }

            if ((flags & 2) != 0)
            {
                writer.WriteUInt32(state.PedModel);
            }

            if ((flags & 4) != 0)
            {
                writer.WriteByte(state.WantedLevel);
            }

            // Pitch is stored -90..+90, shifted into 0..180 so the existing angle
            // quantizer can be reused without a second code path.
            if ((flags & 8) != 0)
            {
                writer.WriteUInt16(Quantization.QuantizeAngle(state.AimPitch + 90f));
            }
        }

        private static bool TryReadState(PacketReader reader, out PlayerState state)
        {
            state = null;
            byte flags;
            byte movement;
            ushort sequence;
            Vec3 position;
            ushort heading;
            Vec3 velocity;
            byte health;
            uint weaponHash;
            if (!reader.TryReadByte(out flags)
                || !reader.TryReadByte(out movement)
                || !reader.TryReadUInt16(out sequence)
                || !Quantization.TryReadPosition(reader, out position)
                || !reader.TryReadUInt16(out heading)
                || !Quantization.TryReadVelocity(reader, out velocity)
                || !reader.TryReadByte(out health)
                || !reader.TryReadUInt32(out weaponHash))
            {
                return false;
            }

            PlayerState result = new PlayerState
            {
                Sequence = sequence,
                Position = position,
                Heading = Quantization.DequantizeAngle(heading),
                Velocity = velocity,
                Health = health,
                Movement = (MovementState)movement,
                WeaponHash = weaponHash,
                InVehicle = (flags & 1) != 0
            };

            if (result.InVehicle)
            {
                uint vehicleModel;
                byte seat;
                Vec3 vehiclePosition;
                Vec3 vehicleRotation;
                short speed;
                if (!reader.TryReadUInt32(out vehicleModel)
                    || !reader.TryReadByte(out seat)
                    || !Quantization.TryReadPosition(reader, out vehiclePosition)
                    || !Quantization.TryReadRotation(reader, out vehicleRotation)
                    || !reader.TryReadInt16(out speed))
                {
                    state = null;
                    return false;
                }

                result.VehicleModel = vehicleModel;
                result.SeatIndex = seat;
                result.VehiclePosition = vehiclePosition;
                result.VehicleRotation = vehicleRotation;
                result.VehicleSpeed = Quantization.DequantizeSpeed(speed);
            }

            if ((flags & 2) != 0)
            {
                uint pedModel;
                if (!reader.TryReadUInt32(out pedModel))
                {
                    state = null;
                    return false;
                }

                result.PedModel = pedModel;
            }

            if ((flags & 4) != 0)
            {
                byte wanted;
                if (!reader.TryReadByte(out wanted))
                {
                    state = null;
                    return false;
                }

                result.WantedLevel = wanted > 5 ? (byte)5 : wanted;
            }

            if ((flags & 8) != 0)
            {
                ushort pitch;
                if (!reader.TryReadUInt16(out pitch))
                {
                    state = null;
                    return false;
                }

                result.AimPitch = Quantization.DequantizeAngle(pitch) - 90f;
            }

            if ((int)result.Movement > (int)MovementState.Shoot)
            {
                result.Movement = MovementState.Idle;
            }

            state = result;
            return true;
        }
    }
}
