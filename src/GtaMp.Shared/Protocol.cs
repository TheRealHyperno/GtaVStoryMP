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
        Pong = 7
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
        public const int MaxPacketBytes = 512;

        public const double DefaultStateSendHz = 25.0;
        public const double DefaultInterpolationDelaySeconds = 0.100;
        public const double DefaultMaxExtrapolationSeconds = 0.500;
        public const double DefaultPacketLossWindowSeconds = 5.0;
        public const double DefaultPingIntervalSeconds = 1.0;
    }
}
