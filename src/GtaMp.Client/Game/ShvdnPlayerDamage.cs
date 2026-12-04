using System;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 4. Applies a reported hit to the local player.
    ///
    /// The victim is authoritative over their own health: this only ever subtracts from
    /// the local player, and the result is broadcast to everybody by the normal state
    /// packet. Armor is deliberately left to the game - APPLY_DAMAGE_TO_PED respects it,
    /// which is why damage is not implemented as a plain health subtraction.
    /// </summary>
    public sealed class ShvdnPlayerDamage : IPlayerDamage
    {
        private readonly Action<string> _log;
        private double _lastApplied;

        public ShvdnPlayerDamage(Action<string> log)
        {
            _log = log;
        }

        public bool Apply(int amount, uint weaponHash)
        {
            if (amount <= 0)
            {
                return false;
            }

            try
            {
                Ped ped = GTA.Game.Player.Character;
                if (ped == null || !ped.Exists() || ped.IsDead)
                {
                    return false;
                }

                // Guard against a flood of reports stacking up in a single frame.
                double now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;
                if (now - _lastApplied < 0.05)
                {
                    return false;
                }

                _lastApplied = now;

                if (amount > Protocol.MaxDamagePerHit)
                {
                    amount = Protocol.MaxDamagePerHit;
                }

                // A zero weapon hash means the sender did not know; the native still
                // applies the damage but no blood/impact effect is chosen from it.
                Function.Call(Hash.APPLY_DAMAGE_TO_PED, ped, amount, weaponHash, false, false);

                if (_log != null)
                {
                    _log("Applied " + amount + " damage from a remote player");
                }

                return true;
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log("Could not apply remote damage: " + ex.Message);
                }

                return false;
            }
        }
    }
}
