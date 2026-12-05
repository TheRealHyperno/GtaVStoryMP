namespace GtaMp.Shared
{
    /// <summary>
    /// Which executable the client is attached to. This is sent in the handshake and only
    /// used for logging/diagnostics in Milestone 1; the wire format and gameplay rules are
    /// intentionally identical for both versions.
    /// </summary>
    public enum GameVersionKind : byte
    {
        Unknown = 0,
        Legacy = 1,
        Enhanced = 2
    }

    public enum GameVersionPreference
    {
        Auto = 0,
        Legacy = 1,
        Enhanced = 2
    }

    public enum MovementState : byte
    {
        Idle = 0,
        Walk = 1,
        Run = 2,
        Sprint = 3,
        Aim = 4,
        Shoot = 5
    }

    /// <summary>
    /// Transport-independent delivery hint. LiteNetLib maps these to
    /// DeliveryMethod.ReliableOrdered and DeliveryMethod.UnreliableSequenced.
    /// </summary>
    public enum PacketDelivery
    {
        ReliableOrdered = 0,
        UnreliableSequenced = 1
    }

    public enum PacketType : byte
    {
        HandshakeRequest = 1,
        HandshakeResponse = 2,
        StateUpdate = 3,
        PlayerJoined = 4,
        PlayerLeft = 5,
        Ping = 6,
        Pong = 7,

        /// <summary>
        /// Milestone 4. Sent by the player who landed a hit, routed by the server to the
        /// player who was hit. The victim stays authoritative over their own health.
        /// </summary>
        Damage = 8,

        /// <summary>
        /// Milestone 6. Broadcast by whichever client currently owns the shared clock and
        /// weather, so everybody stands in the same time of day and the same weather.
        /// </summary>
        WorldState = 9,

        /// <summary>
        /// Milestone 8. An explosion in the sender's world, replayed visually on every
        /// other machine with zero damage.
        /// </summary>
        Explosion = 10,

        /// <summary>
        /// Milestone 8. One line of chat from a player, relayed to everybody.
        /// </summary>
        Chat = 11
    }

    public static class Protocol
    {
        /// <summary>Bump whenever a packet layout changes. Servers reject other versions.</summary>
        public const ushort Version = 1;

        /// <summary>LiteNetLib connection key. Not a security feature.</summary>
        public const string ConnectionKey = "GtaVStoryMP-1";

        public const int DefaultPort = 27015;
        public const int ControlChannel = 0;
        public const int StateChannel = 1;

        public const int MaxDisplayNameBytes = 32;
        public const int MaxReasonBytes = 128;
        public const int MaxChatBytes = 96;
        public const int MaxPacketBytes = 512;

        /// <summary>
        /// Milestone 4. Largest single hit a client will apply from a Damage packet, and
        /// the largest a sender is allowed to report. Story-mode weapons top out well
        /// below this; the clamp only exists so a malicious peer cannot one-shot.
        /// </summary>
        public const int MaxDamagePerHit = 250;

        public const double DefaultStateSendHz = 25.0;
        public const double DefaultInterpolationDelaySeconds = 0.100;
        public const double DefaultMaxExtrapolationSeconds = 0.500;
        public const double DefaultPacketLossWindowSeconds = 5.0;
        public const double DefaultPingIntervalSeconds = 1.0;
    }
}
