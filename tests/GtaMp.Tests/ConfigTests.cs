using System;
using System.IO;
using GtaMp.Shared;
using Xunit;

namespace GtaMp.Tests
{
    public class ConfigTests
    {
        [Fact]
        public void IniParserHandlesCommentsWhitespaceAndCase()
        {
            IniDocument ini = IniDocument.Parse(
                "; comment\n" +
                "# another\n" +
                "  ServerHost = example.org  \n" +
                "serverport=1234\n" +
                "Empty=\n" +
                "NoEquals\n");

            Assert.Equal("example.org", ini.GetString("SERVERHOST", "fallback"));
            Assert.Equal(1234, ini.GetInt("ServerPort", 0));
            Assert.Equal(string.Empty, ini.GetString("Empty", "fallback"));
            Assert.Equal("fallback", ini.GetString("NoEquals", "fallback"));
        }

        [Fact]
        public void IniParserParsesBoolsAndDoubles()
        {
            IniDocument ini = IniDocument.Parse("A=true\nB=no\nC=1\nD=off\nE=1.5\n");
            Assert.True(ini.GetBool("A", false));
            Assert.False(ini.GetBool("B", true));
            Assert.True(ini.GetBool("C", false));
            Assert.False(ini.GetBool("D", true));
            Assert.Equal(1.5, ini.GetDouble("E", 0.0));
            Assert.Equal(2.5, ini.GetDouble("Missing", 2.5));
        }

        [Fact]
        public void ClientConfigUsesDefaultsForMissingFile()
        {
            ClientConfig config = ClientConfig.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".ini"));
            Assert.Equal("127.0.0.1", config.ServerHost);
            Assert.Equal(Protocol.DefaultPort, config.ServerPort);
            Assert.Equal(GameVersionPreference.Auto, config.GameVersion);
            Assert.Equal(25, config.StateSendHz);
            Assert.True(config.ShowDebugOverlay);
            Assert.True(config.RemoteVehicles);
            Assert.True(config.RemoteGunfire);
            Assert.Equal("a_m_y_skater_01", config.RemotePedModel);
        }

        [Fact]
        public void ClientConfigClampsAndParsesValues()
        {
            string path = Path.Combine(Path.GetTempPath(), "gtamp-config-" + Guid.NewGuid() + ".ini");
            try
            {
                File.WriteAllText(path,
                    "ServerHost=10.0.0.5\n" +
                    "ServerPort=99999\n" +
                    "PlayerName=  Alice  \n" +
                    "GameVersion=legacy\n" +
                    "InterpolationDelayMs=-50\n" +
                    "MaxExtrapolationMs=99999\n" +
                    "StateSendHz=0\n" +
                    "ShowDebugOverlay=no\n" +
                    "RemoteVehicles=no\n");

                ClientConfig config = ClientConfig.Load(path);
                Assert.Equal("10.0.0.5", config.ServerHost);
                Assert.Equal(65535, config.ServerPort);
                Assert.Equal("Alice", config.PlayerName);
                Assert.Equal(GameVersionPreference.Legacy, config.GameVersion);
                Assert.Equal(0, config.InterpolationDelayMs);
                Assert.Equal(2000, config.MaxExtrapolationMs);
                Assert.Equal(1, config.StateSendHz);
                Assert.False(config.ShowDebugOverlay);
                Assert.False(config.RemoteVehicles);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Fact]
        public void SaveDefaultCreatesUsableConfig()
        {
            string directory = Path.Combine(Path.GetTempPath(), "gtamp-" + Guid.NewGuid());
            string path = Path.Combine(directory, "GtaMpClient.ini");
            try
            {
                ClientConfig.SaveDefault(path);
                Assert.True(File.Exists(path));
                ClientConfig config = ClientConfig.Load(path);
                Assert.Equal(Protocol.DefaultPort, config.ServerPort);
                Assert.Contains("ServerHost=", File.ReadAllText(path));
            Assert.Contains("RemoteVehicles=true", File.ReadAllText(path));
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }

        [Fact]
        public void ServerConfigClampsValues()
        {
            string path = Path.Combine(Path.GetTempPath(), "gtamp-server-" + Guid.NewGuid() + ".ini");
            try
            {
                File.WriteAllText(path, "Port=0\nMaxPlayers=999\nStateTimeoutSeconds=1\nHandshakeTimeoutSeconds=999\n");
                ServerConfig config = ServerConfig.Load(path);
                Assert.Equal(1, config.Port);
                Assert.Equal(64, config.MaxPlayers);
                Assert.Equal(2, config.StateTimeoutSeconds);
                Assert.Equal(60, config.HandshakeTimeoutSeconds);
            }
            finally
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
        }

        [Fact]
        public void ServerDefaultConfigIsCreated()
        {
            string directory = Path.Combine(Path.GetTempPath(), "gtamp-server-" + Guid.NewGuid());
            string path = Path.Combine(directory, "server.ini");
            try
            {
                ServerConfig.SaveDefault(path);
                Assert.True(File.Exists(path));
                ServerConfig config = ServerConfig.Load(path);
                Assert.Equal(Protocol.DefaultPort, config.Port);
                Assert.Equal(32, config.MaxPlayers);
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
        }
    }
}
