using System;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class QuantizationTests
    {
        [Theory]
        [InlineData(-8000f)]
        [InlineData(-1234.5f)]
        [InlineData(0f)]
        [InlineData(1234.5f)]
        [InlineData(8000f)]
        public void PositionComponent_RoundTripsWithinTwoMillimeters(float value)
        {
            int quantized = Quantization.QuantizePositionComponent(value);
            float restored = Quantization.DequantizePositionComponent(quantized);
            Assert.InRange(Math.Abs(restored - value), 0f, 0.002f);
        }

        [Fact]
        public void PositionComponent_ClampsOutOfRangeValues()
        {
            int high = Quantization.QuantizePositionComponent(1e9f);
            int low = Quantization.QuantizePositionComponent(-1e9f);

            Assert.Equal(Quantization.PositionSteps, high);
            Assert.Equal(0, low);
            Assert.InRange(Quantization.DequantizePositionComponent(high), 8191.9f, 8192.1f);
            Assert.InRange(Quantization.DequantizePositionComponent(low), -8192.1f, -8191.9f);
        }

        [Fact]
        public void PositionComponent_SanitizesNaN()
        {
            int quantized = Quantization.QuantizePositionComponent(float.NaN);
            Assert.Equal(0, quantized);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(360f, 0f)]
        [InlineData(-90f, 270f)]
        [InlineData(725f, 5f)]
        public void Angle_NormalizesToZeroTo360(float input, float expected)
        {
            Assert.InRange(Math.Abs(Quantization.NormalizeAngle(input) - expected), 0f, 0.001f);
        }

        [Fact]
        public void Angle_RoundTripsWithinTolerance()
        {
            float[] values = { 0f, 45f, 90f, 179.5f, 270f, 359.9f };
            for (int i = 0; i < values.Length; i++)
            {
                ushort quantized = Quantization.QuantizeAngle(values[i]);
                float restored = Quantization.DequantizeAngle(quantized);
                float delta = Math.Abs(Quantization.ShortestAngleDelta(values[i], restored));
                Assert.InRange(delta, 0f, 0.02f);
            }
        }

        [Theory]
        [InlineData(-249f)]
        [InlineData(-1f)]
        [InlineData(0f)]
        [InlineData(1f)]
        [InlineData(249f)]
        public void Velocity_RoundTripsWithinTolerance(float value)
        {
            short quantized = Quantization.QuantizeVelocityComponent(value);
            float restored = Quantization.DequantizeVelocityComponent(quantized);
            Assert.InRange(Math.Abs(restored - value), 0f, 0.02f);
        }

        [Fact]
        public void Velocity_ClampsAndSanitizes()
        {
            Assert.InRange(Quantization.DequantizeVelocityComponent(Quantization.QuantizeVelocityComponent(1000f)), 249.9f, 250.1f);
            Assert.InRange(Quantization.DequantizeVelocityComponent(Quantization.QuantizeVelocityComponent(-1000f)), -250.1f, -249.9f);
            Assert.Equal(0f, Quantization.DequantizeVelocityComponent(Quantization.QuantizeVelocityComponent(float.NaN)), 3);
        }

        [Fact]
        public void Health_ClampsToByte()
        {
            Assert.Equal((byte)0, Quantization.QuantizeHealth(-5f));
            Assert.Equal((byte)200, Quantization.QuantizeHealth(200f));
            Assert.Equal((byte)255, Quantization.QuantizeHealth(1000f));
            Assert.Equal((byte)0, Quantization.QuantizeHealth(float.NaN));
        }

        [Fact]
        public void SeatIndex_MapsDriverMinusOneToZero()
        {
            Assert.Equal((byte)0, Quantization.QuantizeSeatIndex(-1));
            Assert.Equal(-1, Quantization.DequantizeSeatIndex(0));
            Assert.Equal((byte)1, Quantization.QuantizeSeatIndex(0));
            Assert.Equal(0, Quantization.DequantizeSeatIndex(1));
            Assert.Equal(100, Quantization.DequantizeSeatIndex(Quantization.QuantizeSeatIndex(100)));
        }

        [Fact]
        public void UInt24_RoundTrips()
        {
            int[] values = { 0, 1, 255, 256, 65535, 0xFFFFFF };
            for (int i = 0; i < values.Length; i++)
            {
                PacketWriter writer = new PacketWriter();
                Quantization.WriteUInt24(writer, values[i]);
                PacketReader reader = new PacketReader(writer.ToArray());
                int decoded;
                Assert.True(Quantization.TryReadUInt24(reader, out decoded));
                Assert.Equal(values[i], decoded);
            }
        }
    }
}
