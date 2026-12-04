using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Shared;
using GtaVec3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Spawns one ped per remote player. The model is always checked with
    /// Model.IsInCdImage before World.CreatePed; if the preferred model is missing (a
    /// common problem with DLC/streamed peds) it tries a short list of safe base-game
    /// models and never throws into the network loop.
    ///
    /// Legacy/Enhanced note: model names and hashes are shared, but a few Enhanced
    /// installs have different DLC availability. The fallback list is deliberately made
    /// of base-game peds that exist in both versions.
    /// </summary>
    public sealed class ShvdnPedSpawner : IPedSpawner
    {
        private readonly Action<string> _log;
        private readonly List<string> _candidates = new List<string>();
        private readonly HashSet<string> _missingLogged = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public ShvdnPedSpawner(string preferredModel, Action<string> log)
        {
            _log = log;

            AddCandidate(preferredModel);
            AddCandidate("a_m_y_skater_01");
            AddCandidate("a_m_y_business_01");
            AddCandidate("a_m_y_hipster_01");
            AddCandidate("mp_m_freemode_01");
            AddCandidate("mp_f_freemode_01");
        }

        public IRemotePed TrySpawn(ushort playerId, PlayerState initialState)
        {
            if (initialState == null)
            {
                initialState = new PlayerState();
            }

            for (int i = 0; i < _candidates.Count; i++)
            {
                string name = _candidates[i];
                int hash = 0;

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

                if (hash == 0)
                {
                    LogMissingOnce(name, "hash generation returned 0");
                    continue;
                }

                try
                {
                    Model model = new Model(hash);
                    if (!model.IsInCdImage)
                    {
                        LogMissingOnce(name, "not present in the CD image");
                        continue;
                    }

                    if (!model.IsValid)
                    {
                        LogMissingOnce(name, "model is not valid");
                        continue;
                    }

                    model.Request(1000);
                    if (!model.IsLoaded)
                    {
                        model.MarkAsNoLongerNeeded();
                        LogMissingOnce(name, "model did not load within 1000 ms");
                        continue;
                    }

                    GtaVec3 position = ToGta(initialState.Position);
                    Ped ped = World.CreatePed(model, position, initialState.Heading);
                    model.MarkAsNoLongerNeeded();

                    if (ped == null || !ped.Exists())
                    {
                        LogMissingOnce(name, "World.CreatePed returned no ped");
                        continue;
                    }

                    ped.IsPersistent = true;
                    ped.BlockPermanentEvents = true;

                    // Remote peds are visual proxies in Milestone 1. Disabling collision
                    // stops them pushing the local player around; invincibility keeps a
                    // stray bullet from deleting the proxy until damage events exist.
                    try
                    {
                        Function.Call(Hash.SET_ENTITY_COLLISION, ped, false, false);
                        Function.Call(Hash.SET_ENTITY_INVINCIBLE, ped, true);
                        Function.Call(Hash.SET_PED_CAN_BE_TARGETTED, ped, false);
                        Function.Call(Hash.SET_PED_CAN_RAGDOLL, ped, false);
                    }
                    catch (Exception ex)
                    {
                        if (_log != null)
                        {
                            _log("Remote ped setup native failed (continuing): " + ex.Message);
                        }
                    }

                    if (_log != null)
                    {
                        _log("Spawned remote ped for player " + playerId + " using " + name);
                    }

                    return new ShvdnRemotePed(ped);
                }
                catch (Exception ex)
                {
                    LogMissingOnce(name, ex.GetType().Name + ": " + ex.Message);
                }
            }

            return null;
        }

        public void Delete(IRemotePed ped)
        {
            if (ped != null)
            {
                ped.Delete();
            }
        }

        private void AddCandidate(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return;
            }

            for (int i = 0; i < _candidates.Count; i++)
            {
                if (string.Equals(_candidates[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }

            _candidates.Add(name);
        }

        private void LogMissingOnce(string modelName, string reason)
        {
            if (_missingLogged.Contains(modelName))
            {
                return;
            }

            _missingLogged.Add(modelName);
            if (_log != null)
            {
                _log("Remote ped model '" + modelName + "' unavailable: " + reason);
            }
        }

        private static GtaVec3 ToGta(Vec3 value)
        {
            return new GtaVec3(value.X, value.Y, value.Z);
        }

        private sealed class ShvdnRemotePed : IRemotePed
        {
            private readonly Ped _ped;
            private bool _seated;

            public ShvdnRemotePed(Ped ped)
            {
                _ped = ped;
            }

            public bool IsValid
            {
                get { return _ped != null && _ped.Exists(); }
            }

            public int PedHandle
            {
                get { return IsValid ? _ped.Handle : 0; }
            }

            public void Apply(PlayerState state)
            {
                if (!IsValid || state == null)
                {
                    return;
                }

                // Milestone 2: while the ped rides in a remote vehicle proxy the vehicle
                // owns its transform, so writing position here would fight the car.
                if (_seated)
                {
                    return;
                }

                try
                {
                    // Position and heading are interpolated on the shared side at ~100 ms
                    // behind real time. Setting them every frame is intentional: GTA's
                    // physics should not be allowed to move a remote proxy away from the
                    // authoritative snapshot.
                    _ped.Position = ToGta(state.Position);
                    _ped.Heading = state.Heading;
                }
                catch
                {
                    // A ped can be invalidated by streaming between frames.
                }
            }

            public void SetSeated(bool seated)
            {
                if (_seated == seated)
                {
                    return;
                }

                _seated = seated;
                if (seated)
                {
                    return;
                }

                // Leaving the proxy vehicle: drop whatever seat task is left so the next
                // Apply() can place the ped on the ground again.
                try
                {
                    if (IsValid)
                    {
                        Function.Call(Hash.CLEAR_PED_TASKS_IMMEDIATELY, _ped);
                    }
                }
                catch
                {
                    // Cosmetic only.
                }
            }

            public void Delete()
            {
                try
                {
                    if (_ped != null && _ped.Exists())
                    {
                        _ped.Delete();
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
