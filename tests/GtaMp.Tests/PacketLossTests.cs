using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class PacketLossTests
    {
        [Fact]
        public void CountsSequenceGapsAsLoss()
        {
            PacketLossTracker tracker = new PacketLossTracker(5.0);
            tracker.OnPacket(1, 0.0);
            tracker.OnPacket(2, 0.1);
            tracker.OnPacket(5, 0.2);

            Assert.Equal(3, tracker.Received);
            Assert.Equal(2, tracker.Lost);
            Assert.InRange(tracker.LossPercent, 39.9, 40.1);
        }

        [Fact]
        public void IgnoresDuplicatesAndOldPackets()
        {
            PacketLossTracker tracker = new PacketLossTracker(5.0);
            tracker.OnPacket(10, 0.0);
            tracker.OnPacket(10, 0.1);
            tracker.OnPacket(3, 0.2);

            Assert.Equal(1, tracker.Received);
            Assert.Equal(0, tracker.Lost);
        }

        [Fact]
        public void HandlesSequenceWrap()
        {
            PacketLossTracker tracker = new PacketLossTracker(5.0);
            tracker.OnPacket(65535, 0.0);
            tracker.OnPacket(1, 0.1);

            Assert.Equal(2, tracker.Received);
            Assert.Equal(1, tracker.Lost);
        }

        [Fact]
        public void WindowResetsCounters()
        {
            PacketLossTracker tracker = new PacketLossTracker(5.0);
            tracker.OnPacket(1, 0.0);
            tracker.OnPacket(4, 1.0);
            Assert.Equal(2, tracker.Lost);

            tracker.OnPacket(5, 6.0);
            Assert.Equal(1, tracker.Received);
            Assert.Equal(0, tracker.Lost);
            Assert.Equal(0.0, tracker.LossPercent);
        }

        [Fact]
        public void EmptyTrackerHasZeroLoss()
        {
            PacketLossTracker tracker = new PacketLossTracker(5.0);
            Assert.Equal(0.0, tracker.LossPercent);
        }
    }

    public class PingTests
    {
        [Fact]
        public void MeasuresRoundTripTime()
        {
            PingTracker tracker = new PingTracker();
            uint nonce = tracker.BeginPing(1.0);
            Assert.True(tracker.OnPong(nonce, 1.05));
            Assert.InRange(tracker.AverageRttMs, 49.9, 50.1);
        }

        [Fact]
        public void SmoothsSubsequentSamples()
        {
            PingTracker tracker = new PingTracker();
            uint first = tracker.BeginPing(0.0);
            tracker.OnPong(first, 0.05);

            uint second = tracker.BeginPing(1.0);
            tracker.OnPong(second, 1.1);

            // 50 ms then 100 ms with a 0.8/0.2 filter = 60 ms.
            Assert.InRange(tracker.AverageRttMs, 59.9, 60.1);
        }

        [Fact]
        public void UnknownNonceIsIgnored()
        {
            PingTracker tracker = new PingTracker();
            Assert.False(tracker.OnPong(12345, 1.0));
            Assert.Equal(0.0, tracker.AverageRttMs);
        }

        [Fact]
        public void OldPendingPingsArePruned()
        {
            PingTracker tracker = new PingTracker();
            tracker.BeginPing(0.0);
            tracker.BeginPing(11.0);
            Assert.Equal(1, tracker.PendingCount);
        }
    }
}
