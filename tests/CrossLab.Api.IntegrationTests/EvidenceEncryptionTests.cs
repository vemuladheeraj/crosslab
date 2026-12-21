using System.Security.Cryptography;
using CrossLab.Application.Abstractions;
using CrossLab.Application.Sessions;
using CrossLab.Infrastructure.Artifacts;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CrossLab.Api.IntegrationTests;

/// <summary>The encrypted evidence store on real files.</summary>
public sealed class EvidenceEncryptionTests : IDisposable
{
    private const int Chunk = EncryptedArtifact.ChunkBytes;
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"crosslab-enc-{Guid.NewGuid():N}");
    private readonly string _key1 = NewKey("k1");
    private readonly string _key2 = NewKey("k2");
    private readonly Guid _session = Guid.NewGuid();
    private readonly Guid _artifact = Guid.NewGuid();

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(Chunk - 1)]
    [InlineData(Chunk)]
    [InlineData(Chunk + 1)]
    [InlineData((3 * Chunk) + 17)]
    public async Task Content_comes_back_and_the_disk_holds_none_of_it(int size)
    {
        var content = Content(size);
        var store = Store(_key1);
        var stored = await store.WriteAsync(_session, _artifact, new DribblingStream(content), long.MaxValue, CancellationToken.None);
        Assert.Equal(new StoredArtifact(size, Convert.ToHexStringLower(SHA256.HashData(content))), stored);
        Assert.Equal(content, Read(store));
        if (size > 64)
        {
            Assert.Equal(-1, (await File.ReadAllBytesAsync(PathOnDisk)).AsSpan().IndexOf(content.AsSpan(0, 32)));
        }

        // Ranges, for players that seek in a video.
        using var stream = store.OpenRead(_session, _artifact)!;
        Assert.Equal(size, stream.Length);
        stream.Seek(-1, SeekOrigin.End);
        Assert.Equal(content[^1], stream.ReadByte());
        Assert.Equal(-1, stream.ReadByte());
    }

    [Fact]
    public async Task Any_change_to_the_file_is_noticed()
    {
        var store = Store(_key1);
        await WriteAsync(store, Content((2 * Chunk) + 100));
        var good = await File.ReadAllBytesAsync(PathOnDisk);

        // One flipped bit in the header, in the first, a middle and the last chunk, and in the last tag.
        foreach (var at in new[] { 20, 30, 200, Chunk + 500, good.Length - 40, good.Length - 1 })
        {
            var bad = (byte[])good.Clone();
            bad[at] ^= 1;
            await File.WriteAllBytesAsync(PathOnDisk, bad);
            Assert.Throws<ArtifactUnreadableException>(() => Read(store));
        }

        // Cut at the end of a whole chunk, which leaves only valid chunks behind.
        var header = good.Length - ((2 * (Chunk + 16)) + 116);
        await File.WriteAllBytesAsync(PathOnDisk, good[..(header + Chunk + 16)]);
        Assert.Throws<ArtifactUnreadableException>(() => Read(store));
        await File.WriteAllBytesAsync(PathOnDisk, good[..header]);
        Assert.Throws<ArtifactUnreadableException>(() => Read(store));

        // Two chunks swapped.
        var swapped = (byte[])good.Clone();
        good.AsSpan(header, Chunk + 16).CopyTo(swapped.AsSpan(header + Chunk + 16));
        good.AsSpan(header + Chunk + 16, Chunk + 16).CopyTo(swapped.AsSpan(header));
        await File.WriteAllBytesAsync(PathOnDisk, swapped);
        Assert.Throws<ArtifactUnreadableException>(() => Read(store));
    }

    [Fact]
    public async Task A_file_cannot_stand_in_for_another_session()
    {
        var store = Store(_key1);
        await WriteAsync(store, Content(500));
        var other = Guid.NewGuid();
        Directory.CreateDirectory(Path.Combine(_root, other.ToString("N")));
        File.Copy(PathOnDisk, Path.Combine(_root, other.ToString("N"), _artifact.ToString("N")));
        Assert.Throws<ArtifactUnreadableException>(() => store.OpenRead(other, _artifact));
    }

    [Fact]
    public async Task Wrong_or_missing_keys_are_refused_without_leaking_them()
    {
        await WriteAsync(Store(_key1), Content(500));
        Assert.Contains("'k1'", Assert.Throws<ArtifactUnreadableException>(() => Read(Store(_key2))).Message, StringComparison.Ordinal);
        Assert.Throws<ArtifactUnreadableException>(() => Read(Store(string.Empty)));
        Assert.Throws<ArtifactUnreadableException>(() => Read(Store(NewKey("k1"))));

        Assert.Contains("RequireEncryption", Assert.Throws<InvalidOperationException>(() => Store(string.Empty, require: true)).Message, StringComparison.Ordinal);
        foreach (var bad in new[] { "no-colon", ":" + _key1[3..], "k1:AAAA", "k1:not base64" })
        {
            var message = Assert.Throws<InvalidOperationException>(() => Store(bad)).Message;
            Assert.DoesNotContain(bad, message, StringComparison.Ordinal);
        }

        Assert.Throws<InvalidOperationException>(() => Store(_key1, previous: _key1));
    }

    [Fact]
    public async Task Older_files_move_to_the_current_key()
    {
        var plain = Content(Chunk + 9);
        await WriteAsync(Store(string.Empty), plain);
        Assert.Equal(plain, await File.ReadAllBytesAsync(PathOnDisk));

        // Files from before encryption stay readable, and are encrypted at start.
        var first = Store(_key1);
        Assert.Equal(plain, Read(first));
        Assert.Equal((1, 0, 0), await first.ConvertAsync(CancellationToken.None));
        Assert.Equal("k1", KeyIdOnDisk());
        Assert.Equal(plain, Read(first));

        // A new key takes over; afterwards the old one is not needed.
        Assert.Equal((0, 1, 0), await Store(_key2).ConvertAsync(CancellationToken.None));
        Assert.Equal((1, 0, 0), await Store(_key2, previous: _key1).ConvertAsync(CancellationToken.None));
        Assert.Equal("k2", KeyIdOnDisk());
        Assert.Equal(plain, Read(Store(_key2, require: true)));
        Assert.Equal((0, 0, 0), await Store(_key2).ConvertAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Required_encryption_refuses_planted_files()
    {
        await WriteAsync(Store(string.Empty), Content(100));
        var strict = Store(_key1, require: true);
        Assert.Throws<ArtifactUnreadableException>(() => strict.OpenRead(_session, _artifact));
        Assert.Equal((0, 0, 1), await strict.ConvertAsync(CancellationToken.None));
        Assert.Null(KeyIdOnDisk());
    }

    [Fact]
    public async Task Failed_and_oversized_uploads_leave_nothing_behind()
    {
        var store = Store(_key1);
        Assert.Null(await store.WriteAsync(_session, _artifact, new MemoryStream(Content(101)), 100, CancellationToken.None));
        Assert.Null(await store.WriteAsync(_session, _artifact, new MemoryStream(), 100, CancellationToken.None));
        await Assert.ThrowsAsync<IOException>(
            () => store.WriteAsync(_session, _artifact, new DribblingStream(Content(Chunk * 2), failAt: Chunk + 5), long.MaxValue, CancellationToken.None));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
        Assert.Null(store.OpenRead(_session, _artifact));
    }

    private string PathOnDisk => Path.Combine(_root, _session.ToString("N"), _artifact.ToString("N"));

    private static string NewKey(string id) => $"{id}:{Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))}";

    private static byte[] Content(int size) => RandomNumberGenerator.GetBytes(size);

    private string? KeyIdOnDisk()
    {
        using var file = File.OpenRead(PathOnDisk);
        return EncryptedArtifact.ReadKeyId(file);
    }

    private async Task WriteAsync(LocalArtifactStore store, byte[] content) =>
        Assert.NotNull(await store.WriteAsync(_session, _artifact, new MemoryStream(content), long.MaxValue, CancellationToken.None));

    private byte[] Read(LocalArtifactStore store)
    {
        using var stream = store.OpenRead(_session, _artifact)!;
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private LocalArtifactStore Store(string key, string previous = "", bool require = false) => new(
        Options.Create(new ArtifactOptions { Directory = _root, EncryptionKey = key, PreviousEncryptionKeys = previous, RequireEncryption = require }),
        new Environment());

    private sealed class Environment : IHostEnvironment
    {
        public string ApplicationName { get; set; } = "tests";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public string EnvironmentName { get; set; } = "Testing";
    }

    /// <summary>Hands out a few bytes at a time, as a network does.</summary>
    private sealed class DribblingStream(byte[] content, int failAt = int.MaxValue) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position >= failAt
                ? throw new IOException("The connection was lost.")
                : base.ReadAsync(buffer[..Math.Min(buffer.Length, 7000)], cancellationToken);
    }
}
