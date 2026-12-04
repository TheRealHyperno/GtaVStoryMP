using System;
using GtaMp.Shared;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Detects Legacy vs Enhanced through ScriptHookVDotNet Enhanced's Game.isEnhanced.
    ///
    /// Legacy note: the original (non-Enhanced) SHVDN3 does not have this property. The
    /// reflection-free call is wrapped in try/catch, so on that runtime it falls back to
    /// Legacy instead of crashing. Users can also force the value in GtaMpClient.ini.
    /// </summary>
    public sealed class ShvdnGameEnvironment : IGameEnvironment
    {
        public ShvdnGameEnvironment(GameVersionPreference preference, Action<string> log)
        {
            if (preference == GameVersionPreference.Legacy)
            {
                GameVersion = GameVersionKind.Legacy;
                Detail = "Legacy (forced by config)";
            }
            else if (preference == GameVersionPreference.Enhanced)
            {
                GameVersion = GameVersionKind.Enhanced;
                Detail = "Enhanced (forced by config)";
            }
            else
            {
                try
                {
                    GameVersion = GTA.Game.isEnhanced ? GameVersionKind.Enhanced : GameVersionKind.Legacy;
                    Detail = GameVersion + " (detected)";
                }
                catch (Exception ex)
                {
                    GameVersion = GameVersionKind.Legacy;
                    Detail = "Legacy (detection failed: " + ex.GetType().Name + ")";
                }
            }

            if (log != null)
            {
                log("Game environment: " + Detail);
            }
        }

        public GameVersionKind GameVersion { get; private set; }

        public string Detail { get; private set; }
    }
}
