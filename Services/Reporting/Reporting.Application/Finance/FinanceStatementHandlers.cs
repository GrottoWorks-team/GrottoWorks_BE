using System.Text.Json;
using BuildingBlocks.Security;
using Reporting.Application.ReadModels;
using Reporting.Application.Scope;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Reporting.Domain.Scope;

namespace Reporting.Application.Finance;

public sealed record FinanceFigures(
    decimal MoneyIn,
    decimal PurchaseCost,
    decimal SelfPurchaseCost,
    decimal ParishPurchaseCost,
    decimal FundIncome,
    decimal FundExpense,
    IReadOnlyList<FinanceStatementLineDto> Lines);

public sealed record SaveFinanceDraftCommand(Guid SeasonId, string? Note);

public sealed record PublishFinanceStatementCommand(Guid SeasonId);

/// <summary>
/// Builds the current money figures of a season: money donations actually received (read model), actual cost of the
/// approved purchase requests (read model) and — through the Resource internal endpoint — self-purchases and the parish
/// committee's own purchases, which Resource owns.
/// </summary>
public sealed class FinanceFiguresBuilder(
    IWorkAreaScopeStore scopes,
    IReadModelStore readModels,
    IResourceFinanceTotalsClient resourceTotals,
    IFundLedgerStore fundLedger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(IReadOnlyList<FinanceStatementLineDto> lines) => JsonSerializer.Serialize(lines, Json);

    public async Task<(FinanceFigures Figures, bool SourceAvailable)> BuildAsync(
        Guid parishId,
        Guid seasonId,
        CancellationToken cancellationToken = default)
    {
        var areas = await scopes.ListByParishAsync(parishId, seasonId, cancellationToken);
        if (areas.Count == 0)
        {
            throw DomainRuleException.NotFound("SEASON_NOT_FOUND", "The season does not exist or is outside your parish.");
        }

        var season = await scopes.GetSeasonAsync(seasonId, cancellationToken);
        // 05/12/2026: ngân sách của mùa không còn là "dự kiến" — đó là TIỀN ĐƯỢC CẤP cho mùa (parish giữ tiền),
        // nên nó được cộng vào tổng tiền vào của báo cáo chi thu.
        var allocatedBudget = season?.EstimatedBudget ?? 0m;

        var donations = await readModels.ListDonationsAsync(parishId, seasonId, cancellationToken);
        var donationMoney = donations.Where(donation => donation.DonationType == "MONEY").Sum(donation => donation.ReceivedAmount);
        var moneyIn = allocatedBudget + donationMoney;

        // 06/12/2026: "yêu cầu bổ sung vật tư" là YÊU CẦU, không gắn tiền — tiền chỉ phát sinh khi Ban phụ trách
        // mua (parish_purchase_receipt) hoặc khi có người tự mua rồi xin hoàn (self_purchase_receipt). Vì vậy
        // không còn dòng chi theo lần mua gắn yêu cầu; `PurchaseCost` giữ lại = 0 cho tương thích DTO/bản đã chốt.
        const decimal purchaseCost = 0m;

        var totals = await resourceTotals.GetAsync(parishId, seasonId, cancellationToken);
        var selfPurchaseCost = totals.Available ? totals.SelfPurchaseTotal : 0m;
        var parishPurchaseCost = totals.Available ? totals.ParishPurchaseTotal : 0m;

        // P1-5: what the cash book says was really paid in/out of the fund.
        var (fundIncome, fundExpense, _, _) = await fundLedger.SumAsync(parishId, seasonId, cancellationToken);

        var lines = new List<FinanceStatementLineDto>
        {
            // 05/12/2026: tiền được cấp cho mùa đứng đầu bảng quyết toán và đã nằm trong tổng tiền vào ở trên.
            new("allocatedBudget", allocatedBudget, "Tiền được cấp cho mùa"),
            new("moneyDonations", donationMoney, "Tiền quyên góp đã thực nhận"),
            new("selfPurchases", selfPurchaseCost, "Vật tư tự mua có hoá đơn"),
            new("parishPurchases", parishPurchaseCost, "Ban phụ trách mua trực tiếp cho kho tổng"),
            new("fundIncome", fundIncome, "Sổ quỹ: tiền thực thu"),
            new("fundExpense", fundExpense, "Sổ quỹ: tiền thực chi"),
            new("fundBalance", fundIncome - fundExpense, "Sổ quỹ: số dư còn lại")
        };
        return (new FinanceFigures(moneyIn, purchaseCost, selfPurchaseCost, parishPurchaseCost, fundIncome, fundExpense, lines), totals.Available);
    }
}

/// <summary>Common role/parish checks for the statement endpoints.</summary>
internal static class FinanceStatementAccess
{
    private static readonly string[] Readers =
        [GrottoWorksRoles.Parish, GrottoWorksRoles.Leader, GrottoWorksRoles.MaterialOfficer, GrottoWorksRoles.Volunteer];

    public static Guid RequireReader(ICurrentUser currentUser)
    {
        if (!Readers.Contains(currentUser.Role))
        {
            throw DomainRuleException.Forbidden("FINANCE_STATEMENT_DENIED", "Your role cannot read the season finance statement.");
        }

        return RequireParish(currentUser);
    }

    public static Guid RequireParish(ICurrentUser currentUser) =>
        currentUser.ParishId
        ?? throw DomainRuleException.Forbidden("PARISH_SCOPE_REQUIRED", "Your account is not attached to a parish.");

    public static void RequireCommittee(ICurrentUser currentUser)
    {
        if (currentUser.Role != GrottoWorksRoles.Parish)
        {
            throw DomainRuleException.Forbidden("FINANCE_STATEMENT_DENIED", "Only the parish committee can freeze or publish the statement.");
        }
    }

    public static DomainRuleException AlreadyPublished() =>
        new("FINANCE_STATEMENT_PUBLISHED", "The finance statement is published and cannot be changed.", DomainErrorKind.Conflict);

    public static DomainRuleException SourceUnavailable() =>
        new("FINANCE_SOURCE_UNAVAILABLE", "Resource did not return the purchase totals; try again later.", DomainErrorKind.ServiceUnavailable);

    public static DomainRuleException SeasonNotFinished() =>
        new("FINANCE_SEASON_NOT_FINISHED",
            "The money statement can only be published once the season is READY or COMPLETED.",
            DomainErrorKind.Conflict);
}

/// <summary>F-RPT-07 <c>getFinanceStatement</c>: the saved statement, or a live preview when none was saved yet.</summary>
public sealed class GetFinanceStatementQueryHandler(
    FinanceFiguresBuilder builder,
    IFinanceStatementStore store,
    ICurrentUser currentUser)
{
    public async Task<FinanceStatementDto> HandleAsync(Guid seasonId, CancellationToken cancellationToken = default)
    {
        var parishId = FinanceStatementAccess.RequireReader(currentUser);
        var statement = await store.GetAsync(parishId, seasonId, cancellationToken);

        // 07/12/2026: TNV chỉ thấy bản quyết toán ĐÃ CÔNG BỐ (không xem bản nháp / bản xem trước của ban hành giáo).
        if (currentUser.Role == GrottoWorksRoles.Volunteer &&
            (statement is null || statement.Status != FinanceStatementStatus.Published))
        {
            throw new DomainRuleException(
                "FINANCE_STATEMENT_NOT_PUBLISHED",
                "The finance statement has not been published for this season yet.",
                DomainErrorKind.Forbidden);
        }

        if (statement is not null)
        {
            return FinanceStatementProjection.ToDto(statement);
        }

        var (figures, _) = await builder.BuildAsync(parishId, seasonId, cancellationToken);
        return FinanceStatementProjection.Preview(parishId, seasonId, figures);
    }
}

/// <summary>F-RPT-07 <c>saveFinanceStatementDraft</c> (PARISH): freeze the current figures as a draft.</summary>
public sealed class SaveFinanceDraftCommandHandler(
    FinanceFiguresBuilder builder,
    IFinanceStatementStore store,
    ICurrentUser currentUser)
{
    public async Task<FinanceStatementDto> HandleAsync(SaveFinanceDraftCommand command, CancellationToken cancellationToken = default)
    {
        FinanceStatementAccess.RequireCommittee(currentUser);
        var parishId = FinanceStatementAccess.RequireParish(currentUser);
        var (figures, sourceAvailable) = await builder.BuildAsync(parishId, command.SeasonId, cancellationToken);
        if (!sourceAvailable)
        {
            throw FinanceStatementAccess.SourceUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var lines = FinanceFiguresBuilder.Serialize(figures.Lines);
        var statement = await store.GetAsync(parishId, command.SeasonId, cancellationToken);
        if (statement is null)
        {
            statement = SeasonFinanceStatement.Create(
                parishId, command.SeasonId, figures.MoneyIn, figures.PurchaseCost, figures.SelfPurchaseCost,
                figures.ParishPurchaseCost, figures.FundIncome, figures.FundExpense, lines, command.Note,
                currentUser.UserId, now);
            store.Add(statement);
        }
        else
        {
            if (statement.Status == FinanceStatementStatus.Published)
            {
                throw FinanceStatementAccess.AlreadyPublished();
            }

            statement.UpdateDraft(
                figures.MoneyIn, figures.PurchaseCost, figures.SelfPurchaseCost, figures.ParishPurchaseCost,
                figures.FundIncome, figures.FundExpense, lines, command.Note, currentUser.UserId, now);
        }

        await store.SaveChangesAsync(cancellationToken);
        return FinanceStatementProjection.ToDto(statement);
    }
}

/// <summary>F-RPT-07 <c>publishFinanceStatement</c> (PARISH): re-freeze the current figures and publish them.</summary>
public sealed class PublishFinanceStatementCommandHandler(
    FinanceFiguresBuilder builder,
    IFinanceStatementStore store,
    IWorkAreaScopeStore scopes,
    Abstractions.IIntegrationEventPublisher publisher,
    ICurrentUser currentUser)
{
    public async Task<FinanceStatementDto> HandleAsync(
        PublishFinanceStatementCommand command,
        CancellationToken cancellationToken = default)
    {
        FinanceStatementAccess.RequireCommittee(currentUser);
        var parishId = FinanceStatementAccess.RequireParish(currentUser);

        // P1-2 (01/12/2026): the money statement is the end-of-season announcement, so the season must be finished first.
        var season = await scopes.GetSeasonAsync(command.SeasonId, cancellationToken);
        if (season is null || season.Status is not (SeasonStatus.Ready or SeasonStatus.Completed))
        {
            throw FinanceStatementAccess.SeasonNotFinished();
        }
        var (figures, sourceAvailable) = await builder.BuildAsync(parishId, command.SeasonId, cancellationToken);
        if (!sourceAvailable)
        {
            throw FinanceStatementAccess.SourceUnavailable();
        }

        var now = DateTimeOffset.UtcNow;
        var lines = FinanceFiguresBuilder.Serialize(figures.Lines);
        var statement = await store.GetAsync(parishId, command.SeasonId, cancellationToken);
        if (statement is null)
        {
            statement = SeasonFinanceStatement.Create(
                parishId, command.SeasonId, figures.MoneyIn, figures.PurchaseCost, figures.SelfPurchaseCost,
                figures.ParishPurchaseCost, figures.FundIncome, figures.FundExpense, lines, null,
                currentUser.UserId, now);
            store.Add(statement);
        }
        else
        {
            if (statement.Status == FinanceStatementStatus.Published)
            {
                throw FinanceStatementAccess.AlreadyPublished();
            }

            statement.UpdateDraft(
                figures.MoneyIn, figures.PurchaseCost, figures.SelfPurchaseCost, figures.ParishPurchaseCost,
                figures.FundIncome, figures.FundExpense, lines, statement.Note, currentUser.UserId, now);
        }

        statement.Publish(currentUser.UserId, now);
        await store.SaveChangesAsync(cancellationToken);

        // P2-8: trưởng khu / ban vật tư trong giáo xứ nhận tin “quyết toán đã công bố”.
        await publisher.PublishAsync(
            Reporting.Contracts.Events.FinanceStatementPublished.EventType,
            Reporting.Contracts.Events.FinanceStatementPublished.Version,
            new Reporting.Contracts.Events.FinanceStatementPublished(
                statement.SeasonFinanceStatementId, statement.ParishId, statement.SeasonId,
                statement.MoneyIn, statement.PurchaseCost, statement.NetAmount, statement.FundBalance,
                currentUser.UserId, now),
            "season_finance_statement",
            statement.SeasonFinanceStatementId,
            cancellationToken: cancellationToken);

        return FinanceStatementProjection.ToDto(statement);
    }
}

/// <summary>F-RPT-07 <c>getPublishedFinanceStatement</c>: what the parish announced (any role of the parish).</summary>
public sealed class GetPublishedFinanceStatementQueryHandler(
    IFinanceStatementStore store,
    ICurrentUser currentUser)
{
    public async Task<FinanceStatementDto> HandleAsync(Guid seasonId, CancellationToken cancellationToken = default)
    {
        var parishId = FinanceStatementAccess.RequireParish(currentUser);
        var statement = await store.GetAsync(parishId, seasonId, cancellationToken);
        if (statement is null || statement.Status != FinanceStatementStatus.Published)
        {
            throw DomainRuleException.NotFound("FINANCE_STATEMENT_NOT_FOUND", "No published finance statement for this season.");
        }

        return FinanceStatementProjection.ToDto(statement);
    }
}

internal static class FinanceStatementProjection
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static FinanceStatementDto ToDto(SeasonFinanceStatement statement) =>
        new(statement.SeasonFinanceStatementId,
            statement.ParishId,
            statement.SeasonId,
            statement.Status == FinanceStatementStatus.Published ? "PUBLISHED" : "DRAFT",
            false,
            statement.MoneyIn,
            statement.PurchaseCost,
            statement.SelfPurchaseCost,
            statement.ParishPurchaseCost,
            statement.NetAmount,
            statement.FundIncome,
            statement.FundExpense,
            statement.FundBalance,
            Deserialize(statement.LinesJson),
            statement.Note,
            statement.PublishedByUserId,
            statement.PublishedAt,
            statement.Version);

    public static FinanceStatementDto Preview(Guid parishId, Guid seasonId, FinanceFigures figures) =>
        new(null,
            parishId,
            seasonId,
            "DRAFT",
            true,
            figures.MoneyIn,
            figures.PurchaseCost,
            figures.SelfPurchaseCost,
            figures.ParishPurchaseCost,
            figures.MoneyIn - figures.PurchaseCost - figures.SelfPurchaseCost - figures.ParishPurchaseCost,
            figures.FundIncome,
            figures.FundExpense,
            figures.FundIncome - figures.FundExpense,
            figures.Lines,
            null,
            null,
            null,
            0);

    private static IReadOnlyList<FinanceStatementLineDto> Deserialize(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<List<FinanceStatementLineDto>>(json, Json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
