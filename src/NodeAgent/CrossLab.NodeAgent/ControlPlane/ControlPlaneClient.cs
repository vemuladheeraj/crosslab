using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CrossLab.Contracts;
using CrossLab.Contracts.Nodes;
using CrossLab.Contracts.Sessions;

namespace CrossLab.NodeAgent.ControlPlane;

public enum HeartbeatStatus
{
    Accepted,

    /// <summary>The control plane no longer recognises this node or its secret; the agent must re-register.</summary>
    Rejected,
}

/// <summary>Typed HTTP client for the control plane API.</summary>
public sealed class ControlPlaneClient(HttpClient http)
{
    public async Task<RegisterNodeResponse> RegisterAsync(RegisterNodeRequest request, string registrationToken, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.RegisterNode)
        {
            Content = JsonContent.Create(request),
        };
        message.Headers.Add(CrossLabHeaders.RegistrationToken, registrationToken);

        using var response = await http.SendAsync(message, ct).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            throw new InvalidOperationException("The control plane rejected the registration token. Check Agent:RegistrationToken.");
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RegisterNodeResponse>(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Empty registration response from control plane.");
    }

    public async Task<(HeartbeatStatus Status, NodeHeartbeatResponse? Response)> HeartbeatAsync(
        Guid nodeId, string nodeSecret, NodeHeartbeatRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeHeartbeat(nodeId))
        {
            Content = JsonContent.Create(request),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", nodeSecret);

        using var response = await http.SendAsync(message, ct).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
        {
            return (HeartbeatStatus.Rejected, null);
        }

        response.EnsureSuccessStatusCode();
        return (HeartbeatStatus.Accepted, await response.Content.ReadFromJsonAsync<NodeHeartbeatResponse>(ct).ConfigureAwait(false));
    }

    public async Task<NodeSyncResponse> SyncSessionsAsync(Guid nodeId, string nodeSecret, NodeSyncRequest request, CancellationToken ct)
    {
        using var message = new HttpRequestMessage(HttpMethod.Post, ApiRoutes.NodeSessionSync(nodeId))
        {
            Content = JsonContent.Create(request),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", nodeSecret);

        using var response = await http.SendAsync(message, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<NodeSyncResponse>(ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("Empty sync response from control plane.");
    }

    public async Task UploadArtifactAsync(
        Guid nodeId, string nodeSecret, Guid sessionId, string kind, byte[] content, string fileName, CancellationToken ct)
    {
        var route = $"{ApiRoutes.NodeSessionArtifacts(nodeId, sessionId)}?kind={Uri.EscapeDataString(kind)}&fileName={Uri.EscapeDataString(fileName)}";
        using var message = new HttpRequestMessage(HttpMethod.Post, route)
        {
            Content = new ByteArrayContent(content),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", nodeSecret);
        message.Headers.Add(CrossLabHeaders.ArtifactKind, kind);

        using var response = await http.SendAsync(message, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }
}
