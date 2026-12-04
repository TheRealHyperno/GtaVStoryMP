using System.Collections.Generic;
using GtaMp.Client.Game;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 4. Asks every remote ped proxy whether the local player just damaged it
    /// and turns that into an <see cref="OutgoingDamage"/> per hit.
    ///
    /// The shooter's machine is the only one that knows a bullet actually connected, so
    /// damage flows shooter -> victim. The victim's own health byte then syncs back to
    /// everybody through the normal state packet, which is what keeps every machine's
    /// view of a player's health converging.
    /// </summary>
    public sealed class ShvdnDamageSource : IDamageSource
    {
        public List<OutgoingDamage> Collect(IReadOnlyDictionary<ushort, IRemotePed> proxies, uint localWeaponHash)
        {
            List<OutgoingDamage> hits = new List<OutgoingDamage>();

            if (proxies == null || proxies.Count == 0)
            {
                return hits;
            }

            foreach (KeyValuePair<ushort, IRemotePed> entry in proxies)
            {
                IRemotePed ped = entry.Value;
                if (ped == null || !ped.IsValid)
                {
                    continue;
                }

                int amount = ped.TakeLocalDamage();
                if (amount <= 0)
                {
                    continue;
                }

                OutgoingDamage hit = new OutgoingDamage
                {
                    VictimPlayerId = entry.Key,
                    WeaponHash = localWeaponHash,
                    Amount = amount
                };
                hits.Add(hit);
            }

            return hits;
        }
    }
}
