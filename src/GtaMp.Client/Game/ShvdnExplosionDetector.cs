using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 8. Detects explosions in this world so they can be shared.
    ///
    /// It reads the game's script event queue, which is the only place story mode exposes
    /// explosions to scripts. <see cref="EventGroup"/>, <see cref="ExplosionEventId"/> and
    /// the field offsets below are the part that has to be confirmed against the running
    /// game - the rest of the pipeline (packet, relay, ADD_EXPLOSION replay) is exact.
    ///
    /// If the identifier or layout is off for a given build, nothing is reported and a
    /// single log line says so; the feature is isolated so it can be tuned or switched
    /// off without touching anything else.
    /// </summary>
    public sealed class ShvdnExplosionDetector : IExplosionDetector
    {
        /// <summary>Which of the game's script event queues to watch.</summary>
        private const int EventGroup = 2;

        /// <summary>The script event id that carries an explosion.</summary>
        private const int ExplosionEventId = 53;

        /// <summary>How many ints to ask for per event.</summary>
        private const int EventDataSize = 16;

        /// <summary>Offsets of the explosion type and position inside the event data.</summary>
        private const int OffsetType = 1;
        private const int OffsetX = 2;
        private const int OffsetY = 3;
        private const int OffsetZ = 4;

        private readonly Action<string> _log;
        private bool _layoutWarned;

        public ShvdnExplosionDetector(Action<string> log)
        {
            _log = log;
        }

        public List<ExplosionPacket> Collect()
        {
            List<ExplosionPacket> explosions = new List<ExplosionPacket>();

            int count;
            try
            {
                count = Function.Call<int>(Hash.GET_NUMBER_OF_EVENTS, EventGroup);
            }
            catch
            {
                return explosions;
            }

            if (count <= 0)
            {
                return explosions;
            }

            for (int i = 0; i < count; i++)
            {
                int eventId;
                try
                {
                    eventId = Function.Call<int>(Hash.GET_EVENT_AT_INDEX, EventGroup, i);
                }
                catch
                {
                    continue;
                }

                if (eventId != ExplosionEventId)
                {
                    continue;
                }

                int[] data = new int[EventDataSize];
                int read;
                try
                {
                    read = Function.Call<int>(Hash.GET_EVENT_DATA, EventGroup, i,
                        new InputArgument(data), EventDataSize);
                }
                catch
                {
                    continue;
                }

                if (read <= 0 || EventDataSize < OffsetZ + 3)
                {
                    WarnLayoutOnce();
                    continue;
                }

                // Positions arrive as raw float bits in the event payload.
                ExplosionPacket explosion = new ExplosionPacket
                {
                    ExplosionType = (byte)(data[OffsetType] & 0xFF),
                    Position = new Vec3(
                        IntBitsToFloat(data[OffsetX]),
                        IntBitsToFloat(data[OffsetY]),
                        IntBitsToFloat(data[OffsetZ]))
                };

                explosions.Add(explosion);
            }

            return explosions;
        }

        private void WarnLayoutOnce()
        {
            if (_layoutWarned)
            {
                return;
            }

            _layoutWarned = true;
            if (_log != null)
            {
                _log(
                    "Explosion event data could not be read; explosion sharing needs its "
                    + "event layout verified for this game build.");
            }
        }

        private static float IntBitsToFloat(int bits)
        {
            return BitConverter.ToSingle(BitConverter.GetBytes(bits), 0);
        }
    }
}
