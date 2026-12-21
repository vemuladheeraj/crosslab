using CrossLab.NodeAgent;
using CrossLab.NodeAgent.Gateway;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace CrossLab.UnitTests;

public sealed class GatewayCertificateTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"crosslab-cert-{Guid.NewGuid():N}");
    private readonly ManualTimeProvider _clock = new(DateTimeOffset.UtcNow);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public void Plain_gateways_have_none()
    {
        using var certificate = Create("http://127.0.0.1:5090");
        Assert.Null(certificate.Current);
        Assert.Empty(certificate.Fingerprints);
        certificate.PrepareReplacement();
        Assert.Empty(certificate.Fingerprints);
        Assert.False(Directory.Exists(_directory));
    }

    [Fact]
    public void It_survives_a_restart_and_keeps_its_key_private()
    {
        using var first = Create();
        using var second = Create();
        Assert.True(first.Current!.HasPrivateKey);
        Assert.True(second.Current!.HasPrivateKey);
        Assert.Equal(first.Fingerprints, second.Fingerprints);
        var file = Path.Combine(_directory, "gateway.pfx");
        if (OperatingSystem.IsWindows())
        {
            // Protected for this Windows account: not a readable certificate file.
            Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(
                () => System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(file, null));
        }
        else
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(file));
        }
    }

    [Fact]
    public void A_replacement_is_used_only_after_it_was_reported()
    {
        using var certificate = Create();
        var before = Assert.Single(certificate.Fingerprints);
        certificate.PrepareReplacement();
        certificate.PrepareReplacement();
        var both = certificate.Fingerprints;
        Assert.Equal(2, both.Count);
        Assert.Equal(before, both[0]);

        // A report that was on its way before the replacement existed proves nothing.
        certificate.Confirm([before]);
        certificate.Confirm(null);
        Assert.Equal(both, certificate.Fingerprints);

        certificate.Confirm(both);
        Assert.Equal([both[1]], certificate.Fingerprints);
        using var restarted = Create();
        Assert.Equal([both[1]], restarted.Fingerprints);
    }

    [Fact]
    public void It_is_renewed_before_it_expires_and_replaced_when_damaged()
    {
        using var certificate = Create();
        Assert.False(certificate.NeedsRenewal);
        _clock.Advance(TimeSpan.FromDays(340));
        Assert.True(certificate.NeedsRenewal);
        using var restarted = Create();
        Assert.False(restarted.NeedsRenewal);
        Assert.NotEqual(certificate.Fingerprints, restarted.Fingerprints);

        File.WriteAllText(Path.Combine(_directory, "gateway.pfx"), "damaged");
        using var repaired = Create();
        Assert.NotEqual(restarted.Fingerprints, repaired.Fingerprints);
    }

    private GatewayCertificate Create(string listenUrl = "https://0.0.0.0:5090") => new(
        new AgentStateStore(Options.Create(new AgentOptions { StateDirectory = _directory })),
        Options.Create(new GatewayOptions { ListenUrl = listenUrl }), _clock, NullLogger<GatewayCertificate>.Instance);
}
