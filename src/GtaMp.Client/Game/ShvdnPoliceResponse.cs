using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;
using GtaVec3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 7. Spawns local police that chase a remote player's proxy while that
    /// player is wanted.
    ///
    /// Cops are spawned entities, not values that can be copied between machines - the
    /// officer shooting at you in your world does not exist in anybody else's. So this
    /// does not stream police: it reads the wanted level riding in the state packet and
    /// recreates a response locally, aimed at the proxy. Every machine does the same for
    /// its own copy of the proxy, which is why the wanted player still only takes the
    /// damage their own vanilla officers deal them - remote cops are theatre, on purpose,
    /// because reporting their hits too would double-count against the sender.
    /// </summary>
    public sealed class ShvdnPoliceResponse : IPoliceResponse
    {
        private const int MaxCops = 8;
        private const int MaxCruisers = 3;
        private const float SpawnRange = 22f;
        private const float ReinforceDistance = 90f;
        private const double RetaskInterval = 2.0;
        private const double ReinforceInterval = 10.0;

        private static readonly string[] CopModels = { "s_m_y_cop_01", "s_m_y_cop_02", "s_f_y_cop_01" };

        private readonly Action<string> _log;

        /// <summary>Per remote player: the cops and cruisers hunting their proxy.</summary>
        private sealed class Response
        {
            public readonly List<Ped> Cops = new List<Ped>();
            public readonly List<Vehicle> Cruisers = new List<Vehicle>();
            public double NextRetaskAt;
            public double NextReinforceAt;
        }

        private readonly Dictionary<ushort, Response> _responses =
            new Dictionary<ushort, Response>();

        private int _copModel;
        private int _cruiserModel;
        private int _pistolHash;
        private bool _modelsResolved;

        public ShvdnPoliceResponse(Action<string> log)
        {
            _log = log;
        }

        public void Update(ushort playerId, int pedHandle, byte wantedLevel, double nowSeconds)
        {
            if (wantedLevel == 0)
            {
                Forget(playerId);
                return;
            }

            if (pedHandle == 0)
            {
                // The proxy is mid-respawn (a character switch, most likely). Hold the
                // response rather than tearing it down and respawning it next tick.
                return;
            }

            ResolveModels();
            Response response = GetOrCreate(playerId);

            int wantedCops = Math.Min(wantedLevel * 2, MaxCops);
            int wantedCruisers = Math.Min((int)wantedLevel, MaxCruisers);

            GtaVec3 anchor = Function.Call<GtaVec3>(Hash.GET_ENTITY_COORDS, pedHandle, false);

            EnsureCops(response, wantedCops, anchor);
            EnsureCruisers(response, wantedCruisers, anchor);

            // Officers lose their target handle when the proxy respawns, and they simply
            // stop moving once the fight drifts away, so re-point and reinforce.
            if (nowSeconds >= response.NextRetaskAt)
            {
                response.NextRetaskAt = nowSeconds + RetaskInterval;
                Retask(response, pedHandle);
            }

            if (nowSeconds >= response.NextReinforceAt)
            {
                response.NextReinforceAt = nowSeconds + ReinforceInterval;
                Reinforce(response, anchor, wantedCops);
            }
        }

        public void Forget(ushort playerId)
        {
            Response response;
            if (!_responses.TryGetValue(playerId, out response))
            {
                return;
            }

            _responses.Remove(playerId);

            for (int i = 0; i < response.Cops.Count; i++)
            {
                DeletePed(response.Cops[i]);
            }

            for (int i = 0; i < response.Cruisers.Count; i++)
            {
                DeleteVehicle(response.Cruisers[i]);
            }

            response.Cops.Clear();
            response.Cruisers.Clear();
        }

        private Response GetOrCreate(ushort playerId)
        {
            Response response;
            if (!_responses.TryGetValue(playerId, out response))
            {
                response = new Response();
                _responses[playerId] = response;
            }

            return response;
        }

        private void EnsureCops(Response response, int wantedCops, GtaVec3 anchor)
        {
            // Drop the dead first so the count below reflects living officers.
            for (int i = response.Cops.Count - 1; i >= 0; i--)
            {
                if (response.Cops[i] == null || !response.Cops[i].Exists())
                {
                    response.Cops.RemoveAt(i);
                }
            }

            while (response.Cops.Count < wantedCops)
            {
                Ped cop = SpawnCop(anchor, response.Cops.Count);
                if (cop == null)
                {
                    break;
                }

                response.Cops.Add(cop);
            }

            while (response.Cops.Count > wantedCops)
            {
                int last = response.Cops.Count - 1;
                DeletePed(response.Cops[last]);
                response.Cops.RemoveAt(last);
            }
        }

        private void EnsureCruisers(Response response, int wantedCruisers, GtaVec3 anchor)
        {
            for (int i = response.Cruisers.Count - 1; i >= 0; i--)
            {
                if (response.Cruisers[i] == null || !response.Cruisers[i].Exists())
                {
                    response.Cruisers.RemoveAt(i);
                }
            }

            while (response.Cruisers.Count < wantedCruisers)
            {
                Vehicle cruiser = SpawnCruiser(anchor, response.Cruisers.Count);
                if (cruiser == null)
                {
                    break;
                }

                response.Cruisers.Add(cruiser);
            }

            while (response.Cruisers.Count > wantedCruisers)
            {
                int last = response.Cruisers.Count - 1;
                DeleteVehicle(response.Cruisers[last]);
                response.Cruisers.RemoveAt(last);
            }
        }

        private void Retask(Response response, int pedHandle)
        {
            foreach (Ped cop in response.Cops)
            {
                if (cop == null || !cop.Exists() || cop.IsDead)
                {
                    continue;
                }

                try
                {
                    Function.Call(Hash.TASK_COMBAT_PED, cop, pedHandle, 0, 16);
                }
                catch
                {
                    // A failed retask just leaves the officer standing; the next one
                    // retries in RetaskInterval.
                }
            }
        }

        private void Reinforce(Response response, GtaVec3 anchor, int wantedCops)
        {
            for (int i = 0; i < response.Cops.Count; i++)
            {
                Ped cop = response.Cops[i];
                if (cop == null || !cop.Exists())
                {
                    continue;
                }

                if (cop.Position.DistanceTo(anchor) > ReinforceDistance)
                {
                    // Way behind: treat them as a fresh unit arriving from off-screen
                    // rather than making them jog across two districts.
                    DeletePed(cop);
                    response.Cops[i] = SpawnCop(anchor, i);
                }
            }
        }

        private Ped SpawnCop(GtaVec3 anchor, int index)
        {
            if (_copModel == 0)
            {
                return null;
            }

            try
            {
                Model model = new Model(_copModel);
                if (!model.IsInCdImage || !model.IsValid)
                {
                    return null;
                }

                model.Request(2000);
                if (!model.IsLoaded)
                {
                    model.MarkAsNoLongerNeeded();
                    return null;
                }

                double angle = (index * 2.399963) % 6.28318;   // golden-angle spread
                GtaVec3 spot = anchor + new GtaVec3(
                    (float)Math.Cos(angle) * SpawnRange,
                    (float)Math.Sin(angle) * SpawnRange,
                    0f);

                Ped cop = World.CreatePed(model, spot);
                model.MarkAsNoLongerNeeded();
                if (cop == null || !cop.Exists())
                {
                    return null;
                }

                cop.IsPersistent = true;
                cop.BlockPermanentEvents = true;
                cop.MaxHealth = 200;
                cop.Health = 200;

                try
                {
                    Function.Call(Hash.SET_PED_RELATIONSHIP_GROUP_HASH, cop, _copModel);
                    Function.Call(Hash.SET_PED_AS_ENEMY, cop, true);
                    Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, cop, 46, true);
                    Function.Call(Hash.SET_PED_COMBAT_ATTRIBUTES, cop, 5, true);
                    if (_pistolHash != 0)
                    {
                        Function.Call(Hash.GIVE_WEAPON_TO_PED, cop, _pistolHash, 500, false, true);
                    }
                }
                catch
                {
                    // Loadout is cosmetic; the combat task is what matters.
                }

                return cop;
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log("Could not spawn a police officer: " + ex.Message);
                }

                return null;
            }
        }

        private Vehicle SpawnCruiser(GtaVec3 anchor, int index)
        {
            if (_cruiserModel == 0)
            {
                return null;
            }

            try
            {
                Model model = new Model(_cruiserModel);
                if (!model.IsInCdImage || !model.IsValid)
                {
                    return null;
                }

                model.Request(3000);
                if (!model.IsLoaded)
                {
                    model.MarkAsNoLongerNeeded();
                    return null;
                }

                double angle = (index * 2.09439) % 6.28318;
                GtaVec3 spot = anchor + new GtaVec3(
                    (float)Math.Cos(angle) * (SpawnRange + 10f),
                    (float)Math.Sin(angle) * (SpawnRange + 10f),
                    0f);

                Vehicle cruiser = World.CreateVehicle(model, spot);
                model.MarkAsNoLongerNeeded();
                if (cruiser == null || !cruiser.Exists())
                {
                    return null;
                }

                cruiser.IsPersistent = true;

                try
                {
                    // Lights and siren sell the response for almost no risk; driving them
                    // into position would need route AI that has to be watched in-game.
                    // No SHVDN property for sirens on this build; the native is stable.
                    Function.Call(Hash.SET_VEHICLE_SIREN, cruiser, true);
                    Function.Call(Hash.SET_VEHICLE_ENGINE_ON, cruiser, true, true, false);
                    Function.Call(Hash.SET_VEHICLE_ON_GROUND_PROPERLY, cruiser);
                }
                catch
                {
                    // Cosmetic only.
                }

                return cruiser;
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log("Could not spawn a police cruiser: " + ex.Message);
                }

                return null;
            }
        }

        private void ResolveModels()
        {
            if (_modelsResolved)
            {
                return;
            }

            try
            {
#pragma warning disable 618
                _copModel = GTA.Game.GenerateHash(CopModels[0]);
                _cruiserModel = GTA.Game.GenerateHash("police");
                _pistolHash = GTA.Game.GenerateHash("WEAPON_PISTOL");
#pragma warning restore 618
                _modelsResolved = true;
            }
            catch
            {
                _copModel = 0;
                _cruiserModel = 0;
                _pistolHash = 0;
            }
        }

        private static void DeletePed(Ped ped)
        {
            try
            {
                if (ped != null && ped.Exists())
                {
                    ped.Delete();
                }
            }
            catch
            {
                // Already gone.
            }
        }

        private static void DeleteVehicle(Vehicle vehicle)
        {
            try
            {
                if (vehicle != null && vehicle.Exists())
                {
                    vehicle.Delete();
                }
            }
            catch
            {
                // Already gone.
            }
        }
    }
}
