using BuildingBlocks.Security;
using Reporting.Application.Finance;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Reporting.Domain.ReadModels;
using Reporting.Domain.Scope;

namespace Reporting.UnitTests;

/// <summary>
/// F-RPT-07 "công bố chi thu": the parish freezes the season money figures (donations received, purchase cost,
/// self-purchases, parish purchases) and publishes them; a published statement never changes again.
/// </summary>
public sealed class FinanceStatementTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private static readonly Guid Season = Guid.NewGuid();

    private readonly Guid _committee = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeReadModelStore _readModels = new();
    private readonly FakeFinanceStatementStore _store = new();
    private readonly FakeFundLedgerStore _ledger = new();
    private readonly FakeFinanceTotalsClient _totals = new(selfPurchaseTotal: 150_000m, parishPurchaseTotal: 250_000m);
    private readonly WorkAreaScope _area;

    public FinanceStatementTests()
    {
        _area = _scopes.Seed(Parish, Season);
        _scopes.AddSeason(SeasonScope.Create(Season, SeasonStatus.Completed, 1, DateTimeOffset.UtcNow, 5_000_000m));
        var money = DonationView.Create(Guid.NewGuid(), Guid.NewGuid(), null, Season, Parish, null, "MONEY");
        money.Receive(null, 1_000_000m, 0, 0, DateTimeOffset.UtcNow);
        _readModels.Add(money);

        var material = DonationView.Create(Guid.NewGuid(), Guid.NewGuid(), null, Season, Parish, _area.WorkAreaId, "MATERIAL");
        material.Receive(null, 0, 20, 0, DateTimeOffset.UtcNow);
        _readModels.Add(material);

        var request = PurchaseRequestView.Create(Guid.NewGuid(), _area.WorkAreaId, Season, Parish, Guid.NewGuid());
        request.Delivered(300_000m, "COMPLETED", DateTimeOffset.UtcNow);
        _readModels.Add(request);
    }

    private sealed record Handlers(
        GetFinanceStatementQueryHandler Get,
        SaveFinanceDraftCommandHandler Save,
        PublishFinanceStatementCommandHandler Publish,
        GetPublishedFinanceStatementQueryHandler Public);

    private Handlers For(string role = GrottoWorksRoles.Parish)
    {
        var user = new FakeCurrentUser(_committee, role, Parish);
        var builder = new FinanceFiguresBuilder(_scopes, _readModels, _totals, _ledger);
        return new Handlers(
            new GetFinanceStatementQueryHandler(builder, _store, user),
            new SaveFinanceDraftCommandHandler(builder, _store, user),
            new PublishFinanceStatementCommandHandler(builder, _store, _scopes, new FakeIntegrationEventPublisher(), user),
            new GetPublishedFinanceStatementQueryHandler(_store, user));
    }

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task A_preview_is_built_until_the_committee_freezes_it()
    {
        var preview = await For().Get.HandleAsync(Season);

        preview.IsPreview.Should().BeTrue();
        preview.Id.Should().BeNull();
        preview.Status.Should().Be("DRAFT");
        preview.MoneyIn.Should().Be(6_000_000m);
        // 06/12/2026: yêu cầu bổ sung không gắn tiền nên không còn chi phí theo lần mua.
        preview.PurchaseCost.Should().Be(0m);
        preview.SelfPurchaseCost.Should().Be(150_000m);
        preview.ParishPurchaseCost.Should().Be(250_000m);
        preview.NetAmount.Should().Be(5_600_000m);
        preview.Lines.Should().HaveCount(7);
        preview.Lines.Should().NotContain(line => line.Key == "purchaseRequests");
        preview.Lines.Should().Contain(line => line.Key == "allocatedBudget" && line.Amount == 5_000_000m);
        preview.FundBalance.Should().Be(0m);
    }

    [Fact]
    public async Task Publishing_freezes_the_figures_and_the_public_endpoint_serves_them()
    {
        var published = await For().Publish.HandleAsync(new PublishFinanceStatementCommand(Season));

        published.Status.Should().Be("PUBLISHED");
        published.PublishedAt.Should().NotBeNull();
        published.NetAmount.Should().Be(5_600_000m);

        var publicView = await For(GrottoWorksRoles.MaterialOfficer).Public.HandleAsync(Season);
        publicView.Id.Should().Be(published.Id);
        publicView.MoneyIn.Should().Be(6_000_000m);
    }

    [Fact]
    public async Task The_statement_cannot_be_published_while_the_season_is_still_running()
    {
        var running = new FakeScopeStore();
        running.Seed(Parish, Season);
        running.AddSeason(SeasonScope.Create(Season, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        var user = new FakeCurrentUser(_committee, GrottoWorksRoles.Parish, Parish);
        var handler = new PublishFinanceStatementCommandHandler(
            new FinanceFiguresBuilder(running, _readModels, _totals, _ledger), _store, running,
            new FakeIntegrationEventPublisher(), user);

        (await Fails(() => handler.HandleAsync(new PublishFinanceStatementCommand(Season)))).Code
            .Should().Be("FINANCE_SEASON_NOT_FINISHED");
        _store.Statements.Should().BeEmpty();
    }

    [Fact]
    public async Task A_published_statement_cannot_be_changed()
    {
        await For().Publish.HandleAsync(new PublishFinanceStatementCommand(Season));

        (await Fails(() => For().Save.HandleAsync(new SaveFinanceDraftCommand(Season, "Sửa lại")))).Code
            .Should().Be("FINANCE_STATEMENT_PUBLISHED");
        (await Fails(() => For().Publish.HandleAsync(new PublishFinanceStatementCommand(Season)))).Code
            .Should().Be("FINANCE_STATEMENT_PUBLISHED");
    }

    [Fact]
    public async Task A_draft_can_be_saved_and_regenerated_without_publishing()
    {
        var draft = await For().Save.HandleAsync(new SaveFinanceDraftCommand(Season, "Số tạm tính"));
        draft.Status.Should().Be("DRAFT");
        draft.Note.Should().Be("Số tạm tính");

        _readModels.Add(PurchaseRequestView.Create(Guid.NewGuid(), _area.WorkAreaId, Season, Parish, Guid.NewGuid()));
        var request = _readModels.Requests.Last();
        request.Delivered(100_000m, "COMPLETED", DateTimeOffset.UtcNow);

        var refreshed = await For().Save.HandleAsync(new SaveFinanceDraftCommand(Season, null));
        refreshed.PurchaseCost.Should().Be(0m);
        refreshed.NetAmount.Should().Be(5_600_000m);
    }

    [Fact]
    public async Task Without_resource_totals_the_statement_is_not_frozen()
    {
        _totals.Available = false;

        (await Fails(() => For().Save.HandleAsync(new SaveFinanceDraftCommand(Season, null)))).Code
            .Should().Be("FINANCE_SOURCE_UNAVAILABLE");
        (await Fails(() => For().Publish.HandleAsync(new PublishFinanceStatementCommand(Season)))).Code
            .Should().Be("FINANCE_SOURCE_UNAVAILABLE");
        _store.Statements.Should().BeEmpty();
    }

    [Fact]
    public async Task Nothing_is_public_before_publication()
    {
        await For().Save.HandleAsync(new SaveFinanceDraftCommand(Season, null));

        (await Fails(() => For(GrottoWorksRoles.Leader).Public.HandleAsync(Season))).Code
            .Should().Be("FINANCE_STATEMENT_NOT_FOUND");
    }

    [Fact]
    public async Task Only_the_parish_committee_can_publish()
    {
        (await Fails(() => For(GrottoWorksRoles.MaterialOfficer).Publish.HandleAsync(new PublishFinanceStatementCommand(Season)))).Code
            .Should().Be("FINANCE_STATEMENT_DENIED");
        _store.Statements.Should().BeEmpty();
    }
}
