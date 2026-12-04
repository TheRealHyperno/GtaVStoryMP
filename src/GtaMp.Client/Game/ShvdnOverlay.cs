using System;
using System.Collections.Generic;
using GTA.Native;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Minimal debug overlay drawn with natives that exist on both Legacy and Enhanced.
    /// It shows ping, packet loss and connected player count as required by Milestone 1.
    /// Normalized screen coordinates are used so resolution does not matter.
    /// </summary>
    public sealed class ShvdnOverlay : IOverlay
    {
        private const float X = 0.015f;
        private const float Y = 0.015f;
        private const float LineHeight = 0.022f;
        private const float Width = 0.34f;

        private bool _errorLogged;

        public void Draw(IReadOnlyList<string> lines)
        {
            if (lines == null || lines.Count == 0)
            {
                return;
            }

            try
            {
                float height = lines.Count * LineHeight + 0.012f;

                Function.Call(Hash.DRAW_RECT, X + Width * 0.5f, Y + height * 0.5f, Width, height, 0, 0, 0, 170);

                for (int i = 0; i < lines.Count; i++)
                {
                    string line = lines[i] ?? string.Empty;

                    Function.Call(Hash.SET_TEXT_FONT, 0);
                    Function.Call(Hash.SET_TEXT_SCALE, 0.32f, 0.32f);
                    Function.Call(Hash.SET_TEXT_COLOUR, 255, 255, 255, 255);
                    Function.Call(Hash.SET_TEXT_OUTLINE);
                    Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
                    Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, line);
                    Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, X + 0.008f, Y + 0.006f + i * LineHeight);
                }
            }
            catch (Exception ex)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    // The overlay has no logger; the client logs the first failure through
                    // the normal channel if the native set is unavailable.
                    GTA.UI.Screen.ShowSubtitle("GTA MP overlay error: " + ex.GetType().Name, 3000);
                }
            }
        }
    }
}
