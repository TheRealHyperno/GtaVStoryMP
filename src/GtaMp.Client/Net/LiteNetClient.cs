using System;
using GtaMp.Shared;
using LiteNetLib;

namespace GtaMp.Client.Net
{
    /// <summary>
    /// Thin LiteNetLib adapter for the game client. It only translates transport events
    /// into ClientSession calls; all protocol decisions live in the shared library.
    ///
    /// LiteNetLib 1.3.x note: DeliveryMethod.Sequenced is its unreliable-ordered mode.
    /// </summary>
    public sealed class LiteNetClient
    {
        private readonly ClientConfig _config;
        private readonly IClock _clock;
        private readonly ClientSession _session;
        private readonly Action<string> _log;
        private readonly EventBasedNetListener _listener;

        private NetManager _net;
        private NetPeer _peer;
        private bool _stopped;
        private double _nextReconnectAt = double.PositiveInfinity;

        public LiteNetClient(ClientConfig config, IClock clock, ClientSession session, Action<string> log)
        {
            _config = config;
            _clock = clock;
            _session = session;
            _log = log;

            _listener = new EventBasedNetListener();
            _listener.PeerConnectedEvent += OnPeerConnected;
            _listener.PeerDisconnectedEvent += OnPeerDisconnected;
            _listener.NetworkReceiveEvent += OnNetworkReceive;
            _listener.NetworkErrorEvent += OnNetworkError;

            CreateManager();
        }

        public bool IsConnected
        {
            get { return _peer != null && _peer.ConnectionState == ConnectionState.Connected; }
        }

        public void Start()
        {
            _stopped = false;

            try
            {
                if (!_net.Start())
                {
                    Log("Could not start UDP socket");
                    ScheduleReconnect(5);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("UDP start failed: " + ex.Message);
                ScheduleReconnect(5);
                return;
            }

            Connect();
        }

        public void Poll()
        {
            if (_net != null)
            {
                _net.PollEvents();
            }

            if (!_stopped
                && _config.AutoReconnect
                && _peer == null
                && _clock.NowSeconds >= _nextReconnectAt)
            {
                Restart();
            }
        }

        public bool Send(byte[] data, PacketDelivery delivery)
        {
            if (_peer == null || _peer.ConnectionState != ConnectionState.Connected)
            {
                return false;
            }

            try
            {
                byte channel = delivery == PacketDelivery.ReliableOrdered
                    ? (byte)Protocol.ControlChannel
                    : (byte)Protocol.StateChannel;
                DeliveryMethod method = delivery == PacketDelivery.ReliableOrdered
                    ? DeliveryMethod.ReliableOrdered
                    : DeliveryMethod.Sequenced;

                _peer.Send(data, channel, method);
                return true;
            }
            catch (Exception ex)
            {
                Log("UDP send failed: " + ex.Message);
                return false;
            }
        }

        public void Stop()
        {
            _stopped = true;
            _nextReconnectAt = double.PositiveInfinity;

            try
            {
                if (_net != null)
                {
                    _net.Stop();
                }
            }
            catch
            {
                // Shutting down anyway.
            }

            _peer = null;
            _session.OnDisconnected();
        }

        private void CreateManager()
        {
            try
            {
                if (_net != null)
                {
                    _net.Stop();
                }
            }
            catch
            {
                // Ignore old socket shutdown failures.
            }

            _net = new NetManager(_listener)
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
        }

        private void Connect()
        {
            _nextReconnectAt = _clock.NowSeconds + 10.0;
            Log("Connecting to " + _config.ServerHost + ":" + _config.ServerPort);

            try
            {
                _net.Connect(_config.ServerHost, _config.ServerPort, Protocol.ConnectionKey);
            }
            catch (Exception ex)
            {
                Log("Connect failed: " + ex.Message);
                ScheduleReconnect(5);
            }
        }

        private void Restart()
        {
            Log("Reconnecting...");
            CreateManager();

            try
            {
                if (!_net.Start())
                {
                    Log("Could not restart UDP socket");
                    ScheduleReconnect(5);
                    return;
                }
            }
            catch (Exception ex)
            {
                Log("UDP restart failed: " + ex.Message);
                ScheduleReconnect(5);
                return;
            }

            Connect();
        }

        private void OnPeerConnected(NetPeer peer)
        {
            _peer = peer;
            _nextReconnectAt = double.PositiveInfinity;
            Log("UDP connected");
            _session.OnConnected();
        }

        private void OnPeerDisconnected(NetPeer peer, DisconnectInfo info)
        {
            _peer = null;
            _session.OnDisconnected();
            Log("UDP disconnected: " + info.Reason);

            if (!_stopped && _config.AutoReconnect)
            {
                ScheduleReconnect(_config.ReconnectDelaySeconds);
            }
        }

        private void OnNetworkReceive(NetPeer peer, NetPacketReader reader, byte channel, DeliveryMethod deliveryMethod)
        {
            _session.OnPacket(reader.GetRemainingBytes());
        }

        private void OnNetworkError(System.Net.IPEndPoint endPoint, System.Net.Sockets.SocketError error)
        {
            Log("Network error from " + endPoint + ": " + error);
        }

        private void ScheduleReconnect(int seconds)
        {
            if (seconds < 1)
            {
                seconds = 1;
            }

            _nextReconnectAt = _clock.NowSeconds + seconds;
        }

        private void Log(string message)
        {
            if (_log != null)
            {
                _log(message);
            }
        }
    }
}
