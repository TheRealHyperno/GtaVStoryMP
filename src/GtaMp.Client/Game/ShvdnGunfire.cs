using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Shared;
using GtaVec3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 5. Makes a remote player's weapon visible and audible.
    ///
    /// The weapon hash has ridden in the state packet since Milestone 1, so this needs no
    /// protocol change: the proxy is given the sender's weapon, and while the sender
    /// reports the Shoot movement state a shot is played from the proxy along the
    /// direction it is facing.
    ///
    /// The shots are fake in the damaging sense and real in every other sense:
    /// SHOOT_SINGLE_BULLET_BETWEEN_COORDS with zero damage still produces the weapon's
    /// own gunshot sound, muzzle flash and tracer. Zero damage is what stops them
    /// doubling up with Milestone 4 - the shooter's machine reports the real hit, and
    /// the victim applies it exactly once.
    /// </summary>
    public sealed class ShvdnGunfire : IGunfireSource
    {
        /// <summary>0 and WEAPON_UNARMED both mean empty hands.</summary>
        private const uint Unarmed = 0xA2719263;

        private const float MaxBulletRange = 60f;
        private const uint DummyAmmo = 500;

        private readonly bool _playSound;
        private readonly Action<string> _log;
        private readonly Dictionary<ushort, uint> _equipped = new Dictionary<ushort, uint>();
        private readonly Dictionary<ushort, double> _nextShotAt = new Dictionary<ushort, double>();

        public ShvdnGunfire(bool playSound, Action<string> log)
        {
            _playSound = playSound;
            _log = log;
        }

        public void Update(ushort playerId, int pedHandle, PlayerState state, double nowSeconds)
        {
            if (pedHandle == 0 || state == null)
            {
                Forget(playerId);
                return;
            }

            uint weapon = state.WeaponHash;
            if (weapon == 0 || weapon == Unarmed)
            {
                Unequip(playerId, pedHandle);
                Forget(playerId);
                return;
            }

            if (!IsEquipped(playerId, pedHandle, weapon))
            {
                Equip(playerId, pedHandle, weapon);
            }

            if (!_playSound || state.Health <= 0 || state.Movement != MovementState.Shoot)
            {
                return;
            }

            double interval = ShotIntervalFor(weapon);
            if (interval <= 0.0)
            {
                return;
            }

            double nextShotAt;
            if (_nextShotAt.TryGetValue(playerId, out nextShotAt) && nowSeconds < nextShotAt)
            {
                return;
            }

            FireShot(pedHandle, weapon, state.AimPitch);
            _nextShotAt[playerId] = nowSeconds + interval;
        }

        /// <summary>Stops tracking a player who left or whose proxy went away.</summary>
        public void Forget(ushort playerId)
        {
            _equipped.Remove(playerId);
            _nextShotAt.Remove(playerId);
        }

        private bool IsEquipped(ushort playerId, int pedHandle, uint weapon)
        {
            uint current;
            return _equipped.TryGetValue(playerId, out current) && current == weapon && pedHandle != 0;
        }

        private void Equip(ushort playerId, int pedHandle, uint weapon)
        {
            uint previous;
            if (_equipped.TryGetValue(playerId, out previous) && previous != weapon)
            {
                try
                {
                    Function.Call(Hash.REMOVE_WEAPON_FROM_PED, pedHandle, previous);
                }
                catch
                {
                    // Removing a weapon the game already dropped is harmless.
                }
            }

            try
            {
                // The proxy never shoots on its own (no task, permanent events blocked),
                // so the ammo is only there to make the weapon render properly.
                Function.Call(Hash.GIVE_WEAPON_TO_PED, pedHandle, weapon, DummyAmmo, false, true);
                Function.Call(Hash.SET_CURRENT_PED_WEAPON, pedHandle, weapon, true);
                _equipped[playerId] = weapon;
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log("Could not equip remote weapon 0x" + weapon.ToString("X8") + ": " + ex.Message);
                }
            }
        }

        private void Unequip(ushort playerId, int pedHandle)
        {
            uint previous;
            if (pedHandle != 0 && _equipped.TryGetValue(playerId, out previous))
            {
                try
                {
                    Function.Call(Hash.REMOVE_WEAPON_FROM_PED, pedHandle, previous);
                }
                catch
                {
                    // Already gone.
                }
            }

            _equipped.Remove(playerId);
        }

        private void FireShot(int pedHandle, uint weapon, float aimPitch)
        {
            try
            {
                GtaVec3 origin = Function.Call<GtaVec3>(Hash.GET_ENTITY_COORDS, pedHandle, false);
                GtaVec3 forward = Function.Call<GtaVec3>(Hash.GET_ENTITY_FORWARD_VECTOR, pedHandle);

                // Waist height, just in front of the ped, out to MaxBulletRange. The
                // heading gives the horizontal and the synced aim pitch the vertical, so
                // the tracer finally points where the sender is pointing.
                GtaVec3 from = origin + forward * 0.5f;
                from.Z += 0.35f;

                GtaVec3 direction = new GtaVec3(forward.X, forward.Y, 0f);
                if (direction.Length() < 0.001f)
                {
                    direction = new GtaVec3(0f, 1f, 0f);
                }

                direction.Normalize();
                float radians = aimPitch * (float)Math.PI / 180f;
                direction = new GtaVec3(
                    direction.X * (float)Math.Cos(radians),
                    direction.Y * (float)Math.Cos(radians),
                    (float)Math.Sin(radians));

                GtaVec3 to = from + direction * MaxBulletRange;

                // Zero damage on purpose: the real hit is reported by the shooter's own
                // client and applied by the victim. This shot is sound, flash and tracer.
                Function.Call(
                    Hash.SHOOT_SINGLE_BULLET_BETWEEN_COORDS,
                    from.X, from.Y, from.Z,
                    to.X, to.Y, to.Z,
                    0,               // damage
                    false,           // perfectAccuracy
                    weapon,
                    pedHandle,       // owner, so the game credits the right ped
                    true,            // audible
                    false,           // invisible
                    2000f);          // speed
            }
            catch
            {
                // A shot is cosmetic; never let it break the tick.
            }
        }

        /// <summary>
        /// How long to wait between played shots, derived from the weapon's group so a
        /// pistol does not sound like a machine gun. Returns zero for melee weapons.
        /// </summary>
        private static double ShotIntervalFor(uint weapon)
        {
            int group;
            try
            {
                group = Function.Call<int>(Hash.GET_WEAPONTYPE_GROUP, weapon);
            }
            catch
            {
                return 0.16;
            }

            switch ((GTA.WeaponGroup)group)
            {
                case GTA.WeaponGroup.Melee: return 0.0;
                case GTA.WeaponGroup.Pistol: return 0.45;
                case GTA.WeaponGroup.SMG: return 0.09;
                case GTA.WeaponGroup.Sniper: return 1.40;
                case GTA.WeaponGroup.Heavy: return 1.20;
                case GTA.WeaponGroup.Shotgun: return 0.85;
                default: return 0.16;   // rifles and anything unrecognised
            }
        }
    }
}
