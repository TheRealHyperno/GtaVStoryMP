using System.Collections.Generic;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>Reads the local story-mode player. The only place that touches GTA for state.</summary>
    public interface IPlayerSource
    {
        bool TryGetState(out PlayerState state);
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

        void Apply(PlayerState state);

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
