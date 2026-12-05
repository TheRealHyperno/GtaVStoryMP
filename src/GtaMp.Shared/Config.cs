using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GtaMp.Shared
{
    /// <summary>
    /// Minimal INI reader. Keys are case-insensitive, ';' and '#' start comments, and
    /// everything after the first '=' is the value. This is intentionally dependency-free
    /// so the same parser works on .NET Framework 4.8 and .NET 8.
    /// </summary>
    public sealed class IniDocument
    {
        private readonly Dictionary<string, string> _values =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static IniDocument Parse(string text)
        {
            IniDocument document = new IniDocument();
            if (string.IsNullOrEmpty(text))
            {
                return document;
            }

            string[] lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#')
                {
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator <= 0)
                {
                    continue;
                }

                string key = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();
                if (key.Length == 0)
                {
                    continue;
                }

                document._values[key] = value;
            }

            return document;
        }

        public static IniDocument Load(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return new IniDocument();
            }

            return Parse(File.ReadAllText(path));
        }

        public string GetString(string key, string fallback)
        {
            string value;
            return _values.TryGetValue(key, out value) ? value : fallback;
        }

        public int GetInt(string key, int fallback)
        {
            string value;
            int parsed;
            if (_values.TryGetValue(key, out value)
                && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }

            return fallback;
        }

        public double GetDouble(string key, double fallback)
        {
            string value;
            double parsed;
            if (_values.TryGetValue(key, out value)
                && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed))
            {
                return parsed;
            }

            return fallback;
        }

        public bool GetBool(string key, bool fallback)
        {
            string value;
            if (!_values.TryGetValue(key, out value))
            {
                return fallback;
            }

            value = value.Trim();
            if (value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
                || value.Equals("on", StringComparison.OrdinalIgnoreCase)
                || value == "1")
            {
                return true;
            }

            if (value.Equals("false", StringComparison.OrdinalIgnoreCase)
                || value.Equals("no", StringComparison.OrdinalIgnoreCase)
                || value.Equals("off", StringComparison.OrdinalIgnoreCase)
                || value == "0")
            {
                return false;
            }

            return fallback;
        }
    }

    public sealed class ClientConfig
    {
        public string ServerHost = "127.0.0.1";
        public int ServerPort = Protocol.DefaultPort;
        public string PlayerName = "Player";
        public GameVersionPreference GameVersion = GameVersionPreference.Auto;
        public string RemotePedModel = "a_m_y_skater_01";
        public bool RemoteVehicles = true;

        /// <summary>
        /// Milestone 5. Play the weapon a remote player is holding, including its gunshot
        /// sound. The gun itself is always equipped; this only controls the shots.
        /// </summary>
        public bool RemoteGunfire = true;

        /// <summary>
        /// Milestone 6. Share time of day and weather, owned by whoever joined first.
        /// </summary>
        public bool RemoteWorld = true;

        /// <summary>
        /// Milestone 7. Spawn local police to chase a remote player's proxy while that
        /// player is wanted. The wanted player still only takes the damage their own
        /// vanilla officers deal them.
        /// </summary>
        public bool RemotePolice = true;

        /// <summary>
        /// Milestone 8. Share explosions this world produces, and replay other players'
        /// with zero damage.
        /// </summary>
        public bool RemoteExplosions = true;

        /// <summary>Milestone 8. Draw a remote player's name above their proxy.</summary>
        public bool ShowNameplates = true;

        /// <summary>Milestone 8. Show chat. Press T to type.</summary>
        public bool ShowChat = true;
        public int InterpolationDelayMs = 100;
        public int MaxExtrapolationMs = 500;
        public int StateSendHz = (int)Protocol.DefaultStateSendHz;
        public bool ShowDebugOverlay = true;
        public bool AutoReconnect = true;
        public int ReconnectDelaySeconds = 5;

        public static ClientConfig Load(string path)
        {
            IniDocument ini = IniDocument.Load(path);
            ClientConfig config = new ClientConfig();

            string host = ini.GetString("ServerHost", config.ServerHost).Trim();
            config.ServerHost = host.Length == 0 ? "127.0.0.1" : host;

            config.ServerPort = Clamp(ini.GetInt("ServerPort", config.ServerPort), 1, 65535);

            string name = ini.GetString("PlayerName", config.PlayerName).Trim();
            config.PlayerName = name.Length == 0 ? "Player" : name;

            config.GameVersion = ParseGameVersion(ini.GetString("GameVersion", "Auto"));

            string model = ini.GetString("RemotePedModel", config.RemotePedModel).Trim();
            config.RemotePedModel = model.Length == 0 ? "a_m_y_skater_01" : model;

            config.InterpolationDelayMs = Clamp(ini.GetInt("InterpolationDelayMs", config.InterpolationDelayMs), 0, 1000);
            config.MaxExtrapolationMs = Clamp(ini.GetInt("MaxExtrapolationMs", config.MaxExtrapolationMs), 0, 2000);
            config.StateSendHz = Clamp(ini.GetInt("StateSendHz", config.StateSendHz), 1, 60);
            config.RemoteVehicles = ini.GetBool("RemoteVehicles", config.RemoteVehicles);
            config.RemoteGunfire = ini.GetBool("RemoteGunfire", config.RemoteGunfire);
            config.RemoteWorld = ini.GetBool("RemoteWorld", config.RemoteWorld);
            config.RemotePolice = ini.GetBool("RemotePolice", config.RemotePolice);
            config.RemoteExplosions = ini.GetBool("RemoteExplosions", config.RemoteExplosions);
            config.ShowNameplates = ini.GetBool("ShowNameplates", config.ShowNameplates);
            config.ShowChat = ini.GetBool("ShowChat", config.ShowChat);
            config.ShowDebugOverlay = ini.GetBool("ShowDebugOverlay", config.ShowDebugOverlay);
            config.AutoReconnect = ini.GetBool("AutoReconnect", config.AutoReconnect);
            config.ReconnectDelaySeconds = Clamp(ini.GetInt("ReconnectDelaySeconds", config.ReconnectDelaySeconds), 1, 60);

            return config;
        }

        public static void SaveDefault(string path)
        {
            if (string.IsNullOrEmpty(path) || File.Exists(path))
            {
                return;
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, CreateDefaultText());
        }

        public static string CreateDefaultText()
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("; GTA V Story Mode Multiplayer - client configuration");
            builder.AppendLine("; This mod is for STORY MODE only. Do not use it in GTA Online.");
            builder.AppendLine();
            builder.AppendLine("; Address of the machine running GtaMp.Server.");
            builder.AppendLine("ServerHost=127.0.0.1");
            builder.AppendLine("ServerPort=27015");
            builder.AppendLine();
            builder.AppendLine("; Name shown to other players (max 32 UTF-8 bytes).");
            builder.AppendLine("PlayerName=Player");
            builder.AppendLine();
            builder.AppendLine("; Auto, Legacy or Enhanced. Auto asks ScriptHookVDotNet.");
            builder.AppendLine("GameVersion=Auto");
            builder.AppendLine();
            builder.AppendLine("; Ped model used for remote players. Must exist in the CD image.");
            builder.AppendLine("RemotePedModel=a_m_y_skater_01");
            builder.AppendLine();
            builder.AppendLine("; Spawn the vehicle a remote player is driving. Turn this off if a");
            builder.AppendLine("; remote car misbehaves; the wire format already carries it either way.");
            builder.AppendLine("RemoteVehicles=true");
            builder.AppendLine();
            builder.AppendLine("; Play the gunshot sound and tracer when a remote player fires. The");
            builder.AppendLine("; weapon in their hands is always equipped either way.");
            builder.AppendLine("RemoteGunfire=true");
            builder.AppendLine();
            builder.AppendLine("; Share time of day and weather. Whoever joined first owns them.");
            builder.AppendLine("RemoteWorld=true");
            builder.AppendLine();
            builder.AppendLine("; Spawn local police to chase a remote player while they are wanted.");
            builder.AppendLine("RemotePolice=true");
            builder.AppendLine();
            builder.AppendLine("; Share explosions, and draw names above remote players.");
            builder.AppendLine("RemoteExplosions=true");
            builder.AppendLine("ShowNameplates=true");
            builder.AppendLine("ShowChat=true");
            builder.AppendLine();
            builder.AppendLine("; Render remote players this many milliseconds in the past.");
            builder.AppendLine("InterpolationDelayMs=100");
            builder.AppendLine("; Maximum velocity-based extrapolation when packets are late.");
            builder.AppendLine("MaxExtrapolationMs=500");
            builder.AppendLine("; Local state send rate (25 Hz is the intended value).");
            builder.AppendLine("StateSendHz=25");
            builder.AppendLine();
            builder.AppendLine("ShowDebugOverlay=true");
            builder.AppendLine("AutoReconnect=true");
            builder.AppendLine("ReconnectDelaySeconds=5");
            return builder.ToString();
        }

        private static GameVersionPreference ParseGameVersion(string value)
        {
            if (string.Equals(value, "Legacy", StringComparison.OrdinalIgnoreCase))
            {
                return GameVersionPreference.Legacy;
            }

            if (string.Equals(value, "Enhanced", StringComparison.OrdinalIgnoreCase))
            {
                return GameVersionPreference.Enhanced;
            }

            return GameVersionPreference.Auto;
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }
    }

    public sealed class ServerConfig
    {
        public int Port = Protocol.DefaultPort;
        public int MaxPlayers = 32;
        public int StateTimeoutSeconds = 10;
        public int HandshakeTimeoutSeconds = 5;

        public static ServerConfig Load(string path)
        {
            IniDocument ini = IniDocument.Load(path);
            ServerConfig config = new ServerConfig();
            config.Port = Clamp(ini.GetInt("Port", config.Port), 1, 65535);
            config.MaxPlayers = Clamp(ini.GetInt("MaxPlayers", config.MaxPlayers), 1, 64);
            config.StateTimeoutSeconds = Clamp(ini.GetInt("StateTimeoutSeconds", config.StateTimeoutSeconds), 2, 120);
            config.HandshakeTimeoutSeconds = Clamp(ini.GetInt("HandshakeTimeoutSeconds", config.HandshakeTimeoutSeconds), 1, 60);
            return config;
        }

        public static void SaveDefault(string path)
        {
            if (string.IsNullOrEmpty(path) || File.Exists(path))
            {
                return;
            }

            string directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.WriteAllText(path, CreateDefaultText());
        }

        public static string CreateDefaultText()
        {
            StringBuilder builder = new StringBuilder();
            builder.AppendLine("; GTA V Story Mode Multiplayer - server configuration");
            builder.AppendLine();
            builder.AppendLine("; UDP port. Forward this port if players are not on the same LAN.");
            builder.AppendLine("Port=27015");
            builder.AppendLine("MaxPlayers=32");
            builder.AppendLine();
            builder.AppendLine("; A client that stops sending state for this long is disconnected.");
            builder.AppendLine("StateTimeoutSeconds=10");
            builder.AppendLine("HandshakeTimeoutSeconds=5");
            return builder.ToString();
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min)
            {
                return min;
            }

            if (value > max)
            {
                return max;
            }

            return value;
        }
    }
}
