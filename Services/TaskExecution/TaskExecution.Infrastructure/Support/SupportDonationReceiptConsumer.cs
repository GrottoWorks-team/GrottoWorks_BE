using MassTransit;
using Resource.Contracts.Events;
using TaskExecution.Application.Support;

namespace TaskExecution.Infrastructure.Support;

/// <summary>03/12/2026: nhận <c>contribution.receipt.confirmed</c> để cộng quyên góp vào yêu cầu hỗ trợ vật tư.</summary>
public sealed class SupportDonationReceiptConsumer(SupportDonationReceiptIngestion handler) : IConsumer<ResourceIntegrationEvent>
{
    public Task Consume(ConsumeContext<ResourceIntegrationEvent> context) => handler.HandleAsync(context.Message, context.CancellationToken);
}

public sealed class SupportDonationReceiptConsumerDefinition : ConsumerDefinition<SupportDonationReceiptConsumer>
{
    public SupportDonationReceiptConsumerDefinition()
    {
        EndpointName = "task-support-donation-receipts";
        ConcurrentMessageLimit = 4;
    }

    protected override void ConfigureConsumer(IReceiveEndpointConfigurator endpoint,
        IConsumerConfigurator<SupportDonationReceiptConsumer> consumer, IRegistrationContext context) =>
        endpoint.UseMessageRetry(retry =>
        {
            retry.Ignore<FormatException>();
            retry.Intervals(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15));
        });
}
