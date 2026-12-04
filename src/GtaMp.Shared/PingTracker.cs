using System;
using System.Collections.Generic;

namespace GtaMp.Shared
{
    /// <summary>
    /// Round-trip-time tracker. Ping/Pong packets use a nonce, so no LiteNetLib-specific
    /// statistics are needed and the logic can be unit tested with a fake clock.
    /// </summary>
    public sealed class PingTracker
    {
        private readonly Dictionary<uint, double> _pending = new Dictionary<uint, double>();
        private uint _nextNonce = 1;
        private double _averageRttMs;
        private bool _hasAverage;

        public double AverageRttMs
        {
            get { return _hasAverage ? _averageRttMs : 0.0; }
        }

        public int PendingCount
        {
            get { return _pending.Count; }
        }

        public uint BeginPing(double nowSeconds)
        {
            Prune(nowSeconds);

            uint nonce = _nextNonce++;
            if (_nextNonce == 0)
            {
                _nextNonce = 1;
            }

            _pending[nonce] = nowSeconds;
            return nonce;
        }

        public bool OnPong(uint nonce, double nowSeconds)
        {
            double sentAt;
            if (!_pending.TryGetValue(nonce, out sentAt))
            {
                return false;
            }

            _pending.Remove(nonce);
            double rttMs = (nowSeconds - sentAt) * 1000.0;
            if (rttMs < 0.0)
            {
                rttMs = 0.0;
            }

            if (!_hasAverage)
            {
                _averageRttMs = rttMs;
                _hasAverage = true;
            }
            else
            {
                _averageRttMs = _averageRttMs * 0.8 + rttMs * 0.2;
            }

            return true;
        }

        public void Reset()
        {
            _pending.Clear();
            _averageRttMs = 0.0;
            _hasAverage = false;
        }

        private void Prune(double nowSeconds)
        {
            if (_pending.Count == 0)
            {
                return;
            }

            List<uint> stale = null;
            foreach (KeyValuePair<uint, double> entry in _pending)
            {
                if (nowSeconds - entry.Value > 10.0)
                {
                    if (stale == null)
                    {
                        stale = new List<uint>();
                    }

                    stale.Add(entry.Key);
                }
            }

            if (stale != null)
            {
                for (int i = 0; i < stale.Count; i++)
                {
                    _pending.Remove(stale[i]);
                }
            }
        }
    }
}
