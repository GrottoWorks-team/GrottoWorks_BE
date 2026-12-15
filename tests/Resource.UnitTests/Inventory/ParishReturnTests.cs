using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Application.Shortages;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;

namespace Resource.UnitTests.Inventory;

/// <summary>
/// F-RES-23: thu hồi vật tư chưa dùng từ khu về kho tổng cuối mùa. MO gửi (stock rời sổ khu), ban hành giáo xác nhận
/// (chỉ số dùng được vào sổ kho tổng), huỷ trước khi nhận thì trả hàng về khu.
/// </summary>
public sealed class ParishReturnTests
{
    private static readonly Guid Parish = Guid.NewGuid();

    private readonly Guid _officer = Guid.NewGuid();
    private readonly Guid _parishUser = Guid.NewGuid();
    private readonly Guid _seasonId = Guid.NewGuid();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeCatalogStore _catalog = new();
    private readonly FakeRequirementStore _requirements = new();
    private readonly FakeInventoryStore _inventory;
    private readonly FakeParishInventoryStore _parishInventory = new();
    private readonly FakeParishReturnStore _returns = new();
    private readonly FakeStockLock _areaLock = new();
    private readonly FakeParishStockLock _parishLock = new();
    private readonly FakeIntegrationEventPublisher _events = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly WorkAreaScope _area;
    private readonly Domain.Catalog.Material _cable;

    public ParishReturnTests()
    {
        _inventory = new FakeInventoryStore(_requirements);
        _cable = _catalog.SeedMaterial(_catalog.SeedCategory(), "CABLE", "Dây điện", "m");
        _scopes.AddSeason(SeasonScope.Create(_seasonId, Parish, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
        _area = _scopes.Seed(Parish, _officer, _seasonId);
        _requirements.Add(MaterialRequirement.Create(_area.WorkAreaId, _cable.MaterialId, 10, 0, null, DateTimeOffset.UtcNow));
        _inventory.Append(MaterialTransaction.Post(
            _area.WorkAreaId, _cable.MaterialId, TransactionType.OpeningStock, 10, DateTimeOffset.UtcNow, null, null));
    }

    private sealed record Handlers(
        CreateParishReturnCommandHandler Create,
        ConfirmParishReturnCommandHandler Confirm,
        CancelParishReturnCommandHandler Cancel);

    private Handlers For(Guid userId, string role)
    {
        var user = new FakeCurrentUser(userId, role, Parish);
        var areaAccess = new WorkAreaAccess(_scopes, user);
        var parishAccess = new ParishWarehouseAccess(_scopes, user);
        var reader = new InventoryReader(_inventory, _catalog);
        var shortages = new ShortageTracker(reader, _events);
        return new Handlers(
            new CreateParishReturnCommandHandler(
                new ParishReturnAccess(areaAccess, user), _inventory, _areaLock, reader, shortages, _catalog, _returns, user, _unitOfWork),
            new ConfirmParishReturnCommandHandler(
                parishAccess, _parishInventory, _parishLock, _scopes, _catalog, _returns, _events, user),
            new CancelParishReturnCommandHandler(
                new ParishReturnAccess(areaAccess, user), parishAccess, _inventory, _areaLock, shortages, _scopes, _catalog, _returns, _events, user));
    }

    private CreateParishReturnCommand Send(decimal quantity = 4) =>
        new(_seasonId, _area.WorkAreaId, [new ParishReturnLineInput(_cable.MaterialId, quantity)], "Trả vật tư cuối mùa");

    private static async Task<DomainRuleException> Fails(Func<Task> act) =>
        (await act.Should().ThrowAsync<DomainRuleException>()).Which;

    private void AssignCommunityToArea()
    {
        _area.Apply(new WorkAreaSnapshot(_area.WorkAreaId, _seasonId, Parish, _area.Name,
            WorkAreaStatus.InProgress, SeasonStatus.Active, Guid.NewGuid(), null, _officer, 2), DateTimeOffset.UtcNow);
    }

    [Theory]
    [InlineData(GrottoWorksRoles.MaterialOfficer)]
    [InlineData(GrottoWorksRoles.Parish)]
    public async Task Parish_return_rejects_a_community_source_before_stock_changes(string role)
    {
        AssignCommunityToArea();
        var userId = role == GrottoWorksRoles.MaterialOfficer ? _officer : _parishUser;
        var exception = await Fails(() => For(userId, role).Create.HandleAsync(Send()));
        exception.Code.Should().Be("PARISH_WAREHOUSE_AREA_REQUIRED");
        _returns.Returns.Should().BeEmpty();
        _inventory.Ledger.Should().ContainSingle();
        _parishInventory.Ledger.Should().BeEmpty();
        _areaLock.Acquired.Should().Be(0);
        _events.Events.Should().BeEmpty();
    }

    [Fact]
    public async Task Officer_sends_stock_back_and_it_leaves_the_area_ledger()
    {
        var dto = await For(_officer, GrottoWorksRoles.MaterialOfficer).Create.HandleAsync(Send());

        dto.Status.Should().Be(ParishReturnStatus.InTransit);
        dto.SourceWorkAreaName.Should().Be(_area.Name);
        dto.Items.Should().ContainSingle().Which.ReturnedQuantity.Should().Be(4);

        _inventory.Ledger.Should().HaveCount(2);
        _inventory.Ledger[1].Type.Should().Be(TransactionType.TransferOut);
        _inventory.Ledger[1].Quantity.Should().Be(-4);
        _inventory.Ledger[1].ReferenceType.Should().Be(TransactionReferenceType.ParishReturnItem);
        _areaLock.Acquired.Should().Be(1);
        _parishInventory.Ledger.Should().BeEmpty();
        // 05/12/2026: trả vật tư về kho tổng KHÔNG được báo thiếu — nhu cầu cũng giảm theo phần đã trả.
        _events.Events.Should().NotContain(e => e.EventType == "material.shortage.changed");
    }

    /// <summary>
    /// 05/12/2026: câu hỏi nghiệp vụ — nếu KHÔNG trừ nhu cầu khi cấp phát, thì trả vật tư cuối mùa sẽ làm khu
    /// "báo thiếu". Đảm bảo trả 4/10 thì "cần" và "có" cùng giảm còn 6 và shortage vẫn 0.
    /// </summary>
    [Fact]
    public async Task Returning_stock_does_not_create_a_shortage()
    {
        var reader = new InventoryReader(_inventory, _catalog);
        (await reader.ReadAsync([_area], _cable.MaterialId)).Single().Shortage.Should().Be(0);

        await For(_officer, GrottoWorksRoles.MaterialOfficer).Create.HandleAsync(Send(4));

        var after = (await reader.ReadAsync([_area], _cable.MaterialId)).Single();
        after.Required.Should().Be(6);
        after.ConfirmedAvailable.Should().Be(6);
        after.Shortage.Should().Be(0);
    }

    [Fact]
    public async Task Parish_confirms_what_arrived_and_only_usable_enters_the_warehouse()
    {
        var officer = For(_officer, GrottoWorksRoles.MaterialOfficer);
        var created = await officer.Create.HandleAsync(Send());

        var parish = For(_parishUser, GrottoWorksRoles.Parish);
        var confirmed = await parish.Confirm.HandleAsync(new ConfirmParishReturnCommand(
            created.Id, created.Version, [new ParishReturnReceiptLineInput(created.Items[0].Id, 3, 1)], null));

        confirmed.Status.Should().Be(ParishReturnStatus.Received);
        confirmed.Items[0].ReceivedUsableQuantity.Should().Be(3);
        _parishInventory.Ledger.Should().ContainSingle();
        _parishInventory.Ledger[0].Type.Should().Be(TransactionType.DistributionReturn);
        _parishInventory.Ledger[0].Quantity.Should().Be(3);
        _parishLock.Acquired.Should().Be(1);
        _events.Events.Should().Contain(e => e.EventType == "parish.material.stock.changed");
    }

    [Fact]
    public async Task Receiving_more_than_was_sent_is_rejected()
    {
        var officer = For(_officer, GrottoWorksRoles.MaterialOfficer);
        var created = await officer.Create.HandleAsync(Send(quantity: 2));

        var parish = For(_parishUser, GrottoWorksRoles.Parish);
        (await Fails(() => parish.Confirm.HandleAsync(new ConfirmParishReturnCommand(
                created.Id, null, [new ParishReturnReceiptLineInput(created.Items[0].Id, 2, 1)], null)))).Code
            .Should().Be("PARISH_RETURN_RECEIPT_EXCEEDS_SENT");
    }

    [Fact]
    public async Task Cancelling_restores_the_area_stock()
    {
        var officer = For(_officer, GrottoWorksRoles.MaterialOfficer);
        var created = await officer.Create.HandleAsync(Send(quantity: 3));

        (await Fails(() => officer.Cancel.HandleAsync(new CancelParishReturnCommand(created.Id, null, "  ")))).Code
            .Should().Be("PARISH_RETURN_CANCEL_REASON_REQUIRED");

        var cancelled = await officer.Cancel.HandleAsync(new CancelParishReturnCommand(created.Id, null, "Khu cần dùng lại"));
        cancelled.Status.Should().Be(ParishReturnStatus.Cancelled);

        _inventory.Ledger.Should().HaveCount(3);
        _inventory.Ledger[2].Type.Should().Be(TransactionType.TransferIn);
        _inventory.Ledger[2].Quantity.Should().Be(3);
        _parishInventory.Ledger.Should().BeEmpty();
    }

    [Fact]
    public async Task Cannot_send_more_than_the_unallocated_stock()
    {
        var officer = For(_officer, GrottoWorksRoles.MaterialOfficer);
        (await Fails(() => officer.Create.HandleAsync(Send(quantity: 11)))).Code
            .Should().Be("MATERIAL_INSUFFICIENT_AVAILABLE");
        _returns.Returns.Should().BeEmpty();
    }
}
