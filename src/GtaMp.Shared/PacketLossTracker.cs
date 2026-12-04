using System;

namespace GtaMp.Shared
{
    /// <summary>
    /// Estimates loss on the unreliable state channel from 16-bit sequence gaps.
    /// This is an approximation: a packet that was reordered or intentionally dropped by
    /// LiteNetLib's sequenced delivery counts as loss for the current window.
    /// </summary>
    public sealed class PacketLossTracker
    {
        private readonly double _windowSeconds;
        private double _windowStart;
        private bool _hasWindow;
        private bool _hasLast;
        private ushort _lastSequence;
        private int _received;
        private int _lost;

        public PacketLossTracker(double windowSeconds)
        {
            _windowSeconds = windowSeconds > 0.0 ? windowSeconds : 5.0;
        }

        public int Received
        {
            get { return _received; }
        }

        public int Lost
        {
            get { return _lost; }
        }

        public double LossPercent
        {
            get
            {
                int total = _received + _lost;
                return total <= 0 ? 0.0 : 100.0 * _lost / total;
            }
        }

        public void OnPacket(ushort sequence, double nowSeconds)
        {
            if (!_hasWindow)
            {
                _windowStart = nowSeconds;
                _hasWindow = true;
            }
            else if (nowSeconds - _windowStart >= _windowSeconds)
            {
                _windowStart = nowSeconds;
                _received = 0;
                _lost = 0;
            }

            if (!_hasLast)
            {
                _hasLast = true;
                _lastSequence = sequence;
                _received = 1;
                return;
            }

            int delta = unchecked((ushort)(sequence - _lastSequence));
            if (delta == 0)
            {
                return;
            }

            // A delta above half the sequence space is an old/duplicate packet, not a
            // 32768-packet burst of loss.
            if (delta > 32768)
            {
                return;
            }

            _lost += delta - 1;
            _received++;
            _lastSequence = sequence;
        }

        public void Reset()
        {
            _hasWindow = false;
            _hasLast = false;
            _received = 0;
            _lost = 0;
        }
    }
}
