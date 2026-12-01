using Reporting.Application.Finance;

namespace Reporting.Infrastructure.Resource;

/// <summary>Used when <c>ResourceClient:BaseAddress</c> is not configured: the statement says the source is unavailable.</summary>
public sealed class UnavailableFinanceTotalsClient : IResourceFinanceTotalsClient
{
    public Task<ResourceFinanceTotals> GetAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ResourceFinanceTotals(false, 0, 0));
}
