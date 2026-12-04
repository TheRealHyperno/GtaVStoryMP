using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using GtaMp.Shared;
using LiteNetLib;

namespace GtaMp.Server
{
    internal static class Program
    {
        private static readonly Dictionary<int, NetPeer> Peers = new Dictionary<int, NetPeer>();
        private static readonly Dictionary<int, double> PendingClose = new Dictionary<int, double>();
        private static readonly IClock Clock = new StopwatchClock();

        private static NetManager _net;
        private static ServerCore _core;
        private static volatile bool _running = true;

        public static int Main(string[] args)
        {
            string configPath = args.Length > 0
                ? args[0]
                : Path.Combine(AppContext.BaseDirectory, "server.ini");

            ServerConfig config;
            try
            {
                ServerConfig.SaveDefault(configPath);
                config = ServerConfig.Load(configPath);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Could not load server config: " + ex.Message);
                return 1;
            }

            Console.WriteLine("GTA V Story Mode Multiplayer server");
            Console.WriteLine("Protocol " + Protocol.Version + ", config " + configPath);
            Console.WriteLine("Max players " + config.MaxPlayers + ", state timeout " + config.StateTimeoutSeconds + "s");

            _core = new ServerCore(new ServerOptions
            {
                MaxPlayers = config.MaxPlayers,
                StateTimeoutSeconds = config.StateTimeoutSeconds,
                HandshakeTimeoutSeconds = config.HandshakeTimeoutSeconds
            });
            _core.Log = Log;

            EventBasedNetListener listener = new EventBasedNetListener();
            listener.ConnectionRequestEvent += request =>
            {
                // A shared key is only a lightweight filter, not authentication.
                request.AcceptIfKey(Protocol.ConnectionKey);
            };

            listener.PeerConnectedEvent += peer =>
            {
                Peers[peer.Id] = peer;
                Log("UDP connection id " + peer.Id + " established");
                Dispatch(_core.OnConnected(peer.Id, Clock.NowSeconds));
            };

            listener.NetworkReceiveEvent += (peer, reader, channel, deliveryMethod) =>
            {
                byte[] data = reader.GetRemainingBytes();
                Dispatch(_core.HandlePacket(peer.Id, data, Clock.NowSeconds));
            };

            listener.PeerDisconnectedEvent += (peer, disconnectInfo) =>
            {
                Peers.Remove(peer.Id);
                PendingClose.Remove(peer.Id);
                Dispatch(_core.OnDisconnected(peer.Id, Clock.NowSeconds));
            };

            listener.NetworkErrorEvent += (endPoint, socketError) =>
            {
                Log("Network error from " + endPoint + ": " + socketError);
            };

            _net = new NetManager(listener)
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

            if (!_net.Start(config.Port))
            {
                Console.Error.WriteLine("Could not bind UDP port " + config.Port + ".");
                return 1;
            }

            Console.WriteLine("Listening on UDP port " + config.Port + ". Press Ctrl+C to stop.");

            Console.CancelKeyPress += (sender, eventArgs) =>
            {
                eventArgs.Cancel = true;
                _running = false;
            };

            while (_running)
            {
                _net.PollEvents();
                Dispatch(_core.Tick(Clock.NowSeconds));
                ProcessPendingCloses();
                Thread.Sleep(5);
            }

            Log("Stopping server");
            _net.Stop();
            return 0;
        }

        private static void Dispatch(IReadOnlyList<OutboundMessage> messages)
        {
            if (messages == null)
            {
                return;
            }

            for (int i = 0; i < messages.Count; i++)
            {
                OutboundMessage message = messages[i];
                NetPeer peer;
                if (!Peers.TryGetValue(message.ConnectionId, out peer))
                {
                    continue;
                }

                if (message.Data != null && message.Data.Length > 0)
                {
                    // LiteNetLib 1.3.x calls unreliable-ordered delivery "Sequenced".
                    DeliveryMethod delivery = message.Delivery == PacketDelivery.ReliableOrdered
                        ? DeliveryMethod.ReliableOrdered
                        : DeliveryMethod.Sequenced;
                    byte channel = message.Delivery == PacketDelivery.ReliableOrdered
                        ? (byte)Protocol.ControlChannel
                        : (byte)Protocol.StateChannel;
                    peer.Send(message.Data, channel, delivery);
                }

                if (message.CloseConnection)
                {
                    // Give LiteNetLib a moment to flush the rejection/close packet before
                    // the peer is disconnected.
                    PendingClose[peer.Id] = Clock.NowSeconds + 0.5;
                }
            }
        }

        private static void ProcessPendingCloses()
        {
            if (PendingClose.Count == 0)
            {
                return;
            }

            double now = Clock.NowSeconds;
            List<int> due = null;
            foreach (KeyValuePair<int, double> entry in PendingClose)
            {
                if (now >= entry.Value)
                {
                    if (due == null)
                    {
                        due = new List<int>();
                    }

                    due.Add(entry.Key);
                }
            }

            if (due == null)
            {
                return;
            }

            for (int i = 0; i < due.Count; i++)
            {
                int peerId = due[i];
                PendingClose.Remove(peerId);
                NetPeer peer;
                if (Peers.TryGetValue(peerId, out peer))
                {
                    Log("Closing connection " + peerId);
                    peer.Disconnect();
                }
            }
        }

        private static void Log(string message)
        {
            Console.WriteLine("[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);
        }
    }
}
