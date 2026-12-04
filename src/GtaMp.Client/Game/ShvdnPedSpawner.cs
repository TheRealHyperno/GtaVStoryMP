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

            // Milestone 3: the sender's own character model comes first, so players look
            // like Franklin/Michael/Trevor rather than a stand-in. The configured model
            // and the base-game fallbacks below cover a sender whose model this install
            // cannot stream (for example a mission-specific ped).
            List<int> hashes = new List<int>();
            List<string> labels = new List<string>();

            if (initialState.PedModel != 0)
            {
                hashes.Add(unchecked((int)initialState.PedModel));
                labels.Add("sender model 0x" + initialState.PedModel.ToString("X8"));
            }

            for (int i = 0; i < _candidates.Count; i++)
            {
                int hash;
                try
                {
#pragma warning disable 618
                    hash = GTA.Game.GenerateHash(_candidates[i]);
#pragma warning restore 618
                }
                catch
                {
                    hash = 0;
                }

                if (hash == 0)
                {
                    LogMissingOnce(_candidates[i], "hash generation returned 0");
                    continue;
                }

                bool duplicate = false;
                for (int j = 0; j < hashes.Count; j++)
                {
                    if (hashes[j] == hash)
                    {
                        duplicate = true;
                        break;
                    }
                }

                if (!duplicate)
                {
                    hashes.Add(hash);
                    labels.Add(_candidates[i]);
                }
            }

            for (int i = 0; i < hashes.Count; i++)
            {
                int hash = hashes[i];
                string label = labels[i];

                try
                {
                    Model model = new Model(hash);
                    if (!model.IsInCdImage)
                    {
                        LogMissingOnce(label, "not present in the CD image");
                        continue;
                    }

                    if (!model.IsValid)
                    {
                        LogMissingOnce(label, "model is not valid");
                        continue;
                    }

                    model.Request(1000);
                    if (!model.IsLoaded)
                    {
                        model.MarkAsNoLongerNeeded();
                        LogMissingOnce(label, "model did not load within 1000 ms");
                        continue;
                    }

                    GtaVec3 position = ToGta(initialState.Position);
                    Ped ped = World.CreatePed(model, position, initialState.Heading);
                    model.MarkAsNoLongerNeeded();

                    if (ped == null || !ped.Exists())
                    {
                        LogMissingOnce(label, "World.CreatePed returned no ped");
                        continue;
                    }

                    ped.IsPersistent = true;
                    ped.BlockPermanentEvents = true;
                    ped.MaxHealth = ShvdnRemotePed.ReservoirHealth;
                    ped.Health = ShvdnRemotePed.ReservoirHealth;

                    // Remote peds are now combat targets, not just visuals, so they have
                    // to be solid and aimable: with collision off, bullets pass straight
                    // through them, and CAN_BE_TARGETTED off meant aim assist could never
                    // lock on. Both were Milestone 1 placeholders from before damage
                    // existed. The cost is that a proxy can shove the local player, but
                    // the authoritative position write corrects that every frame.
                    try
                    {
                        Function.Call(Hash.SET_ENTITY_COLLISION, ped, true, false);
                        Function.Call(Hash.SET_PED_CAN_BE_TARGETTED, ped, true);
                        Function.Call(Hash.SET_PED_CAN_RAGDOLL, ped, false);
                        Function.Call(Hash.SET_PED_SUFFERS_CRITICAL_HITS, ped, false);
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
                        _log("Spawned remote ped for player " + playerId + " using " + label);
                    }

                    return new ShvdnRemotePed(ped);
                }
                catch (Exception ex)
                {
                    LogMissingOnce(label, ex.GetType().Name + ": " + ex.Message);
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
            /// <summary>
            /// Health the proxy holds between hits so that <c>full - current</c> measures a
            /// landed hit. Deliberately its own value, unrelated to the sender's health.
            /// </summary>
            internal const int ReservoirHealth = 200;

            /// <summary>How often a walking proxy's task is re-pointed at the sender.</summary>
            private const double RetargetInterval = 0.25;

            /// <summary>How far ahead of the sender the task is aimed, in seconds.</summary>
            private const float LeadSeconds = 0.35f;

            /// <summary>Divergence past which the proxy snaps instead of walking back.</summary>
            private const float SnapDistance = 5f;

            private readonly Ped _ped;
            private bool _seated;
            private bool _dead;
            private bool _taskActive;
            private double _nextRetargetAt;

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

            public int TakeLocalDamage()
            {
                if (!IsValid)
                {
                    return -1;
                }

                try
                {
                    Ped local = GTA.Game.Player.Character;
                    if (local == null || !local.Exists())
                    {
                        return -1;
                    }

                    // True from the moment a hit lands until it is explicitly cleared, so
                    // drain it here rather than letting one bullet report for many frames.
                    bool damaged;
                    try
                    {
                        damaged = Function.Call<bool>(
                            Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, _ped, local, false);
                    }
                    catch
                    {
                        damaged = Function.Call<bool>(
                            Hash.HAS_ENTITY_BEEN_DAMAGED_BY_ENTITY, _ped, local);
                    }

                    if (!damaged)
                    {
                        return -1;
                    }

                    // The proxy keeps a known full reservoir, so the drop measures the hit
                    // without caring what weapon it was or whether armor was involved.
                    int amount = ReservoirHealth - _ped.Health;
                    ClearDamageRecords();

                    // A big enough hit can kill the proxy locally, but the sender's own
                    // health is what actually decides death, so bring it straight back.
                    if (_ped.IsDead)
                    {
                        _ped.Resurrect();
                    }

                    try
                    {
                        _ped.MaxHealth = ReservoirHealth;
                        _ped.Health = ReservoirHealth;
                    }
                    catch
                    {
                        // Health writes can fail on a streaming entity.
                    }

                    if (amount <= 0)
                    {
                        return -1;
                    }

                    if (amount > Protocol.MaxDamagePerHit)
                    {
                        amount = Protocol.MaxDamagePerHit;
                    }

                    return amount;
                }
                catch
                {
                    return -1;
                }
            }

            private void ClearDamageRecords()
            {
                try
                {
                    Function.Call(Hash.CLEAR_PED_LAST_WEAPON_DAMAGE, _ped);
                }
                catch
                {
                    // Older SHVDN builds may not expose the hash; not fatal.
                }

                try
                {
                    Function.Call(Hash.CLEAR_ENTITY_LAST_DAMAGE_ENTITY, _ped);
                }
                catch
                {
                    // Not fatal either.
                }
            }

            public void Apply(PlayerState state, double nowSeconds)
            {
                if (!IsValid || state == null)
                {
                    return;
                }

                SyncDeath(state);

                // Milestone 2: while the ped rides in a remote vehicle proxy the vehicle
                // owns its transform, so writing position here would fight the car.
                if (_seated || _dead)
                {
                    return;
                }

                try
                {
                    UpdateLocomotion(state, nowSeconds);
                }
                catch
                {
                    // A ped can be invalidated by streaming between frames.
                }
            }

            /// <summary>
            /// Milestone 6. Makes the proxy actually walk and run instead of sliding.
            ///
            /// Writing Position every frame is what made remote players ice-skate: the
            /// ped never had a reason to play a locomotion clip. Now a moving proxy is
            /// given a real go-straight task toward where the sender is heading, which
            /// animates walk/run/sprint on its own, and the position write is reserved for
            /// standing still and for snapping after a lag spike or teleport.
            /// </summary>
            private void UpdateLocomotion(PlayerState state, double nowSeconds)
            {
                GtaVec3 target = ToGta(state.Position);
                float distance = _ped.Position.DistanceTo(target);

                // Big divergence means a teleport, a respawn or a lag spike: stop the task
                // and snap rather than letting the proxy walk its way back across the map.
                if (distance > SnapDistance)
                {
                    StopLocomotion();
                    _ped.Position = target;
                    _ped.Heading = state.Heading;
                    _nextRetargetAt = nowSeconds + RetargetInterval;
                    return;
                }

                bool moving = state.Movement == MovementState.Walk
                    || state.Movement == MovementState.Run
                    || state.Movement == MovementState.Sprint;

                if (!moving)
                {
                    // Standing still, aiming or shooting: no locomotion task, so take the
                    // position back from the animation system.
                    if (_taskActive)
                    {
                        StopLocomotion();
                    }

                    _ped.Position = target;
                    _ped.Heading = state.Heading;
                    return;
                }

                float blend = MoveBlendFor(state.Movement);

                // Retarget periodically rather than every frame: the task needs a moment to
                // settle or the ped visibly stutters between steps.
                if (_taskActive && nowSeconds < _nextRetargetAt)
                {
                    return;
                }

                GtaVec3 ahead = target + new GtaVec3(
                    state.Velocity.X * LeadSeconds,
                    state.Velocity.Y * LeadSeconds,
                    0f);

                Function.Call(
                    Hash.TASK_GO_STRAIGHT_TO_COORD,
                    _ped, ahead.X, ahead.Y, ahead.Z,
                    blend,
                    -1,                       // indefinite; retargeted below
                    state.Heading,
                    0.25f);

                _taskActive = true;
                _nextRetargetAt = nowSeconds + RetargetInterval;
            }

            private void StopLocomotion()
            {
                if (_taskActive)
                {
                    try
                    {
                        Function.Call(Hash.CLEAR_PED_TASKS_IMMEDIATELY, _ped);
                    }
                    catch
                    {
                        // Cosmetic only.
                    }
                }

                _taskActive = false;
            }

            private static float MoveBlendFor(MovementState movement)
            {
                // SHVDN's move blend ratio: 1.0 walk, 2.0 run, 3.0 sprint.
                switch (movement)
                {
                    case MovementState.Walk: return 1.0f;
                    case MovementState.Run: return 2.0f;
                    case MovementState.Sprint: return 3.0f;
                    default: return 1.0f;
                }
            }

            /// <summary>
            /// Milestone 4. Health is already synced from the sender, so death is derived
            /// rather than messaged: health 0 means the sender died, health above 0 means
            /// they came back.
            /// </summary>
            private void SyncDeath(PlayerState state)
            {
                try
                {
                    if (state.Health <= 0)
                    {
                        if (_dead)
                        {
                            return;
                        }

                        _dead = true;
                        _ped.Health = 0;

                        // Let the body fall over rather than dying stiff, and pin it in
                        // place: proxies have no collision, so a corpse would otherwise
                        // sink straight through the ground and vanish.
                        try
                        {
                            Function.Call(Hash.SET_PED_CAN_RAGDOLL, _ped, true);
                            Function.Call(Hash.FREEZE_ENTITY_POSITION, _ped, true);
                        }
                        catch
                        {
                            // Cosmetic only.
                        }

                        _ped.Kill();
                        return;
                    }

                    if (!_dead)
                    {
                        return;
                    }

                    _dead = false;
                    _ped.Resurrect();

                    // Back to the hit-measurement reservoir; the sender's health byte is
                    // only ever used for the dead/alive decision, never for the proxy's
                    // own value, so the next hit measures cleanly.
                    _ped.MaxHealth = ReservoirHealth;
                    _ped.Health = ReservoirHealth;

                    try
                    {
                        Function.Call(Hash.FREEZE_ENTITY_POSITION, _ped, false);
                        Function.Call(Hash.SET_PED_CAN_RAGDOLL, _ped, false);
                    }
                    catch
                    {
                        // Cosmetic only.
                    }

                    _ped.Position = ToGta(state.Position);
                    _ped.Heading = state.Heading;
                }
                catch
                {
                    // Death/revive natives can fail on a streaming entity.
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
