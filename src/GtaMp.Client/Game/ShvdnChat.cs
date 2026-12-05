using System;
using System.Collections.Generic;
using GTA;
using GTA.Native;
using GtaMp.Client.Game;

namespace GtaMp.Client.Game
{
    /// <summary>
    /// Milestone 8. Chat: press T, type, Enter to send, Escape to cancel.
    ///
    /// Text entry goes through the game's own on-screen keyboard rather than being
    /// captured key by key, which sidesteps the whole "every letter also fires a weapon"
    /// problem and works on a gamepad too. Received lines linger for a while and are
    /// drawn with the same natives as the debug overlay.
    /// </summary>
    public sealed class ShvdnChat : IChat
    {
        private const int MaxHistory = 8;
        private const double LineLifetime = 10.0;

        private readonly Action<string> _log;
        private readonly List<KeyValuePair<double, string>> _lines =
            new List<KeyValuePair<double, string>>();

        private bool _keyboardOpen;
        private bool _errorLogged;

        public ShvdnChat(Action<string> log)
        {
            _log = log;
        }

        public bool IsTyping
        {
            get { return _keyboardOpen; }
        }

        public void Open()
        {
            if (_keyboardOpen)
            {
                return;
            }

            try
            {
                // Title, default text, then five empty fields the native requires.
                Function.Call(Hash.DISPLAY_ONSCREEN_KEYBOARD, 0, "FMMC_KEY_TIP8", "", "", "", "", "", 64);
                _keyboardOpen = true;
            }
            catch (Exception ex)
            {
                _keyboardOpen = false;
                if (_log != null)
                {
                    _log("Chat input unavailable: " + ex.Message);
                }
            }
        }

        /// <summary>
        /// Polls the on-screen keyboard and draws history. Returns a message to send, or
        /// null when there is nothing to send.
        /// </summary>
        public string Update(double nowSeconds)
        {
            string toSend = PollKeyboard();
            Draw(nowSeconds);
            return toSend;
        }

        public void AddLine(string senderName, string message)
        {
            if (string.IsNullOrEmpty(message))
            {
                return;
            }

            string name = string.IsNullOrEmpty(senderName) ? "?" : senderName;
            _lines.Add(new KeyValuePair<double, string>(DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond,
                name + ": " + message));

            while (_lines.Count > MaxHistory)
            {
                _lines.RemoveAt(0);
            }
        }

        /// <summary>Adds a line the local player just said, so it echoes locally too.</summary>
        public void AddLocalLine(string senderName, string message)
        {
            AddLine(senderName, message);
        }

        private string PollKeyboard()
        {
            if (!_keyboardOpen)
            {
                return null;
            }

            try
            {
                int status = Function.Call<int>(Hash.UPDATE_ONSCREEN_KEYBOARD);
                if (status == 0)
                {
                    return null;   // still typing
                }

                _keyboardOpen = false;
                if (status != 1)
                {
                    return null;   // cancelled
                }

                string text = Function.Call<string>(Hash.GET_ONSCREEN_KEYBOARD_RESULT);
                if (string.IsNullOrEmpty(text))
                {
                    return null;
                }

                return text.Trim();
            }
            catch (Exception ex)
            {
                _keyboardOpen = false;
                if (_log != null)
                {
                    _log("Chat input failed: " + ex.Message);
                }

                return null;
            }
        }

        private void Draw(double nowSeconds)
        {
            if (_lines.Count == 0 && !_keyboardOpen)
            {
                return;
            }

            try
            {
                double now = DateTime.UtcNow.Ticks / (double)TimeSpan.TicksPerSecond;

                // Drop expired lines before measuring how tall the box needs to be.
                for (int i = _lines.Count - 1; i >= 0; i--)
                {
                    if (now - _lines[i].Key > LineLifetime)
                    {
                        _lines.RemoveAt(i);
                    }
                }

                float y = 0.72f;
                for (int i = 0; i < _lines.Count; i++)
                {
                    DrawText(_lines[i].Value, 0.015f, y);
                    y += 0.026f;
                }

                if (_keyboardOpen)
                {
                    DrawText("T: chat  |  Enter to send, Escape to cancel", 0.015f, 0.97f);
                }
                else if (_lines.Count == 0)
                {
                    // Nothing to draw once history expires.
                }
            }
            catch (Exception ex)
            {
                if (!_errorLogged)
                {
                    _errorLogged = true;
                    if (_log != null)
                    {
                        _log("Chat draw failed: " + ex.Message);
                    }
                }
            }
        }

        private static void DrawText(string text, float x, float y)
        {
            Function.Call(Hash.SET_TEXT_FONT, 0);
            Function.Call(Hash.SET_TEXT_SCALE, 0.30f, 0.30f);
            Function.Call(Hash.SET_TEXT_COLOUR, 255, 255, 255, 255);
            Function.Call(Hash.SET_TEXT_OUTLINE);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text ?? string.Empty);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, x, y);
        }
    }
}
