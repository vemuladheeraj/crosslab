using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CrossLab.Application.Abstractions;

namespace CrossLab.Infrastructure.Artifacts;

/// <summary>
/// The encrypted file format. A header holds a random AES-256 key for this one file, encrypted with a master key.
/// The content follows in chunks of 64 KB, each sealed with AES-GCM. A chunk's nonce is its position and whether it
/// is the last, so chunks cannot be reordered or cut off; the artifact's ids are authenticated, so a file cannot
/// stand in for another one.
/// </summary>
internal static class EncryptedArtifact
{
    public const int ChunkBytes = 64 * 1024;
    public const int TagBytes = 16;
    private const int NonceBytes = 12;

    public static ReadOnlySpan<byte> Magic => "CROSSLAB-ENC-01\n"u8;

    /// <returns>The key id, or null if the file is not encrypted.</returns>
    public static string? ReadKeyId(Stream file)
    {
        Span<byte> start = stackalloc byte[Magic.Length + 1];
        if (file.ReadAtLeast(start, start.Length, throwOnEndOfStream: false) < start.Length || !start[..Magic.Length].SequenceEqual(Magic))
        {
            return null;
        }

        var id = new byte[start[^1]];
        try
        {
            file.ReadExactly(id);
        }
        catch (EndOfStreamException ex)
        {
            throw new ArtifactUnreadableException("The evidence file is incomplete.", ex);
        }

        return Encoding.UTF8.GetString(id);
    }

    public static byte[] Identity(Guid sessionId, Guid artifactId)
    {
        var ids = new byte[32];
        sessionId.TryWriteBytes(ids, bigEndian: true, out _);
        artifactId.TryWriteBytes(ids.AsSpan(16), bigEndian: true, out _);
        return ids;
    }

    /// <summary>Unique per file key, which is random for every file.</summary>
    public static void Seal(AesGcm cipher, ReadOnlySpan<byte> plain, Span<byte> output, byte[] identity, long chunk, bool last)
    {
        Span<byte> nonce = stackalloc byte[NonceBytes];
        WriteNonce(nonce, chunk, last);
        cipher.Encrypt(nonce, plain, output[..plain.Length], output.Slice(plain.Length, TagBytes), identity);
    }

    /// <summary>Writes the header and returns the cipher for the content.</summary>
    public static AesGcm WriteHeader(Stream file, string keyId, byte[] masterKey, byte[] identity)
    {
        var fileKey = RandomNumberGenerator.GetBytes(ArtifactKeys.KeyBytes);
        var nonce = RandomNumberGenerator.GetBytes(NonceBytes);
        var wrapped = new byte[fileKey.Length];
        var tag = new byte[TagBytes];
        var id = Encoding.UTF8.GetBytes(keyId);
        using (var master = new AesGcm(masterKey, TagBytes))
        {
            master.Encrypt(nonce, fileKey, wrapped, tag, (byte[])[.. id, .. identity]);
        }

        file.Write(Magic);
        file.WriteByte((byte)id.Length);
        file.Write(id);
        file.Write(nonce);
        file.Write(wrapped);
        file.Write(tag);
        var cipher = new AesGcm(fileKey, TagBytes);
        CryptographicOperations.ZeroMemory(fileKey);
        return cipher;
    }

    /// <param name="file">Positioned after the key id. Owned by the result.</param>
    public static Stream OpenContent(FileStream file, string keyId, ArtifactKeys keys, byte[] identity)
    {
        var masterKey = keys.Find(keyId)
            ?? throw new ArtifactUnreadableException($"The evidence file needs the key '{keyId}', which is not configured.");
        try
        {
            var nonce = new byte[NonceBytes];
            var wrapped = new byte[ArtifactKeys.KeyBytes];
            var tag = new byte[TagBytes];
            file.ReadExactly(nonce);
            file.ReadExactly(wrapped);
            file.ReadExactly(tag);
            var fileKey = new byte[ArtifactKeys.KeyBytes];
            using (var master = new AesGcm(masterKey, TagBytes))
            {
                master.Decrypt(nonce, wrapped, tag, fileKey, (byte[])[.. Encoding.UTF8.GetBytes(keyId), .. identity]);
            }

            var cipher = new AesGcm(fileKey, TagBytes);
            CryptographicOperations.ZeroMemory(fileKey);
            try
            {
                return new DecryptingStream(file, cipher, identity);
            }
            catch
            {
                cipher.Dispose();
                throw;
            }
        }
        catch (Exception ex) when (ex is CryptographicException or EndOfStreamException)
        {
            throw new ArtifactUnreadableException("The evidence file was changed, or its key is wrong.", ex);
        }
    }

    private static void WriteNonce(Span<byte> nonce, long chunk, bool last)
    {
        nonce.Clear();
        BinaryPrimitives.WriteInt64BigEndian(nonce, chunk);
        nonce[8] = last ? (byte)1 : (byte)0;
    }

    private sealed class DecryptingStream : Stream
    {
        private readonly FileStream _file;
        private readonly AesGcm _cipher;
        private readonly byte[] _identity;
        private readonly long _start;
        private readonly long _chunks;
        private readonly byte[] _sealed = new byte[ChunkBytes + TagBytes];
        private readonly byte[] _plain = new byte[ChunkBytes];
        private long _loaded = -1;
        private int _loadedBytes;
        private long _position;

        public DecryptingStream(FileStream file, AesGcm cipher, byte[] identity)
        {
            _file = file;
            _cipher = cipher;
            _identity = identity;
            _start = file.Position;
            var body = file.Length - _start;
            _chunks = (body + ChunkBytes + TagBytes - 1) / (ChunkBytes + TagBytes);
            Length = body - (_chunks * TagBytes);
            if (Length <= 0)
            {
                throw new CryptographicException("The file is incomplete.");
            }

            // Finds a file that was cut off before any of it is sent.
            Load(_chunks - 1);
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length { get; }

        public override long Position
        {
            get => _position;
            set
            {
                ArgumentOutOfRangeException.ThrowIfNegative(value);
                _position = value;
            }
        }

        public override int Read(Span<byte> buffer)
        {
            if (_position >= Length || buffer.IsEmpty)
            {
                return 0;
            }

            var chunk = _position / ChunkBytes;
            if (chunk != _loaded)
            {
                try
                {
                    Load(chunk);
                }
                catch (Exception ex) when (ex is CryptographicException or EndOfStreamException)
                {
                    throw new ArtifactUnreadableException("The evidence file was changed.", ex);
                }
            }

            var offset = (int)(_position % ChunkBytes);
            var count = Math.Min(buffer.Length, _loadedBytes - offset);
            _plain.AsSpan(offset, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Current => _position + offset,
            SeekOrigin.End => Length + offset,
            _ => offset,
        };

        public override void Flush()
        {
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _cipher.Dispose();
                _file.Dispose();
                CryptographicOperations.ZeroMemory(_plain);
            }

            base.Dispose(disposing);
        }

        private void Load(long chunk)
        {
            _loaded = -1;
            _file.Position = _start + (chunk * (ChunkBytes + TagBytes));
            var size = (int)Math.Min(_sealed.Length, _file.Length - _file.Position);
            if (size <= TagBytes)
            {
                throw new CryptographicException("The file is incomplete.");
            }

            _file.ReadExactly(_sealed, 0, size);
            Span<byte> nonce = stackalloc byte[NonceBytes];
            WriteNonce(nonce, chunk, last: chunk == _chunks - 1);
            var length = size - TagBytes;
            _cipher.Decrypt(nonce, _sealed.AsSpan(0, length), _sealed.AsSpan(length, TagBytes), _plain.AsSpan(0, length), _identity);
            _loaded = chunk;
            _loadedBytes = length;
        }
    }
}
