using CrossLab.Contracts.Operations;

namespace CrossLab.Application.Abstractions;

/// <summary>Checks the parts only the control plane's own process can see: database, storage and configuration.</summary>
public interface IInstallationProbe
{
    Task<IReadOnlyList<DiagnosticCheckDto>> CheckAsync(CancellationToken cancellationToken);
}
