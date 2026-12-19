using Microsoft.EntityFrameworkCore;
using Reporting.Application.Finance;
using Reporting.Domain.Finance;
using Reporting.Infrastructure.Data;

namespace Reporting.Infrastructure.Finance;

public sealed class FinanceStatementStore(ReportingDbContext dbContext) : IFinanceStatementStore
{
    public Task<SeasonFinanceStatement?> GetAsync(Guid parishId, Guid seasonId, CancellationToken cancellationToken = default) =>
        dbContext.SeasonFinanceStatements
            .SingleOrDefaultAsync(statement => statement.ParishId == parishId && statement.SeasonId == seasonId, cancellationToken);

    public void Add(SeasonFinanceStatement statement) => dbContext.SeasonFinanceStatements.Add(statement);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
