using System.Diagnostics;

namespace GtaMp.Shared
{
    /// <summary>
    /// Monotonic clock abstraction. The game implementation and the headless client use
    /// <see cref="StopwatchClock"/>; unit tests use a fake clock so time-based interpolation
    /// can be verified without sleeping.
    /// </summary>
    public interface IClock
    {
        double NowSeconds { get; }
    }

    public sealed class StopwatchClock : IClock
    {
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();

        public double NowSeconds
        {
            get { return _stopwatch.Elapsed.TotalSeconds; }
        }
    }
}
