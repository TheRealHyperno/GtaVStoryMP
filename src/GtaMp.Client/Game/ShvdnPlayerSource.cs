using System;
using GTA;
using GTA.Native;
using GtaMp.Shared;
using GtaVec3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Reads the local story-mode player and converts GTA types to the wire model.
    /// All calls are wrapped in try/catch: a streaming hitch or a dead/replaced ped must
    /// never take down the script. No entity handles are read or sent.
    /// </summary>
    public sealed class ShvdnPlayerSource : IPlayerSource
    {
        private readonly Action<string> _log;
        private double _lastErrorLog;

        public ShvdnPlayerSource(Action<string> log)
        {
            _log = log;
        }

        public bool TryGetState(out PlayerState state)
        {
            state = null;

            try
            {
                Ped ped = GTA.Game.Player.Character;
                if (ped == null || !ped.Exists())
                {
                    return false;
                }

                PlayerState result = new PlayerState();
                result.Position = ToVec(ped.Position);
                result.Heading = ped.Heading;
                result.Velocity = ToVec(ped.Velocity);
                result.Health = Quantization.QuantizeHealth(ped.IsDead ? 0 : ped.Health);
                result.WeaponHash = unchecked((uint)Function.Call<int>(Hash.GET_SELECTED_PED_WEAPON, ped));

                // Milestone 3: send which character this actually is, so other players see
                // Franklin/Michael/Trevor instead of a stand-in model. Story mode lets the
                // player switch at any time, and this is read every tick, so the remote
                // side sees the switch within one state update.
                try
                {
                    result.PedModel = unchecked((uint)ped.Model.Hash);
                }
                catch
                {
                    result.PedModel = 0;
                }

                // Milestone 7: other machines spawn their own police to chase this proxy,
                // so the wanted level has to travel with it.
                try
                {
                    int wanted = GTA.Game.Player.Wanted.WantedLevel;
                    result.WantedLevel = (byte)(wanted < 0 ? 0 : (wanted > 5 ? 5 : wanted));
                }
                catch
                {
                    result.WantedLevel = 0;
                }

                // Milestone 8: aim pitch, so remote tracers point where we point. Relative
                // camera pitch is exactly what changes when you aim up or down a slope.
                try
                {
                    result.AimPitch = Function.Call<float>(Hash.GET_GAMEPLAY_CAM_RELATIVE_PITCH);
                }
                catch
                {
                    result.AimPitch = 0f;
                }

                bool inVehicle = false;
                Vehicle vehicle = null;
                try
                {
                    inVehicle = ped.IsInVehicle();
                    if (inVehicle)
                    {
                        vehicle = ped.CurrentVehicle;
                    }
                }
                catch
                {
                    inVehicle = false;
                    vehicle = null;
                }

                if (inVehicle && vehicle != null && vehicle.Exists())
                {
                    result.InVehicle = true;
                    result.VehicleModel = unchecked((uint)vehicle.Model.Hash);
                    result.SeatIndex = Quantization.QuantizeSeatIndex((int)ped.SeatIndex);
                    result.VehiclePosition = ToVec(vehicle.Position);
                    result.VehicleRotation = ToVec(vehicle.Rotation);
                    result.VehicleSpeed = vehicle.Speed;
                    result.Movement = MovementState.Idle;
                }
                else
                {
                    result.InVehicle = false;
                    result.Movement = ReadMovementState(ped);
                }

                state = result;
                return true;
            }
            catch (Exception ex)
            {
                // Avoid filling the log if the game is in a transient state every frame.
                double now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
                if (now - _lastErrorLog > 5.0)
                {
                    _lastErrorLog = now;
                    if (_log != null)
                    {
                        _log("Could not read local player state: " + ex.GetType().Name + ": " + ex.Message);
                    }
                }

                return false;
            }
        }

        private static MovementState ReadMovementState(Ped ped)
        {
            // These properties exist on both Legacy and Enhanced SHVDN3. The ordering is
            // intentional: shooting/aiming take priority over locomotion.
            if (ped.IsShooting)
            {
                return MovementState.Shoot;
            }

            if (ped.IsAiming)
            {
                return MovementState.Aim;
            }

            if (ped.IsSprinting)
            {
                return MovementState.Sprint;
            }

            if (ped.IsRunning)
            {
                return MovementState.Run;
            }

            if (ped.IsWalking)
            {
                return MovementState.Walk;
            }

            return MovementState.Idle;
        }

        private static Vec3 ToVec(GtaVec3 value)
        {
            return new Vec3(value.X, value.Y, value.Z);
        }
    }
}
