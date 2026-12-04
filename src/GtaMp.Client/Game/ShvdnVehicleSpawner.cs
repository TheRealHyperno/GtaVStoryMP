using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Shared;
using GtaVec3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Spawns the vehicle a remote player is riding in, from the model hash the wire
    /// packet has carried since Milestone 1. One proxy vehicle per remote player.
    ///
    /// The proxy is a visual only, exactly like the remote peds: no collision, locked
    /// doors, invincible, and its transform is overwritten from the authoritative
    /// snapshot every frame so GTA physics can never drift it away from the sender.
    /// Nothing is networked about it - no NETWORK_* natives, entity handles never leave
    /// this machine.
    ///
    /// If the sender's model is not in this install's CD image (DLC the receiver does
    /// not own) a base-game vehicle is substituted and the substitution is logged once,
    /// mirroring how the ped spawner degrades.
    /// </summary>
    public sealed class ShvdnVehicleSpawner : IVehicleSpawner
    {
        private static readonly string[] FallbackModels =
        {
            "washington",
            "intruder",
            "premier",
            "stanier"
        };

        private readonly Action<string> _log;
        private readonly HashSet<uint> _missingLogged = new HashSet<uint>();
        private readonly HashSet<uint> _substitutedLogged =
            new HashSet<uint>();

        public ShvdnVehicleSpawner(Action<string> log)
        {
            _log = log;
        }

        public IRemoteVehicle TrySpawn(PlayerState initialState)
        {
            if (initialState == null || !initialState.InVehicle || initialState.VehicleModel == 0)
            {
                return null;
            }

            GtaVec3 position = ToGta(initialState.VehiclePosition);
            float heading = initialState.VehicleRotation.Z;

            // The real model first, then base-game substitutes.
            List<int> candidates = new List<int>();
            candidates.Add(unchecked((int)initialState.VehicleModel));
            foreach (string name in FallbackModels)
            {
                int hash;
                try
                {
#pragma warning disable 618
                    hash = GTA.Game.GenerateHash(name);
#pragma warning restore 618
                }
                catch
                {
                    hash = 0;
                }

                if (hash != 0)
                {
                    candidates.Add(hash);
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                int hash = candidates[i];
                bool substitute = i > 0;

                try
                {
                    Model model = new Model(hash);
                    if (!model.IsInCdImage || !model.IsValid)
                    {
                        LogModel(hash, "not present in the CD image");
                        continue;
                    }

                    model.Request(2000);
                    if (!model.IsLoaded)
                    {
                        model.MarkAsNoLongerNeeded();
                        LogModel(hash, "did not load in time");
                        continue;
                    }

                    Vehicle vehicle = World.CreateVehicle(model, position, heading);
                    model.MarkAsNoLongerNeeded();

                    if (vehicle == null || !vehicle.Exists())
                    {
                        LogModel(hash, "World.CreateVehicle returned nothing");
                        continue;
                    }

                    vehicle.IsPersistent = true;
                    vehicle.Rotation = ToGta(initialState.VehicleRotation);

                    // Visual proxy: no physics ownership, no interaction, no damage.
                    try
                    {
                        Function.Call(Hash.SET_ENTITY_COLLISION, vehicle, false, false);
                        Function.Call(Hash.SET_ENTITY_INVINCIBLE, vehicle, true);
                        Function.Call(Hash.SET_VEHICLE_DOORS_LOCKED, vehicle, 2);
                        Function.Call(Hash.SET_VEHICLE_NEEDS_TO_BE_HOTWIRED, vehicle, false);
                        Function.Call(Hash.SET_VEHICLE_ENGINE_ON, vehicle, true, true, false);
                        Function.Call(Hash.SET_ENTITY_PROOFS, vehicle, true, true, true, true, true, true, true, false);
                        Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, vehicle);
                    }
                    catch (Exception ex)
                    {
                        if (_log != null)
                        {
                            _log("Remote vehicle setup native failed (continuing): " + ex.Message);
                        }
                    }

                    if (substitute)
                    {
                        if (_substitutedLogged.Add(initialState.VehicleModel) && _log != null)
                        {
                            _log(
                                "Remote vehicle model 0x" + initialState.VehicleModel.ToString("X8")
                                + " is not in this install; substituted a base-game car.");
                        }
                    }
                    else if (_log != null)
                    {
                        _log("Spawned remote vehicle 0x" + hash.ToString("X8"));
                    }

                    return new ShvdnRemoteVehicle(vehicle);
                }
                catch (Exception ex)
                {
                    LogModel(hash, ex.GetType().Name + ": " + ex.Message);
                }
            }

            return null;
        }

        public void Delete(IRemoteVehicle vehicle)
        {
            if (vehicle != null)
            {
                vehicle.Delete();
            }
        }

        private void LogModel(int hash, string reason)
        {
            if (_missingLogged.Add(unchecked((uint)hash)) && _log != null)
            {
                _log("Remote vehicle model 0x" + hash.ToString("X8") + " unavailable: " + reason);
            }
        }

        private static GtaVec3 ToGta(Vec3 value)
        {
            return new GtaVec3(value.X, value.Y, value.Z);
        }

        private sealed class ShvdnRemoteVehicle : IRemoteVehicle
        {
            private readonly Vehicle _vehicle;

            public ShvdnRemoteVehicle(Vehicle vehicle)
            {
                _vehicle = vehicle;
            }

            public bool IsValid
            {
                get { return _vehicle != null && _vehicle.Exists(); }
            }

            public int VehicleHandle
            {
                get { return _vehicle != null && _vehicle.Exists() ? _vehicle.Handle : 0; }
            }

            public void Apply(PlayerState state)
            {
                if (!IsValid || state == null)
                {
                    return;
                }

                try
                {
                    // Same rule as the peds: the sender is authoritative, so the proxy is
                    // driven straight onto the interpolated snapshot every frame.
                    _vehicle.Position = ToGta(state.VehiclePosition);
                    _vehicle.Rotation = ToGta(state.VehicleRotation);
                }
                catch
                {
                    // Streaming can invalidate the entity between frames.
                }
            }

            public bool Seat(IRemotePed ped, byte seatIndex)
            {
                if (!IsValid || ped == null || !ped.IsValid)
                {
                    return false;
                }

                try
                {
                    // Quantization maps SHVDN's -1 driver seat onto 0, so undo that here.
                    int seat = Quantization.DequantizeSeatIndex(seatIndex);
                    Function.Call(Hash.SET_PED_INTO_VEHICLE, ped.PedHandle, _vehicle.Handle, seat);
                    return true;
                }
                catch
                {
                    return false;
                }
            }

            public void Delete()
            {
                try
                {
                    if (_vehicle != null && _vehicle.Exists())
                    {
                        _vehicle.Delete();
                    }
                }
                catch
                {
                    // Already gone.
                }
            }
        }
    }
}
