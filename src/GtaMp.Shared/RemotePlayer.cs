namespace GtaMp.Shared
{
    /// <summary>
    /// Client-side view of another player. Game code only consumes the sampled state;
    /// this class contains no GTA calls and is fully unit-testable.
    /// </summary>
    public sealed class RemotePlayer
    {
        public RemotePlayer(ushort id, string displayName, GameVersionKind gameVersion, double lossWindowSeconds)
        {
            Id = id;
            DisplayName = displayName ?? string.Empty;
            GameVersion = gameVersion;
            Snapshots = new SnapshotBuffer();
            Loss = new PacketLossTracker(lossWindowSeconds);
        }

        public ushort Id { get; private set; }

        public string DisplayName { get; set; }

        public GameVersionKind GameVersion { get; set; }

        public SnapshotBuffer Snapshots { get; private set; }

        public PacketLossTracker Loss { get; private set; }

        public double LastStateTime { get; set; }

        public bool HasSnapshot
        {
            get { return Snapshots.Count > 0; }
        }

        public void OnState(PlayerState state, double arrivalTimeSeconds)
        {
            if (state == null)
            {
                return;
            }

            LastStateTime = arrivalTimeSeconds;
            Loss.OnPacket(state.Sequence, arrivalTimeSeconds);
            Snapshots.Add(arrivalTimeSeconds, state);
        }

        public PlayerState Sample(double nowSeconds, double interpolationDelaySeconds, double maxExtrapolationSeconds)
        {
            PlayerState sampled;
            if (!Snapshots.TrySample(nowSeconds - interpolationDelaySeconds, maxExtrapolationSeconds, out sampled))
            {
                return null;
            }

            return sampled;
        }
    }
}
