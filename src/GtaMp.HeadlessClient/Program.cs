using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using GtaMp.Shared;
using LiteNetLib;

namespace GtaMp.HeadlessClient
{
    /// <summary>
    /// Console-only client used to verify the server and shared sync logic on machines
    /// where GTA V cannot run (for example an Android/Termux build host).
    ///
    /// It connects with the real protocol, sends simulated 25 Hz player state and reports
    /// how many remote states it received. It does not load any GTA assembly.
    /// </summary>
    internal static class Program
    {
        private static int Main(string[] args)
        {
            string host = "127.0.0.1";
            int port = Protocol.DefaultPort;
            string name = "Headless";
            double seconds = 8.0;
            bool expectRemote = false;
            int minRemoteStates = 5;
            GameVersionKind gameVersion = GameVersionKind.Enhanced;
            ushort protocolVersion = Protocol.Version;

            for (int i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--host":
                        host = Next(args, ref i, host);
                        break;
                    case "--port":
                        port = int.Parse(Next(args, ref i, port.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                        break;
                    case "--name":
                        name = Next(args, ref i, name);
                        break;
                    case "--seconds":
                        seconds = double.Parse(Next(args, ref i, seconds.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                        break;
                    case "--expect-remote":
                        expectRemote = true;
                        break;
                    case "--min-remote-states":
                        minRemoteStates = int.Parse(Next(args, ref i, minRemoteStates.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                        break;
                    case "--game":
                        gameVersion = ParseGameVersion(Next(args, ref i, "enhanced"));
                        break;
                    case "--protocol":
                        protocolVersion = ushort.Parse(Next(args, ref i, protocolVersion.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
                        break;
                    case "--help":
                    case "-h":
                        PrintUsage();
                        return 0;
                    default:
                        Console.Error.WriteLine("Unknown argument: " + args[i]);
                        PrintUsage();
                        return 2;
                }
            }

            StopwatchClock clock = new StopwatchClock();
            NetPeer peer = null;
            int remoteStateCount = 0;
            Dictionary<ushort, int> remoteStatesPerPlayer = new Dictionary<ushort, int>();

            ClientSession session = null;
            session = new ClientSession(
                new ClientSessionOptions
                {
                    DisplayName = name,
                    GameVersion = gameVersion,
                    ProtocolVersion = protocolVersion
                },
                clock,
                (data, delivery) =>
                {
                    if (peer == null || peer.ConnectionState != ConnectionState.Connected)
                    {
                        return false;
                    }

                    byte channel = delivery == PacketDelivery.ReliableOrdered
                        ? (byte)Protocol.ControlChannel
                        : (byte)Protocol.StateChannel;
                    DeliveryMethod method = delivery == PacketDelivery.ReliableOrdered
                        ? DeliveryMethod.ReliableOrdered
                        : DeliveryMethod.Sequenced;
                    peer.Send(data, channel, method);
                    return true;
                });

            session.Log += message => Console.WriteLine("[" + name + "] " + message);
            session.ConnectionClosed += reason => Console.WriteLine("[" + name + "] " + reason);
            session.HandshakeCompleted += response =>
            {
                if (response.Accepted)
                {
                    Console.WriteLine("[" + name + "] connected as player " + response.PlayerId);
                }
                else
                {
                    Console.WriteLine("[" + name + "] REJECTED: " + response.Reason);
                }
            };
            session.RemotePlayerJoined += player =>
                Console.WriteLine("[" + name + "] sees player " + player.Id + " '" + player.DisplayName + "' (" + player.GameVersion + ")");
            session.RemotePlayerLeft += (playerId, reason) =>
                Console.WriteLine("[" + name + "] player " + playerId + " left: " + reason);
            session.RemoteStateReceived += (player, state) =>
            {
                remoteStateCount++;
                int count;
                remoteStatesPerPlayer.TryGetValue(player.Id, out count);
                remoteStatesPerPlayer[player.Id] = count + 1;
            };

            EventBasedNetListener listener = new EventBasedNetListener();
            listener.PeerConnectedEvent += connectedPeer =>
            {
                peer = connectedPeer;
                Console.WriteLine("[" + name + "] UDP connected");
                session.OnConnected();
            };
            listener.NetworkReceiveEvent += (fromPeer, reader, channel, deliveryMethod) =>
            {
                session.OnPacket(reader.GetRemainingBytes());
            };
            listener.PeerDisconnectedEvent += (fromPeer, info) =>
            {
                peer = null;
                session.OnDisconnected();
                Console.WriteLine("[" + name + "] UDP disconnected: " + info.Reason);
            };
            listener.NetworkErrorEvent += (endPoint, error) =>
            {
                Console.WriteLine("[" + name + "] network error from " + endPoint + ": " + error);
            };

            NetManager net = new NetManager(listener)
            {
                // Channel 0 is control/reliable, channel 1 is state/unreliable-sequenced.
                // LiteNetLib defaults to a single channel, so this must be explicit.
                ChannelsCount = 2,
                AutoRecycle = true,
                DisconnectTimeout = 5000,
                UpdateTime = 15,
                ReconnectDelay = 500,
                MaxConnectAttempts = 3
            };

            if (!net.Start())
            {
                Console.Error.WriteLine("Could not start UDP client");
                return 1;
            }

            Console.WriteLine("[" + name + "] connecting to " + host + ":" + port + " as " + gameVersion + ", protocol " + protocolVersion);
            net.Connect(host, port, Protocol.ConnectionKey);

            double startedAt = clock.NowSeconds;
            while (clock.NowSeconds - startedAt < seconds)
            {
                net.PollEvents();

                if (session.IsRejected)
                {
                    break;
                }

                if (session.IsHandshaken)
                {
                    session.Update(Simulate(clock.NowSeconds - startedAt));
                }

                Thread.Sleep(10);
            }

            net.Stop();

            int playersWithEnoughStates = 0;
            foreach (KeyValuePair<ushort, int> entry in remoteStatesPerPlayer)
            {
                if (entry.Value >= minRemoteStates)
                {
                    playersWithEnoughStates++;
                }
            }

            Console.WriteLine(
                "[" + name + "] summary: handshake=" + (session.IsHandshaken ? "accepted" : "not-accepted")
                + " localId=" + session.LocalPlayerId
                + " remotePlayers=" + session.Players.Count
                + " remoteStates=" + remoteStateCount
                + " playersWithEnoughStates=" + playersWithEnoughStates
                + " ping=" + session.PingMs.ToString("0.0", CultureInfo.InvariantCulture) + "ms"
                + " loss=" + session.PacketLossPercent.ToString("0.0", CultureInfo.InvariantCulture) + "%"
                + " connectedPlayers=" + session.ConnectedPlayerCount);

            if (!session.IsHandshaken)
            {
                if (!string.IsNullOrEmpty(session.LastError))
                {
                    Console.Error.WriteLine("[" + name + "] failure: " + session.LastError);
                }

                return 1;
            }

            if (expectRemote && playersWithEnoughStates == 0)
            {
                Console.Error.WriteLine(
                    "[" + name + "] failure: expected at least one remote player with "
                    + minRemoteStates + " states");
                return 1;
            }

            return 0;
        }

        private static PlayerState Simulate(double elapsedSeconds)
        {
            // A small circle around a fixed point. The values are intentionally ordinary
            // GTA coordinates so the server relay and quantization are exercised.
            const float radius = 5f;
            const double angularSpeed = 0.7;
            double angle = elapsedSeconds * angularSpeed;

            float x = 100f + (float)Math.Cos(angle) * radius;
            float y = 20f + (float)Math.Sin(angle) * radius;
            float z = 10f;

            float vx = (float)(-Math.Sin(angle) * radius * angularSpeed);
            float vy = (float)(Math.Cos(angle) * radius * angularSpeed);
            float heading = (float)((angle * 180.0 / Math.PI + 90.0) % 360.0);

            return new PlayerState
            {
                Position = new Vec3(x, y, z),
                Heading = heading,
                Velocity = new Vec3(vx, vy, 0f),
                Health = 200,
                Movement = MovementState.Walk,
                WeaponHash = 0x1B06D571,
                InVehicle = false
            };
        }

        private static string Next(string[] args, ref int index, string fallback)
        {
            if (index + 1 >= args.Length)
            {
                return fallback;
            }

            index++;
            return args[index];
        }

        private static GameVersionKind ParseGameVersion(string value)
        {
            if (string.Equals(value, "legacy", StringComparison.OrdinalIgnoreCase))
            {
                return GameVersionKind.Legacy;
            }

            return GameVersionKind.Enhanced;
        }

        private static void PrintUsage()
        {
            Console.WriteLine("GtaMp.HeadlessClient options:");
            Console.WriteLine("  --host <address>          default 127.0.0.1");
            Console.WriteLine("  --port <udp-port>         default " + Protocol.DefaultPort);
            Console.WriteLine("  --name <display-name>     default Headless");
            Console.WriteLine("  --seconds <seconds>       default 8");
            Console.WriteLine("  --game legacy|enhanced    default enhanced");
            Console.WriteLine("  --protocol <version>      default " + Protocol.Version);
            Console.WriteLine("  --expect-remote           fail unless a remote player is observed");
            Console.WriteLine("  --min-remote-states <n>   default 5");
        }
    }
}
