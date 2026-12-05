using System.Text.Json;
using Reporting.Application.Ingestion;
using Reporting.Application.Recognition;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Resource.Contracts.Events;

namespace Reporting.UnitTests;

/// <summary>
/// 02/12/2026: PARISH duyệt chi phiếu hoàn tiền vật tư (trưởng nhóm nhiệm vụ) → đúng một bút toán Chi/Purchase trong
/// sổ quỹ; redelivery cùng event không ghi trùng (inbox).
/// </summary>
public sealed class ReimbursementFundTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly Guid _parishId = Guid.NewGuid();
    private readonly Guid _seasonId = Guid.NewGuid();
    private readonly Guid _payee = Guid.NewGuid();
    private readonly Guid _approver = Guid.NewGuid();
    private readonly FakeFundLedgerStore _ledger = new();
    private readonly FakeReadModelStore _readModels = new();
    private readonly FakeContributionStore _store = new();
    private readonly FakeRecognitionCatalogStore _catalog = new();

    private IntegrationEventHandler Handler =>
        new(_store, new ContributionRecorder(_store, _catalog, new FakeIntegrationEventPublisher()),
            new Reporting.Application.ReadModels.ReadModelProjector(_readModels), _readModels, _ledger);

    private SelfPurchaseApproved Approved() =>
        new(Guid.NewGuid(), _parishId, _seasonId, Guid.NewGuid(), Guid.NewGuid(), _payee, "Trần Văn A", 250_000m, "VND",
            "SP-ABC12345", "Hoàn tiền vật tư cho Trần Văn A", _approver, DateTimeOffset.UtcNow);

    /// <summary>05/12/2026: ban phụ trách mua vật tư cho kho tổng — tiền parish đã chi, cũng phải vào sổ quỹ.</summary>
    private ParishPurchaseRecorded ParishPurchase() =>
        new(Guid.NewGuid(), _parishId, _seasonId, "Ban hành giáo", "Điện Quang", 1_500_000m, "VND",
            DateOnly.FromDateTime(DateTime.UtcNow), "PP-ABC12345", "Parish mua vật tư cho kho tổng (2 dòng)", _approver,
            DateTimeOffset.UtcNow);

    private IncomingEvent Event(SelfPurchaseApproved message, Guid? eventId = null) =>
        new(eventId ?? Guid.NewGuid(), SelfPurchaseApproved.EventType, 1, message.ApprovedAt,
            JsonSerializer.SerializeToElement(message, Json), _parishId, _seasonId);

    [Fact]
    public async Task Approved_reimbursement_becomes_one_expense_of_the_season_fund()
    {
        var result = await Handler.HandleAsync(Event(Approved()));

        result.Outcome.Should().Be(IngestionOutcome.Applied);
        var row = _ledger.Rows.Should().ContainSingle().Subject;
        row.Kind.Should().Be(FundTransactionKind.Expense);
        row.Category.Should().Be(FundTransactionCategory.Purchase);
        row.Amount.Should().Be(250_000m);
        row.PaidByUserId.Should().Be(_payee);
        row.CreatedByUserId.Should().Be(_approver);
        row.ReceiptReference.Should().Be("SP-ABC12345");
        row.ParishId.Should().Be(_parishId);
        row.SeasonId.Should().Be(_seasonId);
    }

    [Fact]
    public async Task The_same_approval_event_is_never_booked_twice()
    {
        var message = Approved();
        var eventId = Guid.NewGuid();

        await Handler.HandleAsync(Event(message, eventId));
        var replay = await Handler.HandleAsync(Event(message, eventId));

        replay.Outcome.Should().Be(IngestionOutcome.Duplicate);
        _ledger.Rows.Should().ContainSingle();
    }

    [Fact]
    public async Task An_event_without_a_payee_is_rejected_instead_of_booking_an_anonymous_expense()
    {
        var broken = Approved() with { PaidByUserId = Guid.Empty };

        var act = () => Handler.HandleAsync(Event(broken));

        (await act.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("EVENT_PAYLOAD_INVALID");
        _ledger.Rows.Should().BeEmpty();
    }

    /// <summary>05/12/2026: parish mua vật tư cho kho tổng → một bút toán Chi/Mua; redelivery không ghi trùng.</summary>
    [Fact]
    public async Task Parish_purchase_becomes_one_expense_of_the_season_fund()
    {
        var message = ParishPurchase();
        var incoming = new IncomingEvent(Guid.NewGuid(), ParishPurchaseRecorded.EventType, 1, message.RecordedAt,
            JsonSerializer.SerializeToElement(message, Json), _parishId, _seasonId);

        await Handler.HandleAsync(incoming);
        var replay = await Handler.HandleAsync(incoming);

        replay.Outcome.Should().Be(IngestionOutcome.Duplicate);
        var row = _ledger.Rows.Should().ContainSingle().Subject;
        row.Kind.Should().Be(FundTransactionKind.Expense);
        row.Category.Should().Be(FundTransactionCategory.Purchase);
        row.Amount.Should().Be(1_500_000m);
        row.ReceiptReference.Should().Be("PP-ABC12345");
        row.ParishId.Should().Be(_parishId);
        row.SeasonId.Should().Be(_seasonId);
    }
}
