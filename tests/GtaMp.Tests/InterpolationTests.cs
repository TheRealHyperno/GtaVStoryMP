using System;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class InterpolationTests
    {
        [Fact]
        public void SamplesLinearlyBetweenTwoSnapshots()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.0, TestData.State(sequence: 1, x: 0f));
            buffer.Add(0.1, TestData.State(sequence: 2, x: 10f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(0.05, 0.5, out sampled));
            Assert.InRange(sampled.Position.X, 4.99f, 5.01f);
        }

        [Fact]
        public void SamplingIsTimeBasedNotFrameBased()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.0, TestData.State(sequence: 1, x: 0f));
            buffer.Add(1.0, TestData.State(sequence: 2, x: 100f));

            PlayerState quarter;
            PlayerState threeQuarters;
            Assert.True(buffer.TrySample(0.25, 0.5, out quarter));
            Assert.True(buffer.TrySample(0.75, 0.5, out threeQuarters));

            Assert.InRange(quarter.Position.X, 24.9f, 25.1f);
            Assert.InRange(threeQuarters.Position.X, 74.9f, 75.1f);
        }

        [Fact]
        public void ReturnsOldestSnapshotBeforeBufferStarts()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(10.0, TestData.State(sequence: 1, x: 42f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(1.0, 0.5, out sampled));
            Assert.InRange(sampled.Position.X, 41.9f, 42.1f);
        }

        [Fact]
        public void ExtrapolatesWithVelocityWhenPacketsAreLate()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.9, TestData.State(sequence: 1, x: 0f, vx: 10f));
            buffer.Add(1.0, TestData.State(sequence: 2, x: 10f, vx: 10f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(1.2, 0.5, out sampled));
            Assert.InRange(sampled.Position.X, 11.9f, 12.1f);
        }

        [Fact]
        public void ExtrapolationIsBounded()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(1.0, TestData.State(sequence: 1, x: 10f, vx: 10f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(10.0, 0.05, out sampled));
            Assert.InRange(sampled.Position.X, 10.4f, 10.6f);
        }

        [Fact]
        public void HeadingInterpolatesAcrossZero()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.0, TestData.State(sequence: 1, heading: 350f));
            buffer.Add(0.1, TestData.State(sequence: 2, heading: 10f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(0.05, 0.5, out sampled));
            Assert.InRange(Math.Abs(Quantization.ShortestAngleDelta(0f, sampled.Heading)), 0f, 0.1f);
        }

        [Fact]
        public void InterpolatesVehicleFields()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.0, TestData.State(
                sequence: 1,
                inVehicle: true,
                vehicleX: 0f,
                vehicleY: 0f,
                vehicleZ: 0f,
                vehicleRz: 350f,
                vehicleSpeed: 10f));
            buffer.Add(0.1, TestData.State(
                sequence: 2,
                inVehicle: true,
                vehicleX: 10f,
                vehicleY: 20f,
                vehicleZ: 30f,
                vehicleRz: 10f,
                vehicleSpeed: 30f));

            PlayerState sampled;
            Assert.True(buffer.TrySample(0.05, 0.5, out sampled));
            Assert.InRange(sampled.VehiclePosition.X, 4.9f, 5.1f);
            Assert.InRange(sampled.VehiclePosition.Y, 9.9f, 10.1f);
            Assert.InRange(sampled.VehiclePosition.Z, 14.9f, 15.1f);
            Assert.InRange(Math.Abs(Quantization.ShortestAngleDelta(0f, sampled.VehicleRotation.Z)), 0f, 0.1f);
            Assert.InRange(sampled.VehicleSpeed, 19.9f, 20.1f);
        }

        [Fact]
        public void IgnoresOutOfOrderAndDuplicateSequences()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.1, TestData.State(sequence: 2, x: 20f));
            buffer.Add(0.2, TestData.State(sequence: 1, x: 10f));
            buffer.Add(0.3, TestData.State(sequence: 2, x: 30f));

            Assert.Equal(1, buffer.Count);
        }

        [Fact]
        public void AcceptsSequenceWrap()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            buffer.Add(0.0, TestData.State(sequence: 65535, x: 0f));
            buffer.Add(0.1, TestData.State(sequence: 0, x: 10f));

            Assert.Equal(2, buffer.Count);
            PlayerState sampled;
            Assert.True(buffer.TrySample(0.05, 0.5, out sampled));
            Assert.InRange(sampled.Position.X, 4.9f, 5.1f);
        }

        [Fact]
        public void PruneKeepsEnoughHistoryToInterpolate()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            for (int i = 0; i < 10; i++)
            {
                buffer.Add(i * 0.1, TestData.State(sequence: (ushort)(i + 1), x: i));
            }

            buffer.Prune(0.75);
            Assert.True(buffer.Count >= 2);
            Assert.True(buffer.OldestTime >= 0.7);
        }

        [Fact]
        public void EmptyBufferReturnsFalse()
        {
            SnapshotBuffer buffer = new SnapshotBuffer();
            PlayerState sampled;
            Assert.False(buffer.TrySample(0.0, 0.5, out sampled));
            Assert.Null(sampled);
        }
    }
}
