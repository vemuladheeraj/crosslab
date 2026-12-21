using CrossLab.Contracts.Extensions;

namespace CrossLab.Application.Abstractions;

/// <summary>Takes events for delivery to extensions. Never blocks and never fails the work that caused them.</summary>
public interface IIntegrationEventSink
{
    bool HasReceivers { get; }

    void Publish(IntegrationEventDto integrationEvent);
}
