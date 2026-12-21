using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using CrossLab.NodeAgent.Runtime;
using CrossLab.NodeAgent.State;
using Microsoft.Extensions.Options;

namespace CrossLab.NodeAgent.Gateway;

/// <summary>
/// The self-signed certificate of this node's HTTPS gateway. The key never leaves the machine; the control plane
/// trusts the certificate because the node reports its fingerprint over the heartbeat it signs in with.
/// Used only when <c>Agent:Gateway:ListenUrl</c> starts with https.
/// </summary>
public sealed partial class GatewayCertificate : IDisposable
{
    private const string FileName = "gateway.pfx";
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(365);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(30);

    private readonly TimeProvider _clock;
    private readonly ILogger<GatewayCertificate> _logger;
    private readonly string _path;
    private readonly List<X509Certificate2> _retired = [];
    private volatile X509Certificate2? _current;
    private volatile X509Certificate2? _next;

    public GatewayCertificate(
        AgentStateStore state, IOptions<GatewayOptions> options, TimeProvider clock, ILogger<GatewayCertificate> logger)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(options);
        _clock = clock;
        _logger = logger;
        _path = Path.Combine(Path.GetDirectoryName(state.FilePath)!, FileName);
        if (!options.Value.ListenUrl.StartsWith("https:", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        _current = Load();
        if (_current is null || NeedsRenewal)
        {
            // Nobody has seen the old one since this process started, so there is nothing to overlap with.
            _current?.Dispose();
            _current = Create();
            Save(_current);
        }
    }

    /// <summary>Null when the gateway does not use TLS of its own.</summary>
    public X509Certificate2? Current => _current;

    public bool NeedsRenewal => _current is { } c && c.NotAfter.ToUniversalTime() - _clock.GetUtcNow() < RenewBefore;

    /// <summary>What the control plane should accept: the certificate in use and, during a replacement, the next one.</summary>
    public IReadOnlyList<string> Fingerprints =>
        _current is not { } current ? []
        : _next is { } next ? [Fingerprint(current), Fingerprint(next)]
        : [Fingerprint(current)];

    /// <summary>Creates the replacement. It is not used until the control plane has heard of it.</summary>
    public void PrepareReplacement()
    {
        if (_current is not null && _next is null)
        {
            _next = Create();
        }
    }

    /// <summary>The control plane accepted a report with these fingerprints: a replacement among them is now safe to use.</summary>
    public void Confirm(IReadOnlyList<string>? reported)
    {
        if (_next is { } next && reported?.Contains(Fingerprint(next), StringComparer.Ordinal) == true)
        {
            Save(next);
            if (_current is { } old)
            {
                // Handshakes in progress may still use it.
                _retired.Add(old);
            }

            _current = next;
            _next = null;
            LogReplaced(next.NotAfter);
        }
    }

    public void Dispose()
    {
        _current?.Dispose();
        _next?.Dispose();
        _retired.ForEach(c => c.Dispose());
    }

    private static string Fingerprint(X509Certificate2 certificate) => certificate.GetCertHashString(HashAlgorithmName.SHA256);

    private X509Certificate2 Create()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=crosslab-node", key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var now = _clock.GetUtcNow();

        // An hour back, because the control plane's clock may be a little behind.
        using var created = request.CreateSelfSigned(now.AddHours(-1), now + Lifetime);

        // Windows TLS cannot use an in-memory key, so the certificate takes a round trip through PKCS#12.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.Exportable);
    }

    private X509Certificate2? Load()
    {
        if (!File.Exists(_path))
        {
            return null;
        }

        try
        {
            var bytes = File.ReadAllBytes(_path);
            if (OperatingSystem.IsWindows())
            {
                bytes = ProtectedData.Unprotect(bytes, null, DataProtectionScope.CurrentUser);
            }

            return X509CertificateLoader.LoadPkcs12(bytes, null, X509KeyStorageFlags.Exportable);
        }
        catch (Exception ex) when (ex is CryptographicException or IOException)
        {
            LogUnreadable(ex, _path);
            return null;
        }
    }

    private void Save(X509Certificate2 certificate)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        var bytes = certificate.Export(X509ContentType.Pkcs12);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (OperatingSystem.IsWindows())
        {
            bytes = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        }
        else
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        var temporary = _path + ".new";
        using (var file = new FileStream(temporary, options))
        {
            file.Write(bytes);
        }

        File.Move(temporary, _path, overwrite: true);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Replaced the gateway certificate; the new one is valid until {NotAfter:u}")]
    private partial void LogReplaced(DateTime notAfter);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The gateway certificate {Path} cannot be read; creating a new one")]
    private partial void LogUnreadable(Exception exception, string path);
}
