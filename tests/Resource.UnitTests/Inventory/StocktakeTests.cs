using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

/// <summary>
/// F-RES-22 (decision 22/11): kiểm kê cuối mùa. Opening a count freezes the ledger balance, approval is done by a
/// second person and only an approved count posts the variance (surplus or lost) to the ledger.
/// </summary>
public sealed class StocktakeTests
{
    [Fact]
    public async Task Empty_parish_warehouse_can_save_and_finalize_without_posting_inventory()
    {
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, "Empty warehouse verified"));
        opened.Items.Should().BeEmpty();
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(opened.Id, null, []));
        var finalized = await counter.Finalize.HandleAsync(new FinalizeStocktakeCommand(opened.Id, null));
        finalized.Status.Should().Be(StocktakeStatus.Approved);
        finalized.ApprovedBy.Should().Be(_parishUser);
        _parishInventory.Ledger.Should().BeEmpty();
    }

    private static readonly Guid Parish = Guid.NewGuid();

    private readonly Guid _parishUser = Guid.NewGuid();
    private readonly Guid _approver = Guid.NewGuid();
    private readonly Guid _seasonId = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakeParishInventoryStore _parishInventory = new();
    private readonly FakeStocktakeStore _stocktakes = new();
    private readonly FakeStockLock _areaLock = new();
    private readonly FakeParishStockLock _parishLock = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly Domain.Catalog.Material _cable;

    public StocktakeTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _scopes.AddSeason(SeasonScope.Create(_seasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _cable = _catalog.SeedMaterial(_catalog.SeedCategory(), "CABLE", "Dây điện", "m");
    }

    private sealed record Handlers(
        OpenStocktakeCommandHandler Open,
        UpdateStocktakeCountsCommandHandler Update,
        AddStocktakeItemCommandHandler Add,
        SubmitStocktakeCommandHandler Submit,
        ApproveStocktakeCommandHandler Approve,
        FinalizeStocktakeCommandHandler Finalize,
        RejectStocktakeCommandHandler Reject,
        GetStocktakeQueryHandler Get);

    private Handlers For(Guid userId, string role = GrottoWorksRoles.Parish, Guid? parishId = null)
    {
        var user = new FakeCurrentUser(userId, role, parishId ?? Parish);
        var areaAccess = new WorkAreaAccess(_scopes, user);
        var parishAccess = new ParishWarehouseAccess(_scopes, user);
        var access = new StocktakeAccess(areaAccess, user);
        var context = new StocktakeContext(_stocktakes, parishAccess);
        var reader = new InventoryReader(_inventory, _catalog);
        var shortages = new ShortageTracker(reader, _events);
        var poster = new StocktakeLedgerPoster(_inventory, _parishInventory, _areaLock, _parishLock, reader, shortages,
            _catalog, _events, user);
        return new Handlers(
            new OpenStocktakeCommandHandler(access, parishAccess, _inventory, _parishInventory, _stocktakes, _catalog, user, _unitOfWork),
            new UpdateStocktakeCountsCommandHandler(context, _stocktakes, _catalog, _unitOfWork),
            new AddStocktakeItemCommandHandler(context, _stocktakes, _catalog, _unitOfWork),
            new SubmitStocktakeCommandHandler(context, _stocktakes, _catalog, _unitOfWork),
            new ApproveStocktakeCommandHandler(context, poster, _stocktakes, user, _unitOfWork),
            new FinalizeStocktakeCommandHandler(context, poster, _stocktakes, user, _unitOfWork),
            new RejectStocktakeCommandHandler(context, _stocktakes, _catalog, _events, user, _unitOfWork),
            new GetStocktakeQueryHandler(_scopes, _stocktakes, _catalog, user));
    }

    private void SeedParishStock(decimal quantity) =>
        _parishInventory.Append(ParishMaterialTransaction.Post(
            Parish, _seasonId, _cable.MaterialId, TransactionType.OpeningStock, quantity, DateTimeOffset.UtcNow, null, "Tồn đầu mùa"));

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    [Fact]
    public async Task Parish_warehouse_count_snapshots_stock_and_approval_posts_the_variance()
    {
        SeedParishStock(20);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, "Kiểm kê cuối mùa"));

        opened.Status.Should().Be(StocktakeStatus.Draft);
        opened.Location.Should().Be(StocktakeLocation.ParishWarehouse);
        opened.Items.Should().ContainSingle().Which.SystemQuantity.Should().Be(20);
        opened.Items[0].MaterialCode.Should().Be("CABLE");

        var counted = await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, opened.Version, [new StocktakeCountInput(opened.Items[0].Id, 18, 1, 1, "1m hỏng, 1m mất")]));
        counted.Items[0].Variance.Should().Be(-2);
        counted.Items[0].VarianceReason.Should().Be("1m hỏng, 1m mất");

        var submitted = await counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null));
        submitted.Status.Should().Be(StocktakeStatus.Submitted);

        var approved = await For(_approver).Approve.HandleAsync(new ApproveStocktakeCommand(opened.Id, null));
        approved.Status.Should().Be(StocktakeStatus.Approved);
        approved.ApprovedBy.Should().Be(_approver);

        _parishInventory.Ledger.Should().HaveCount(2);
        var correction = _parishInventory.Ledger[1];
        correction.Type.Should().Be(TransactionType.AdjustmentLost);
        correction.Quantity.Should().Be(-2);
        correction.ReferenceType.Should().Be(TransactionReferenceType.StocktakeItem);
        correction.ReferenceId.Should().Be(opened.Items[0].Id);
        _parishLock.Acquired.Should().Be(1);
        _events.Events.Should().ContainSingle(e => e.EventType == "parish.material.stock.changed");
    }

    [Fact]
    public async Task A_counted_surplus_is_posted_as_an_inflow()
    {
        SeedParishStock(10);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 12, 0, 0, "Đếm lại thừa 2m")]));
        await counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null));
        await For(_approver).Approve.HandleAsync(new ApproveStocktakeCommand(opened.Id, null));

        var correction = _parishInventory.Ledger[1];
        correction.Type.Should().Be(TransactionType.AdjustmentSurplus);
        correction.Quantity.Should().Be(2);
    }

    /// <summary>
    /// 07/12/2026: kho tổng không còn bước "duyệt" — ban hành giáo lưu nháp nhiều lần, sau đó bấm "lưu thật"
    /// (finalize) để khoá số và ghi điều chỉnh sổ kho, không cần người duyệt thứ hai.
    /// </summary>
    [Fact]
    public async Task Parish_warehouse_draft_can_be_saved_then_finalized_without_a_second_approver()
    {
        SeedParishStock(20);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));

        var saved = await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 18, 1, 1, "1m hỏng, 1m mất")]));
        saved.Status.Should().Be(StocktakeStatus.Draft);
        saved.Items[0].Variance.Should().Be(-2);

        var finalized = await counter.Finalize.HandleAsync(new FinalizeStocktakeCommand(opened.Id, null));

        finalized.Status.Should().Be(StocktakeStatus.Approved);
        finalized.ApprovedBy.Should().Be(_parishUser);
        var correction = _parishInventory.Ledger[1];
        correction.Type.Should().Be(TransactionType.AdjustmentLost);
        correction.Quantity.Should().Be(-2);
        _events.Events.Should().ContainSingle(e => e.EventType == "parish.material.stock.changed");
    }

    [Fact]
    public async Task Finalizing_with_an_unexplained_variance_is_rejected()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 4, 0, 0, null)]));

        (await Fails(() => counter.Finalize.HandleAsync(new FinalizeStocktakeCommand(opened.Id, null)))).Code
            .Should().Be("STOCKTAKE_VARIANCE_REASON_REQUIRED");
        _parishInventory.Ledger.Should().HaveCount(1);
    }

    [Fact]
    public async Task A_variance_needs_a_reason_before_submitting()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 4, 0, 0, null)]));

        (await Fails(() => counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null)))).Code
            .Should().Be("STOCKTAKE_VARIANCE_REASON_REQUIRED");
    }

    [Fact]
    public async Task The_counter_can_only_approve_their_own_count_with_a_recorded_reason()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 5, 0, 0, null)]));
        await counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null));

        (await Fails(() => counter.Approve.HandleAsync(new ApproveStocktakeCommand(opened.Id, null)))).Code
            .Should().Be("STOCKTAKE_SELF_APPROVAL_REASON_REQUIRED");

        var approved = await counter.Approve.HandleAsync(new ApproveStocktakeCommand(
            opened.Id, null, "Giáo xứ chỉ có một tài khoản ban hành giáo"));
        approved.Status.Should().Be(StocktakeStatus.Approved);
        approved.SelfApprovalReason.Should().Be("Giáo xứ chỉ có một tài khoản ban hành giáo");
    }

    [Fact]
    public async Task Only_one_open_count_per_location_and_season()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));

        (await Fails(() => counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null)))).Code
            .Should().Be("STOCKTAKE_ALREADY_OPEN");
    }

    [Fact]
    public async Task Work_area_counts_are_not_supported_because_only_the_parish_warehouse_is_counted()
    {
        // 03/12/2026: khu vực cuối mùa chỉ trả vật tư dư; kiểm kê chỉ ở kho tổng giáo xứ.
        var area = _scopes.Seed(Parish, _parishUser, _seasonId);
        var counter = For(_parishUser);
        (await Fails(() => counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, area.WorkAreaId, "Kiểm kê khu"))))
            .Code.Should().Be("STOCKTAKE_LOCATION_UNSUPPORTED");
        (await Fails(() => For(_parishUser, GrottoWorksRoles.MaterialOfficer)
                .Open.HandleAsync(new OpenStocktakeCommand(_seasonId, area.WorkAreaId, null))))
            .Code.Should().Be("STOCKTAKE_LOCATION_UNSUPPORTED");
    }

    [Fact]
    public async Task A_rejection_needs_a_reason_and_posts_nothing()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, null, [new StocktakeCountInput(opened.Items[0].Id, 5, 0, 0, null)]));
        await counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null));

        var approver = For(_approver);
        (await Fails(() => approver.Reject.HandleAsync(new RejectStocktakeCommand(opened.Id, null, "  ")))).Code
            .Should().Be("STOCKTAKE_REJECTION_REASON_REQUIRED");

        var rejected = await approver.Reject.HandleAsync(new RejectStocktakeCommand(opened.Id, null, "Đếm lại"));
        rejected.Status.Should().Be(StocktakeStatus.Rejected);
        _parishInventory.Ledger.Should().ContainSingle();
    }

    [Fact]
    public async Task Stock_that_is_not_in_the_ledger_can_be_added_to_the_count()
    {
        // P2-4: hàng có thực nhưng hệ thống = 0 phải kiểm kê được (đúng ca “kê khống”).
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        var extra = _catalog.SeedMaterial(_catalog.SeedCategory(), "STAR", "Ngôi sao", "cái");

        var added = await counter.Add.HandleAsync(new AddStocktakeItemCommand(opened.Id, opened.Version, extra.MaterialId));

        added.Items.Should().HaveCount(2);
        var line = added.Items.Single(item => item.MaterialId == extra.MaterialId);
        line.SystemQuantity.Should().Be(0);

        (await Fails(() => counter.Add.HandleAsync(new AddStocktakeItemCommand(opened.Id, added.Version, extra.MaterialId))))
            .Code.Should().Be("STOCKTAKE_DUPLICATE_MATERIAL");

        // Đếm đủ 2 dòng rồi duyệt → dòng ngoài sổ vào kho như ADJUSTMENT_SURPLUS.
        await counter.Update.HandleAsync(new UpdateStocktakeCountsCommand(
            opened.Id, added.Version,
            [
                new StocktakeCountInput(added.Items[0].Id, 5, 0, 0, null),
                new StocktakeCountInput(line.Id, 3, 0, 0, "Hàng được tặng chưa vào sổ")
            ]));
        await counter.Submit.HandleAsync(new SubmitStocktakeCommand(opened.Id, null));
        await For(_approver).Approve.HandleAsync(new ApproveStocktakeCommand(opened.Id, null));

        _parishInventory.Ledger.Should().ContainSingle(row =>
            row.MaterialId == extra.MaterialId && row.Type == TransactionType.AdjustmentSurplus && row.Quantity == 3);
    }

    [Fact]
    public async Task An_inactive_material_cannot_be_added()
    {
        SeedParishStock(5);
        var counter = For(_parishUser);
        var opened = await counter.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null));
        var retired = _catalog.SeedMaterial(_catalog.SeedCategory(), "OLD", "Đèn cũ", "bộ");
        retired.Update(null, null, null, Domain.Catalog.CatalogStatus.Inactive, isReferenced: true);

        (await Fails(() => counter.Add.HandleAsync(new AddStocktakeItemCommand(opened.Id, opened.Version, retired.MaterialId))))
            .Code.Should().Be("MATERIAL_INACTIVE");
    }

    [Fact]
    public async Task Material_officer_cannot_open_a_stocktake()
    {
        // 03/12/2026: MO/khu vực chỉ lập phiếu trả vật tư dư — kho tổng do ban hành giáo kiểm kê.
        var officer = For(_parishUser, GrottoWorksRoles.MaterialOfficer);
        (await Fails(() => officer.Open.HandleAsync(new OpenStocktakeCommand(_seasonId, null, null))))
            .Code.Should().Be("PARISH_SCOPE_REQUIRED");
    }
}
