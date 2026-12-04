using System;
using System.Text;

namespace GtaMp.Shared
{
    /// <summary>
    /// Small explicit little-endian writer. We do not use BinaryWriter because the wire
    /// format must stay stable across .NET Framework 4.8 and .NET 8 and be easy to unit test.
    /// </summary>
    public sealed class PacketWriter
    {
        private byte[] _buffer;
        private int _length;

        public PacketWriter(int capacity)
        {
            if (capacity < 16)
            {
                capacity = 16;
            }

            _buffer = new byte[capacity];
        }

        public PacketWriter()
            : this(128)
        {
        }

        public int Length
        {
            get { return _length; }
        }

        public void WriteByte(byte value)
        {
            EnsureCapacity(1);
            _buffer[_length++] = value;
        }

        public void WriteUInt16(ushort value)
        {
            EnsureCapacity(2);
            _buffer[_length++] = (byte)(value & 0xFF);
            _buffer[_length++] = (byte)((value >> 8) & 0xFF);
        }

        public void WriteInt16(short value)
        {
            WriteUInt16(unchecked((ushort)value));
        }

        public void WriteUInt32(uint value)
        {
            EnsureCapacity(4);
            _buffer[_length++] = (byte)(value & 0xFF);
            _buffer[_length++] = (byte)((value >> 8) & 0xFF);
            _buffer[_length++] = (byte)((value >> 16) & 0xFF);
            _buffer[_length++] = (byte)((value >> 24) & 0xFF);
        }

        public void WriteBytes(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0)
            {
                return;
            }

            EnsureCapacity(bytes.Length);
            Buffer.BlockCopy(bytes, 0, _buffer, _length, bytes.Length);
            _length += bytes.Length;
        }

        /// <summary>
        /// Writes a UTF-8 string with a one-byte byte-length prefix. Long strings are
        /// truncated on a UTF-8 code point boundary so the wire format never overflows.
        /// </summary>
        public void WriteString(string value, int maxBytes)
        {
            if (maxBytes > 255)
            {
                maxBytes = 255;
            }

            if (maxBytes < 0)
            {
                maxBytes = 0;
            }

            byte[] bytes = Encoding.UTF8.GetBytes(value ?? string.Empty);
            if (bytes.Length > maxBytes)
            {
                bytes = TruncateUtf8(bytes, maxBytes);
            }

            WriteByte((byte)bytes.Length);
            WriteBytes(bytes);
        }

        public byte[] ToArray()
        {
            byte[] result = new byte[_length];
            Buffer.BlockCopy(_buffer, 0, result, 0, _length);
            return result;
        }

        private void EnsureCapacity(int extra)
        {
            int required = _length + extra;
            if (required <= _buffer.Length)
            {
                return;
            }

            int newSize = _buffer.Length;
            while (newSize < required)
            {
                newSize *= 2;
            }

            Array.Resize(ref _buffer, newSize);
        }

        private static byte[] TruncateUtf8(byte[] bytes, int maxBytes)
        {
            int length = maxBytes;

            // If the first excluded byte is a UTF-8 continuation byte, the code point
            // starting before the cut would be incomplete. Walk back to its lead byte
            // and exclude the whole code point.
            if (length < bytes.Length && (bytes[length] & 0xC0) == 0x80)
            {
                while (length > 0 && (bytes[length] & 0xC0) == 0x80)
                {
                    length--;
                }

                // bytes[length] is the lead byte of the incomplete code point.
                if (length > 0)
                {
                    length--;
                }
            }

            byte[] result = new byte[length];
            Buffer.BlockCopy(bytes, 0, result, 0, length);
            return result;
        }
    }

    /// <summary>
    /// Bounds-checked little-endian reader. Every Try* method returns false instead of
    /// throwing on a truncated or hostile packet.
    /// </summary>
    public sealed class PacketReader
    {
        private readonly byte[] _data;
        private int _position;

        public PacketReader(byte[] data)
        {
            _data = data ?? new byte[0];
        }

        public int Remaining
        {
            get { return _data.Length - _position; }
        }

        public int Position
        {
            get { return _position; }
        }

        public bool TryReadByte(out byte value)
        {
            if (Remaining < 1)
            {
                value = 0;
                return false;
            }

            value = _data[_position++];
            return true;
        }

        public bool TryReadUInt16(out ushort value)
        {
            if (Remaining < 2)
            {
                value = 0;
                return false;
            }

            value = (ushort)(_data[_position] | (_data[_position + 1] << 8));
            _position += 2;
            return true;
        }

        public bool TryReadInt16(out short value)
        {
            ushort raw;
            if (!TryReadUInt16(out raw))
            {
                value = 0;
                return false;
            }

            value = unchecked((short)raw);
            return true;
        }

        public bool TryReadUInt32(out uint value)
        {
            if (Remaining < 4)
            {
                value = 0;
                return false;
            }

            value = (uint)(_data[_position]
                | (_data[_position + 1] << 8)
                | (_data[_position + 2] << 16)
                | (_data[_position + 3] << 24));
            _position += 4;
            return true;
        }

        public bool TryReadBytes(int count, out byte[] bytes)
        {
            if (count < 0 || Remaining < count)
            {
                bytes = null;
                return false;
            }

            bytes = new byte[count];
            Buffer.BlockCopy(_data, _position, bytes, 0, count);
            _position += count;
            return true;
        }

        public bool TryReadString(int maxBytes, out string value)
        {
            byte length;
            if (!TryReadByte(out length))
            {
                value = null;
                return false;
            }

            if (length > maxBytes || Remaining < length)
            {
                value = null;
                return false;
            }

            value = Encoding.UTF8.GetString(_data, _position, length);
            _position += length;
            return true;
        }
    }
}
