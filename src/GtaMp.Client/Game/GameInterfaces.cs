using System.Collections.Generic;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>Reads the local story-mode player. The only place that touches GTA for state.</summary>
    public interface IPlayerSource
    {
        bool TryGetState(out PlayerState state);
    }

    /// <summary>A single landed hit, as detected on the shooter's machine (Milestone 4).</summary>
    public struct OutgoingDamage
    {
        public ushort VictimPlayerId;
        public uint WeaponHash;
        public int Amount;
    }

    /// <summary>
    /// Milestone 4. Detects hits the local player landed on remote ped proxies. The
    /// shooter's machine is the only one that knows a bullet connected, so it reports the
    /// hit and the victim decides what it does to their own health.
    /// </summary>
    public interface IDamageSource
    {
        /// <summary>
        /// Drains pending hits. Returns an empty list when nothing happened. The local
        /// player's current weapon is supplied because the game records the hit on the
        /// proxy but not which of the local player's weapons caused it.
        /// </summary>
        List<OutgoingDamage> Collect(IReadOnlyDictionary<ushort, IRemotePed> proxies, uint localWeaponHash);
    }

    /// <summary>Milestone 4. Applies reported damage to the local player.</summary>
    public interface IPlayerDamage
    {
        /// <summary>Applies damage to the local player, if that is possible right now.</summary>
        bool Apply(int amount, uint weaponHash);
    }

    /// <summary>
    /// Milestone 5. Keeps a remote ped's weapon on screen and plays its gunfire, so
    /// fights look and sound like fights instead of people silently flinching.
    /// </summary>
    public interface IGunfireSource
    {
        /// <summary>
        /// Drives weapon visuals and gunshot playback for one remote player. A zero
        /// <paramref name="pedHandle"/> means the proxy does not exist right now.
        /// </summary>
        void Update(ushort playerId, int pedHandle, PlayerState state, double nowSeconds);

        /// <summary>Drops the tracked weapon state for a player who left or respawned.</summary>
        void Forget(ushort playerId);
    }

    /// <summary>
    /// Milestone 6. Reads and applies the shared time of day and weather.
    /// </summary>
    public interface IWorldState
    {
        /// <summary>Reads local time and weather to broadcast (world owner only).</summary>
        void Read(out int minuteOfDay, out byte weatherId);

        /// <summary>Applies a received world state.</summary>
        void Apply(int minuteOfDay, byte weatherId);
    }

    /// <summary>
    /// Milestone 7. Spawns local police to chase a remote player's proxy while that
    /// player is wanted.
    /// </summary>
    public interface IPoliceResponse
    {
        /// <summary>
        /// Keeps the response sized to <paramref name="wantedLevel"/> and pointed at the
        /// proxy. A zero <paramref name="pedHandle"/> means the proxy is mid-respawn.
        /// </summary>
        void Update(ushort playerId, int pedHandle, byte wantedLevel, double nowSeconds);

        /// <summary>Tears the response down when the player leaves or is no longer wanted.</summary>
        void Forget(ushort playerId);
    }

    /// <summary>
    /// Milestone 8. Chat: text entry, history and rendering.
    /// </summary>
    public interface IChat
    {
        bool IsTyping { get; }

        /// <summary>Opens the text entry keyboard.</summary>
        void Open();

        /// <summary>
        /// Polls input and draws history. Returns the message to send, or null.
        /// </summary>
        string Update(double nowSeconds);

        /// <summary>Adds a received line to the history.</summary>
        void AddLine(string senderName, string message);

        /// <summary>Adds a line the local player just said, so it echoes locally too.</summary>
        void AddLocalLine(string senderName, string message);
    }

    /// <summary>
    /// Milestone 8. Draws a player's name above their proxy.
    /// </summary>
    public interface INameplates
    {
        void Draw(IReadOnlyDictionary<ushort, IRemotePed> proxies,
                  IReadOnlyDictionary<ushort, RemotePlayer> players);
    }

    /// <summary>
    /// Milestone 8. Detects explosions in this world so they can be shared.
    /// </summary>
    public interface IExplosionDetector
    {
        /// <summary>Drains detected explosions. Returns an empty list when none.</summary>
        List<ExplosionPacket> Collect();
    }

    /// <summary>Spawns and updates remote peds. Fake implementations can be used in tests.</summary>
    public interface IPedSpawner
    {
        IRemotePed TrySpawn(ushort playerId, PlayerState initialState);

        void Delete(IRemotePed ped);
    }

    public interface IRemotePed
    {
        bool IsValid { get; }

        /// <summary>
        /// Runtime entity handle. Milestone 2 uses it to place the ped inside a remote
        /// vehicle proxy without leaking SHVDN types through this interface.
        /// </summary>
        int PedHandle { get; }

        /// <summary>Milestone 4. Registers damage the local player just dealt to this proxy.</summary>
        /// <returns>The damage dealt, or -1 when the proxy was not damaged.</returns>
        int TakeLocalDamage();

        /// <summary>
        /// Milestone 6. Applies the snapshot, including locomotion: a moving proxy is
        /// driven by a real walk/run task rather than dragged, so it animates.
        /// </summary>
        void Apply(PlayerState state, double nowSeconds);

        /// <summary>
        /// Milestone 2. While seated the ped rides in a remote vehicle proxy, so its own
        /// transform must not be written any more or it would fight the vehicle.
        /// </summary>
        void SetSeated(bool seated);

        void Delete();
    }

    /// <summary>Spawns and updates the vehicle a remote player is riding in (Milestone 2).</summary>
    public interface IVehicleSpawner
    {
        IRemoteVehicle TrySpawn(PlayerState initialState);

        void Delete(IRemoteVehicle vehicle);
    }

    public interface IRemoteVehicle
    {
        bool IsValid { get; }

        int VehicleHandle { get; }

        void Apply(PlayerState state);

        /// <summary>Moves a remote ped proxy into this vehicle's given seat.</summary>
        bool Seat(IRemotePed ped, byte seatIndex);

        void Delete();
    }

    public interface IOverlay
    {
        void Draw(IReadOnlyList<string> lines);
    }

    public interface IGameEnvironment
    {
        GameVersionKind GameVersion { get; }

        string Detail { get; }
    }
}
