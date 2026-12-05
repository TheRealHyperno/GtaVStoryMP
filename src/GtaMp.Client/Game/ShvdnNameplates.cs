using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;
using GtaMp.Shared;
using GtaVector3 = GTA.Math.Vector3;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 8. Draws each remote player's display name above their proxy.
    ///
    /// The world position is projected with GET_SCREEN_COORD_FROM_WORLD_COORD, so the
    /// name tracks the ped in 3D; text behind the camera is skipped, because the
    /// projection returns coordinates for things you cannot see.
    /// </summary>
    public sealed class ShvdnNameplates : INameplates
    {
        private const float HeightAbovePed = 1.15f;
        private const float MaxDrawDistance = 90f;

        private bool _errorLogged;

        public void Draw(IReadOnlyDictionary<ushort, IRemotePed> proxies,
                         IReadOnlyDictionary<ushort, RemotePlayer> players)
        {
            if (proxies == null || proxies.Count == 0)
            {
                return;
            }

            foreach (KeyValuePair<ushort, IRemotePed> entry in proxies)
            {
                IRemotePed ped = entry.Value;
                if (ped == null || !ped.IsValid)
                {
                    continue;
                }

                RemotePlayer player;
                if (players == null || !players.TryGetValue(entry.Key, out player))
                {
                    continue;
                }

                string name = player.DisplayName;
                if (string.IsNullOrEmpty(name))
                {
                    name = "Player " + entry.Key;
                }

                try
                {
                    GtaVector3 world = Function.Call<GtaVector3>(
                        Hash.GET_ENTITY_COORDS, ped.PedHandle, false);
                    world.Z += HeightAbovePed;

                    float screenX = 0f;
                    float screenY = 0f;
                    OutputArgument outX = new OutputArgument();
                    OutputArgument outY = new OutputArgument();
                    bool onScreen = Function.Call<bool>(
                        Hash.GET_SCREEN_COORD_FROM_WORLD_COORD,
                        world.X, world.Y, world.Z, outX, outY);
                    screenX = outX.GetResult<float>();
                    screenY = outY.GetResult<float>();

                    // The native still returns coordinates for points behind the camera;
                    // a valid projection always lands inside 0..1.
                    if (!onScreen || screenX <= 0f || screenX >= 1f || screenY <= 0f || screenY >= 1f)
                    {
                        continue;
                    }

                    if (WorldToScreenDistance(world) > MaxDrawDistance)
                    {
                        continue;
                    }

                    Function.Call(Hash.SET_TEXT_FONT, 0);
                    Function.Call(Hash.SET_TEXT_SCALE, 0.26f, 0.26f);
                    Function.Call(Hash.SET_TEXT_COLOUR, 255, 235, 130, 255);
                    Function.Call(Hash.SET_TEXT_OUTLINE);
                    Function.Call(Hash.SET_TEXT_CENTRE, true);
                    Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
                    Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, name);
                    Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, screenX, screenY);
                }
                catch (Exception ex)
                {
                    if (!_errorLogged)
                    {
                        _errorLogged = true;
                        LogError(ex);
                    }
                }
            }
        }

        /// <summary>
        /// GET_SCREEN_COORD_FROM_WORLD_COORD does not reject points behind the camera, so
        /// a plain distance check against the camera is used to cull them.
        /// </summary>
        private static float WorldToScreenDistance(GtaVector3 world)
        {
            try
            {
                GtaVector3 cam = GameplayCamera.Position;
                return cam.DistanceTo(world);
            }
            catch
            {
                return 0f;
            }
        }

        private void LogError(Exception ex)
        {
            try
            {
                GTA.UI.Notification.PostTicker("GTA MP nameplates error: " + ex.GetType().Name, false, false);
            }
            catch
            {
                // Nothing more can be done.
            }
        }
    }
}
