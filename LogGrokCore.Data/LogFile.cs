using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;
using UtfUnknown;

namespace LogGrokCore.Data
{
    public class LogFile : IDisposable
    {
        private readonly SafeFileHandle _handle;
        private readonly Lazy<Encoding> _encoding;
        private readonly byte _xorMask;
        private int _disposed;

        public LogFile(string filePath, byte xorMask)
        {
            _xorMask = xorMask;
            FilePath = filePath;
            _handle = File.OpenHandle(
                FilePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            try
            {
                FileSize = RandomAccess.GetLength(_handle);
            }
            catch
            {
                _handle.Dispose();
                throw;
            }

            _encoding = new Lazy<Encoding>(DetectEncoding);
        }

        public string FilePath { get;  }

        public long FileSize { get; }

        public Encoding Encoding => _encoding.Value;

        public Stream OpenForSequentialRead()
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                throw new ObjectDisposedException(nameof(LogFile));
            }

            Stream stream = new HandleStream(_handle);
            return _xorMask == 0 ? stream : new MaskedStream(stream, _xorMask);
        }

        internal int ReadAt(long position, Span<byte> buffer)
        {
            if (Volatile.Read(ref _disposed) != 0 || _handle.IsClosed)
            {
                throw new ObjectDisposedException(nameof(LogFile));
            }

            if (position < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(position), "Position must be non-negative.");
            }

            var totalRead = 0;
            while (totalRead < buffer.Length)
            {
                var read = RandomAccess.Read(_handle, buffer.Slice(totalRead), position + totalRead);
                if (read == 0)
                {
                    break;
                }

                totalRead += read;
            }

            if (_xorMask != 0 && totalRead > 0)
            {
                ApplyXorMask(buffer.Slice(0, totalRead), _xorMask);
            }

            return totalRead;
        }

        private static void ApplyXorMask(Span<byte> buffer, byte xorMask)
        {
            var key = unchecked(xorMask * 0x0101010101010101UL);
            var ulongCount = buffer.Length / sizeof(ulong);
            var ulongSpan = MemoryMarshal.Cast<byte, ulong>(buffer.Slice(0, ulongCount * sizeof(ulong)));
            for (var i = 0; i < ulongSpan.Length; i++)
            {
                ulongSpan[i] ^= key;
            }

            for (var i = ulongCount * sizeof(ulong); i < buffer.Length; i++)
            {
                buffer[i] ^= xorMask;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            _handle.Dispose();
        }

        private readonly Encoding[] _unicodeEncodings = new[]
        {
            Encoding.Unicode, Encoding.BigEndianUnicode, Encoding.UTF8,
            Encoding.UTF32
        };

        private Encoding DetectEncoding()
        {
            var buffer = new byte[8192];
            using var stream = OpenForSequentialRead();
            int length = 0, read;
            while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
                length += read;

            // an empty file gives the default encoding
            if (length == 0)
                return Encoding.UTF8;

            var span = buffer.AsSpan(0, length);

            // try to find BOM
            foreach (var unicodeEncoding in _unicodeEncodings)
            {
                if (span.StartsWith(unicodeEncoding.Preamble))
                    return unicodeEncoding;
            }
            
            // try to detect BOM-less utf-16 by crlfs 
            var crlf = "\r\n";
            var crlfUnicode = Encoding.Unicode.GetBytes(crlf);
            var crlfBigEndianUnicode = Encoding.BigEndianUnicode.GetBytes(crlf);

            var haveUnicodeCrlf = span.IndexOf(crlfUnicode) >= 0;
            var haveBigEndianUnicodeCrlf = span.IndexOf(crlfBigEndianUnicode) >= 0;
            if (haveUnicodeCrlf && !haveBigEndianUnicodeCrlf) 
                return Encoding.Unicode;
            if (!haveUnicodeCrlf && haveBigEndianUnicodeCrlf) 
                return Encoding.BigEndianUnicode;
            
            // try to detect BOM-less utf-16 by nulls distribution
            var evenNullCount = 0;
            var oddNullCount = 0;
            for (var i = 0; i < length / 2; i++)
            {
                if (buffer[i*2] == 0) evenNullCount++;
                if (buffer[i*2 + 1] == 0) oddNullCount++;
            }

            var possibleUnicodeCharPercent = oddNullCount * 2 * 100 / length;
            var possibleBigEndianCharPercent =  evenNullCount * 2 * 100/ length;
            if (possibleUnicodeCharPercent > 70 && possibleBigEndianCharPercent < 10)
            {
                return Encoding.Unicode;
            }
            
            if (possibleBigEndianCharPercent > 70 && possibleUnicodeCharPercent < 10)
            {
                return Encoding.BigEndianUnicode;
            }

            var detectResult = CharsetDetector.DetectFromBytes(buffer, 0, length);
            var detectedEncoding = detectResult?.Detected?.Encoding ?? Encoding.UTF8;
            
            return detectedEncoding != Encoding.ASCII ? detectedEncoding : Encoding.UTF8;
        }

        private sealed class HandleStream : Stream
        {
            private readonly SafeFileHandle _handle;
            private long _position;
            private bool _disposed;

            public HandleStream(SafeFileHandle handle)
            {
                _handle = handle;
            }

            public override bool CanRead => !_disposed && !_handle.IsClosed;

            public override bool CanSeek => !_disposed && !_handle.IsClosed;

            public override bool CanWrite => false;

            public override long Length
            {
                get
                {
                    ThrowIfDisposed();
                    return RandomAccess.GetLength(_handle);
                }
            }

            public override long Position
            {
                get
                {
                    ThrowIfDisposed();
                    return _position;
                }
                set
                {
                    ThrowIfDisposed();
                    if (value < 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(value), "Position must be non-negative.");
                    }

                    _position = value;
                }
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count)
            {
                ValidateBufferArguments(buffer, offset, count);
                return Read(buffer.AsSpan(offset, count));
            }

            public override int Read(Span<byte> buffer)
            {
                ThrowIfDisposed();
                if (buffer.IsEmpty)
                {
                    return 0;
                }

                var bytesRead = RandomAccess.Read(_handle, buffer, _position);
                _position += bytesRead;
                return bytesRead;
            }

            public override int ReadByte()
            {
                Span<byte> singleByte = stackalloc byte[1];
                return Read(singleByte) == 0 ? -1 : singleByte[0];
            }

            public override long Seek(long offset, SeekOrigin origin)
            {
                ThrowIfDisposed();
                var newPosition = origin switch
                {
                    SeekOrigin.Begin => offset,
                    SeekOrigin.Current => _position + offset,
                    SeekOrigin.End => RandomAccess.GetLength(_handle) + offset,
                    _ => throw new ArgumentException("Invalid seek origin.", nameof(origin))
                };

                if (newPosition < 0)
                {
                    throw new IOException("Attempted to seek before the beginning of the stream.");
                }

                _position = newPosition;
                return _position;
            }

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                _disposed = true;
                base.Dispose(disposing);
            }

            private void ThrowIfDisposed()
            {
                if (_disposed)
                {
                    throw new ObjectDisposedException(nameof(HandleStream));
                }

                if (_handle.IsClosed)
                {
                    throw new ObjectDisposedException(nameof(LogFile));
                }
            }
        }
    }
}