using System;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 6. Reads and applies the two pieces of world state worth sharing in
    /// story mode: time of day and weather.
    ///
    /// Only the current world owner broadcasts, and everybody else applies, so a session
    /// cannot have two clocks arguing. NPCs, traffic, cops and explosions stay local -
    /// those are entities with streaming ownership, not a value to copy, and making them
    /// shared is a different architecture entirely.
    /// </summary>
    public sealed class ShvdnWorldState : IWorldState
    {
        /// <summary>
        /// Fixed order both sides agree on, so a weather id is just an index. These are
        /// the weather types story mode can actually set.
        /// </summary>
        internal static readonly string[] WeatherNames =
        {
            "EXTRASUNNY",
            "CLEAR",
            "CLOUDS",
            "SMOG",
            "FOGGY",
            "OVERCAST",
            "RAIN",
            "THUNDER",
            "CLEARING",
            "NEUTRAL",
            "SNOW",
            "BLIZZARD",
            "SNOWLIGHT",
            "XMAS",
            "HALLOWEEN"
        };

        /// <summary>Same order as <see cref="WeatherNames"/>, as SHVDN's own enum.</summary>
        private static readonly GTA.Weather[] WeatherEnums =
        {
            GTA.Weather.ExtraSunny,
            GTA.Weather.Clear,
            GTA.Weather.Clouds,
            GTA.Weather.Smog,
            GTA.Weather.Foggy,
            GTA.Weather.Overcast,
            GTA.Weather.Raining,
            GTA.Weather.ThunderStorm,
            GTA.Weather.Clearing,
            GTA.Weather.Neutral,
            GTA.Weather.Snowing,
            GTA.Weather.Blizzard,
            GTA.Weather.Snowlight,
            GTA.Weather.Christmas,
            GTA.Weather.Halloween
        };

        private readonly Action<string> _log;
        private byte _lastAppliedWeather;

        public ShvdnWorldState(Action<string> log)
        {
            _log = log;
        }

        public void Read(out int minuteOfDay, out byte weatherId)
        {
            int hour = 12;
            int minute = 0;
            try
            {
                hour = Function.Call<int>(Hash.GET_CLOCK_HOURS);
                minute = Function.Call<int>(Hash.GET_CLOCK_MINUTES);
            }
            catch
            {
                // Fall back to noon rather than stopping the sender.
            }

            minuteOfDay = (hour * 60) + minute;

            weatherId = 1;   // CLEAR
            try
            {
                byte id;
                if (TryIdFromWeather(GTA.World.Weather, out id))
                {
                    weatherId = id;
                }
            }
            catch
            {
                // Weather read is cosmetic; keep the previous guess.
            }
        }

        public void Apply(int minuteOfDay, byte weatherId)
        {
            try
            {
                int clamped = minuteOfDay < 0 ? 0 : (minuteOfDay > 1439 ? 1439 : minuteOfDay);
                Function.Call(Hash.SET_CLOCK_TIME, clamped / 60, clamped % 60, 0);

                if (weatherId != _lastAppliedWeather)
                {
                    _lastAppliedWeather = weatherId;
                    GTA.Weather weather;
                    if (TryWeatherFromId(weatherId, out weather))
                    {
                        // PERSIST keeps the game from blending back to its own choice
                        // between updates.
                        Function.Call(Hash.SET_WEATHER_TYPE_NOW_PERSIST, WeatherNames[weatherId]);
                    }
                }
            }
            catch (Exception ex)
            {
                if (_log != null)
                {
                    _log("Could not apply world state: " + ex.Message);
                }
            }
        }

        private static bool TryIdFromWeather(GTA.Weather weather, out byte id)
        {
            for (int i = 0; i < WeatherEnums.Length; i++)
            {
                if (WeatherEnums[i] == weather)
                {
                    id = (byte)i;
                    return true;
                }
            }

            id = 1;
            return false;
        }

        private static bool TryWeatherFromId(byte id, out GTA.Weather weather)
        {
            if (id < WeatherEnums.Length)
            {
                weather = WeatherEnums[id];
                return true;
            }

            weather = GTA.Weather.Clear;
            return false;
        }
    }
}
