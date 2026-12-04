using System;
using System.Collections.Generic;

namespace GtaMp.Shared
{
    /// <summary>
    /// Time-based snapshot buffer for one remote player.
    ///
    /// The render time is always "now - interpolation delay", never a frame counter.
    /// This keeps motion smooth when the game runs at 30, 60 or 144 FPS and when packets
    /// arrive late. If the render time is beyond the newest snapshot, the newest velocity
    /// is used for a bounded extrapolation instead of freezing the ped.
    /// </summary>
    public sealed class SnapshotBuffer
    {
        private const int MaxSnapshots = 64;
        private readonly List<TimedSnapshot> _snapshots = new List<TimedSnapshot>();

        public int Count
        {
            get { return _snapshots.Count; }
        }

        public double NewestTime
        {
            get { return _snapshots.Count == 0 ? 0.0 : _snapshots[_snapshots.Count - 1].Time; }
        }

        public double OldestTime
        {
            get { return _snapshots.Count == 0 ? 0.0 : _snapshots[0].Time; }
        }

        public void Clear()
        {
            _snapshots.Clear();
        }

        /// <summary>
        /// Adds a snapshot. Older/duplicate sequence numbers are ignored, which makes the
        /// buffer robust against out-of-order delivery even on the unreliable channel.
        /// </summary>
        public void Add(double arrivalTimeSeconds, PlayerState state)
        {
            if (state == null)
            {
                return;
            }

            if (_snapshots.Count > 0)
            {
                TimedSnapshot last = _snapshots[_snapshots.Count - 1];
                if (!SequenceUtil.IsNewer(state.Sequence, last.State.Sequence))
                {
                    return;
                }

                if (arrivalTimeSeconds <= last.Time)
                {
                    arrivalTimeSeconds = last.Time + 0.000001;
                }
            }

            _snapshots.Add(new TimedSnapshot(arrivalTimeSeconds, state.Clone()));

            while (_snapshots.Count > MaxSnapshots)
            {
                _snapshots.RemoveAt(0);
            }
        }

        /// <summary>
        /// Samples the interpolated state at <paramref name="renderTimeSeconds"/>.
        /// Returns false only when no snapshot has been received yet.
        /// </summary>
        public bool TrySample(double renderTimeSeconds, double maxExtrapolationSeconds, out PlayerState state)
        {
            state = null;
            if (_snapshots.Count == 0)
            {
                return false;
            }

            if (maxExtrapolationSeconds < 0.0)
            {
                maxExtrapolationSeconds = 0.0;
            }

            if (_snapshots.Count == 1)
            {
                TimedSnapshot only = _snapshots[0];
                state = renderTimeSeconds > only.Time
                    ? Extrapolate(only, renderTimeSeconds, maxExtrapolationSeconds)
                    : only.State.Clone();
                return true;
            }

            TimedSnapshot first = _snapshots[0];
            TimedSnapshot last = _snapshots[_snapshots.Count - 1];

            if (renderTimeSeconds <= first.Time)
            {
                state = first.State.Clone();
                return true;
            }

            if (renderTimeSeconds >= last.Time)
            {
                state = Extrapolate(last, renderTimeSeconds, maxExtrapolationSeconds);
                return true;
            }

            int upperIndex = _snapshots.Count - 1;
            for (int i = 1; i < _snapshots.Count; i++)
            {
                if (_snapshots[i].Time >= renderTimeSeconds)
                {
                    upperIndex = i;
                    break;
                }
            }

            TimedSnapshot lower = _snapshots[upperIndex - 1];
            TimedSnapshot upper = _snapshots[upperIndex];
            double span = upper.Time - lower.Time;
            float alpha = span <= 0.0 ? 1f : (float)((renderTimeSeconds - lower.Time) / span);
            if (alpha < 0f)
            {
                alpha = 0f;
            }
            else if (alpha > 1f)
            {
                alpha = 1f;
            }

            state = Interpolate(lower.State, upper.State, alpha);
            return true;
        }

        /// <summary>Drops old snapshots while keeping enough history to interpolate.</summary>
        public void Prune(double cutoffSeconds)
        {
            while (_snapshots.Count > 2 && _snapshots[0].Time < cutoffSeconds)
            {
                _snapshots.RemoveAt(0);
            }
        }

        private static PlayerState Extrapolate(TimedSnapshot last, double renderTimeSeconds, double maxExtrapolationSeconds)
        {
            double delta = renderTimeSeconds - last.Time;
            if (delta < 0.0)
            {
                delta = 0.0;
            }
            else if (delta > maxExtrapolationSeconds)
            {
                delta = maxExtrapolationSeconds;
            }

            PlayerState result = last.State.Clone();
            float dt = (float)delta;
            result.Position = result.Position + result.Velocity * dt;

            if (result.InVehicle)
            {
                // Milestone 1 does not spawn vehicles, but extrapolating the vehicle
                // position keeps the data coherent for the later vehicle-sync milestone.
                result.VehiclePosition = result.VehiclePosition + result.Velocity * dt;
            }

            if (delta > 0.0)
            {
                result.Heading = ExtrapolateAngle(last.State.Heading, result.Heading, dt);
                result.VehicleRotation = new Vec3(
                    result.VehicleRotation.X,
                    result.VehicleRotation.Y,
                    ExtrapolateAngle(last.State.VehicleRotation.Z, result.VehicleRotation.Z, dt));
            }

            return result;
        }

        private static float ExtrapolateAngle(float previousDegrees, float currentDegrees, float dt)
        {
            // No angular velocity is sent in Milestone 1; keeping the heading stable is
            // safer than inventing a turn rate from a single packet.
            return currentDegrees;
        }

        private static PlayerState Interpolate(PlayerState lower, PlayerState upper, float alpha)
        {
            PlayerState result = upper.Clone();

            result.Position = Vec3.Lerp(lower.Position, upper.Position, alpha);
            result.Heading = LerpAngle(lower.Heading, upper.Heading, alpha);
            result.Velocity = Vec3.Lerp(lower.Velocity, upper.Velocity, alpha);
            result.Health = (byte)Math.Round(lower.Health + (upper.Health - lower.Health) * alpha);

            // Discrete state comes from the newer snapshot. Interpolating a weapon hash
            // or movement enum would produce meaningless values.
            result.Movement = upper.Movement;
            result.WeaponHash = upper.WeaponHash;
            result.InVehicle = upper.InVehicle;
            result.VehicleModel = upper.VehicleModel;
            result.SeatIndex = upper.SeatIndex;

            if (lower.InVehicle && upper.InVehicle)
            {
                result.VehiclePosition = Vec3.Lerp(lower.VehiclePosition, upper.VehiclePosition, alpha);
                result.VehicleRotation = new Vec3(
                    LerpAngle(lower.VehicleRotation.X, upper.VehicleRotation.X, alpha),
                    LerpAngle(lower.VehicleRotation.Y, upper.VehicleRotation.Y, alpha),
                    LerpAngle(lower.VehicleRotation.Z, upper.VehicleRotation.Z, alpha));
                result.VehicleSpeed = lower.VehicleSpeed + (upper.VehicleSpeed - lower.VehicleSpeed) * alpha;
            }
            else
            {
                result.VehiclePosition = upper.VehiclePosition;
                result.VehicleRotation = upper.VehicleRotation;
                result.VehicleSpeed = upper.VehicleSpeed;
            }

            return result;
        }

        private static float LerpAngle(float fromDegrees, float toDegrees, float alpha)
        {
            float delta = Quantization.ShortestAngleDelta(fromDegrees, toDegrees);
            return Quantization.NormalizeAngle(fromDegrees + delta * alpha);
        }

        private sealed class TimedSnapshot
        {
            public readonly double Time;
            public readonly PlayerState State;

            public TimedSnapshot(double time, PlayerState state)
            {
                Time = time;
                State = state;
            }
        }
    }

    public static class SequenceUtil
    {
        /// <summary>Wrap-safe comparison for 16-bit sequence numbers.</summary>
        public static bool IsNewer(ushort candidate, ushort reference)
        {
            return unchecked((short)(candidate - reference)) > 0;
        }
    }
}
