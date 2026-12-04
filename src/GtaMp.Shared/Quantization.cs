using System;

namespace GtaMp.Shared
{
    /// <summary>
    /// Float quantization used by the state packet.
    ///
    /// Positions use 24 bits per axis over a symmetric world box. The playable GTA V map
    /// fits comfortably inside +/-8192; values outside are clamped rather than wrapped.
    /// Resolution is 16384 / 16777215 = 0.00098 m, which is visually indistinguishable
    /// at the interpolation distances used by this mod.
    ///
    /// Legacy and Enhanced use the same coordinate system, so no per-version scaling is
    /// needed. NaN/Infinity (possible for a few frames during teleports or streaming) are
    /// sanitized before they reach the wire.
    /// </summary>
    public static class Quantization
    {
        public const float WorldMin = -8192f;
        public const float WorldMax = 8192f;
        public const float VelocityMin = -250f;
        public const float VelocityMax = 250f;
        public const int PositionSteps = 0xFFFFFF;

        public static float Clamp(float value, float min, float max)
        {
            if (float.IsNaN(value))
            {
                return min;
            }

            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }

        public static float NormalizeAngle(float degrees)
        {
            if (float.IsNaN(degrees) || float.IsInfinity(degrees))
            {
                return 0f;
            }

            degrees %= 360f;
            if (degrees < 0f)
            {
                degrees += 360f;
            }

            if (degrees >= 360f)
            {
                degrees -= 360f;
            }

            return degrees;
        }

        public static float ShortestAngleDelta(float fromDegrees, float toDegrees)
        {
            return NormalizeAngle(toDegrees - fromDegrees + 180f) - 180f;
        }

        public static int QuantizePositionComponent(float value)
        {
            float clamped = Clamp(value, WorldMin, WorldMax);
            double normalized = (clamped - WorldMin) / (WorldMax - WorldMin);
            int quantized = (int)Math.Round(normalized * PositionSteps, MidpointRounding.AwayFromZero);
            if (quantized < 0)
            {
                return 0;
            }

            if (quantized > PositionSteps)
            {
                return PositionSteps;
            }

            return quantized;
        }

        public static float DequantizePositionComponent(int value)
        {
            if (value < 0)
            {
                value = 0;
            }
            else if (value > PositionSteps)
            {
                value = PositionSteps;
            }

            return WorldMin + (WorldMax - WorldMin) * (value / (float)PositionSteps);
        }

        public static short QuantizeVelocityComponent(float value)
        {
            if (float.IsNaN(value))
            {
                value = 0f;
            }

            // Signed mapping keeps zero exactly at zero, which is important for idle
            // players and makes packet tests deterministic.
            float clamped = Clamp(value, VelocityMin, VelocityMax);
            int quantized = (int)Math.Round(clamped / VelocityMax * 32767.0, MidpointRounding.AwayFromZero);
            if (quantized < -32767)
            {
                quantized = -32767;
            }
            else if (quantized > 32767)
            {
                quantized = 32767;
            }

            return (short)quantized;
        }

        public static float DequantizeVelocityComponent(short value)
        {
            return value / 32767f * VelocityMax;
        }

        public static short QuantizeSpeed(float value)
        {
            return QuantizeVelocityComponent(value);
        }

        public static float DequantizeSpeed(short value)
        {
            return DequantizeVelocityComponent(value);
        }

        public static ushort QuantizeAngle(float degrees)
        {
            float normalized = NormalizeAngle(degrees) / 360f;
            int quantized = (int)Math.Round(normalized * 65535.0, MidpointRounding.AwayFromZero);
            if (quantized < 0)
            {
                quantized = 0;
            }
            else if (quantized > 65535)
            {
                quantized = 65535;
            }

            return (ushort)quantized;
        }

        public static float DequantizeAngle(ushort value)
        {
            return value / 65535f * 360f;
        }

        public static byte QuantizeHealth(float health)
        {
            if (float.IsNaN(health))
            {
                return 0;
            }

            int value = (int)Math.Round(Clamp(health, 0f, 255f), MidpointRounding.AwayFromZero);
            return (byte)value;
        }

        public static float DequantizeHealth(byte health)
        {
            return health;
        }

        public static byte QuantizeSeatIndex(int seatIndex)
        {
            if (seatIndex < -1)
            {
                seatIndex = -1;
            }

            if (seatIndex > 253)
            {
                seatIndex = 253;
            }

            // Driver is -1 in SHVDN; +1 maps driver to 0, passenger 0 to 1, etc.
            return (byte)(seatIndex + 1);
        }

        public static int DequantizeSeatIndex(byte value)
        {
            return value - 1;
        }

        public static void WritePosition(PacketWriter writer, Vec3 position)
        {
            WriteUInt24(writer, QuantizePositionComponent(position.X));
            WriteUInt24(writer, QuantizePositionComponent(position.Y));
            WriteUInt24(writer, QuantizePositionComponent(position.Z));
        }

        public static bool TryReadPosition(PacketReader reader, out Vec3 position)
        {
            int x;
            int y;
            int z;
            if (!TryReadUInt24(reader, out x)
                || !TryReadUInt24(reader, out y)
                || !TryReadUInt24(reader, out z))
            {
                position = Vec3.Zero;
                return false;
            }

            position = new Vec3(
                DequantizePositionComponent(x),
                DequantizePositionComponent(y),
                DequantizePositionComponent(z));
            return true;
        }

        public static void WriteVelocity(PacketWriter writer, Vec3 velocity)
        {
            writer.WriteInt16(QuantizeVelocityComponent(velocity.X));
            writer.WriteInt16(QuantizeVelocityComponent(velocity.Y));
            writer.WriteInt16(QuantizeVelocityComponent(velocity.Z));
        }

        public static bool TryReadVelocity(PacketReader reader, out Vec3 velocity)
        {
            short x;
            short y;
            short z;
            if (!reader.TryReadInt16(out x)
                || !reader.TryReadInt16(out y)
                || !reader.TryReadInt16(out z))
            {
                velocity = Vec3.Zero;
                return false;
            }

            velocity = new Vec3(
                DequantizeVelocityComponent(x),
                DequantizeVelocityComponent(y),
                DequantizeVelocityComponent(z));
            return true;
        }

        public static void WriteRotation(PacketWriter writer, Vec3 rotation)
        {
            writer.WriteUInt16(QuantizeAngle(rotation.X));
            writer.WriteUInt16(QuantizeAngle(rotation.Y));
            writer.WriteUInt16(QuantizeAngle(rotation.Z));
        }

        public static bool TryReadRotation(PacketReader reader, out Vec3 rotation)
        {
            ushort x;
            ushort y;
            ushort z;
            if (!reader.TryReadUInt16(out x)
                || !reader.TryReadUInt16(out y)
                || !reader.TryReadUInt16(out z))
            {
                rotation = Vec3.Zero;
                return false;
            }

            rotation = new Vec3(
                DequantizeAngle(x),
                DequantizeAngle(y),
                DequantizeAngle(z));
            return true;
        }

        public static void WriteUInt24(PacketWriter writer, int value)
        {
            writer.WriteByte((byte)(value & 0xFF));
            writer.WriteByte((byte)((value >> 8) & 0xFF));
            writer.WriteByte((byte)((value >> 16) & 0xFF));
        }

        public static bool TryReadUInt24(PacketReader reader, out int value)
        {
            byte b0;
            byte b1;
            byte b2;
            if (!reader.TryReadByte(out b0)
                || !reader.TryReadByte(out b1)
                || !reader.TryReadByte(out b2))
            {
                value = 0;
                return false;
            }

            value = b0 | (b1 << 8) | (b2 << 16);
            return true;
        }
    }
}
