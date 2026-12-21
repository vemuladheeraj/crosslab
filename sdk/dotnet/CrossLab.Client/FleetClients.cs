using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Operations;
using CrossLab.Contracts.Sessions;

namespace CrossLab.Client;

public sealed class EnvironmentsClient
{
    private readonly Transport _transport;

    internal EnvironmentsClient(Transport transport) => _transport = transport;

    public Task<IReadOnlyList<EnvironmentDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<EnvironmentDto>>(ApiRoutes.Environments, cancellationToken);

    /// <summary>Android devices on the nodes, and whether each is free.</summary>
    public Task<IReadOnlyList<DeviceDto>> ListDevicesAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<DeviceDto>>(ApiRoutes.Devices, cancellationToken);
}

/// <summary>Named, versioned ways to start a session.</summary>
public sealed class TemplatesClient
{
    private readonly Transport _transport;

    internal TemplatesClient(Transport transport) => _transport = transport;

    /// <summary>The newest version of each template.</summary>
    public Task<IReadOnlyList<TemplateDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<TemplateDto>>(ApiRoutes.Templates, cancellationToken);

    /// <param name="reference"><c>name</c>, or <c>name@version</c> for a fixed version.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public Task<TemplateDto> GetAsync(string reference, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<TemplateDto>($"{ApiRoutes.Templates}/{Uri.EscapeDataString(reference)}", cancellationToken);

    public Task<IReadOnlyList<TemplateDto>> ListVersionsAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<TemplateDto>>($"{ApiRoutes.Templates}/{Uri.EscapeDataString(name)}/versions", cancellationToken);

    /// <summary>Adds the next version. Saving the newest version again changes nothing.</summary>
    public Task<TemplateDto> SaveAsync(string name, SaveTemplateRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<TemplateDto>(HttpMethod.Put, $"{ApiRoutes.Templates}/{Uri.EscapeDataString(name)}", request, cancellationToken);

    public Task DeleteAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.SendAsync(HttpMethod.Delete, $"{ApiRoutes.Templates}/{Uri.EscapeDataString(name)}", null, cancellationToken);
}

public sealed class NodesClient
{
    private readonly Transport _transport;

    internal NodesClient(Transport transport) => _transport = transport;

    public Task<IReadOnlyList<NodeDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<NodeDto>>(ApiRoutes.Nodes, cancellationToken);

    public Task<NodeDto> GetAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.GetAsync<NodeDto>($"{ApiRoutes.Nodes}/{id}", cancellationToken);

    /// <summary>A one-time code with which a new node joins. Treat it like a password.</summary>
    public Task<PairingCodeDto> CreatePairingCodeAsync(CancellationToken cancellationToken = default) =>
        _transport.SendAsync<PairingCodeDto>(HttpMethod.Post, $"{ApiRoutes.Nodes}/pairing-codes", null, cancellationToken);

    /// <summary>Lets running sessions finish and gives the node no new ones.</summary>
    public Task<NodeDto> DrainAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<NodeDto>(HttpMethod.Post, $"{ApiRoutes.Nodes}/{id}/drain", null, cancellationToken);

    /// <summary>Ends draining or maintenance.</summary>
    public Task<NodeDto> ResumeAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<NodeDto>(HttpMethod.Post, $"{ApiRoutes.Nodes}/{id}/undrain", null, cancellationToken);
}

/// <summary>Bookings of nodes and Android devices.</summary>
public sealed class ReservationsClient
{
    private readonly Transport _transport;

    internal ReservationsClient(Transport transport) => _transport = transport;

    public Task<IReadOnlyList<ReservationDto>> ListAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<IReadOnlyList<ReservationDto>>(ApiRoutes.Reservations, cancellationToken);

    public Task<ReservationDto> CreateAsync(CreateReservationRequest request, CancellationToken cancellationToken = default) =>
        _transport.SendAsync<ReservationDto>(HttpMethod.Post, ApiRoutes.Reservations, request, cancellationToken);

    public Task CancelAsync(Guid id, CancellationToken cancellationToken = default) =>
        _transport.SendAsync(HttpMethod.Delete, $"{ApiRoutes.Reservations}/{id}", null, cancellationToken);
}

public sealed class DiagnosticsClient
{
    private readonly Transport _transport;

    internal DiagnosticsClient(Transport transport) => _transport = transport;

    /// <summary>What is in order and what is not, with advice.</summary>
    public Task<DiagnosticsDto> GetAsync(CancellationToken cancellationToken = default) =>
        _transport.GetAsync<DiagnosticsDto>(ApiRoutes.Diagnostics, cancellationToken);
}
