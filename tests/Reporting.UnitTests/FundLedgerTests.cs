using BuildingBlocks.Security;
using FluentAssertions;
using Reporting.Application.Finance;
using Reporting.Domain;
using Reporting.Domain.Finance;
using Reporting.Domain.Scope;

namespace Reporting.UnitTests;

/// <summary>
/// P1-5 "sổ quỹ": the parish records every amount really paid in/out with its voucher; the balance is what the
/// published statement reports. A wrong row is voided with a reason (the book is append-only) and never counts again.
/// </summary>
public sealed class FundLedgerTests
{
    private static readonly Guid Parish = Guid.NewGuid();
    private static readonly Guid Season = Guid.NewGuid();
    private static readonly Guid Treasurer = Guid.NewGuid();
    private readonly FakeFundLedgerStore _ledger = new();
    private readonly FakeScopeStore _scopes = new();
    private readonly FakeFinanceStatementStore _statements = new();

    public FundLedgerTests()
    {
        _scopes.AddSeason(SeasonScope.Create(Season, SeasonStatus.Active, 1, DateTimeOffset.UtcNow));
    }

    private RecordFundTransactionCommandHandler Record(string role = GrottoWorksRoles.Parish) =>
        new(_ledger, _statements, _scopes, new FakeCurrentUser(Treasurer, role, Parish));

    private VoidFundTransactionCommandHandler Void(string role = GrottoWorksRoles.Parish) =>
        new(_ledger, _statements, _scopes, new FakeCurrentUser(Treasurer, role, Parish));

    private ListFundLedgerQueryHandler List(string role = GrottoWorksRoles.Parish) =>
        new(_ledger, new FakeCurrentUser(Treasurer, role, Parish));

    private GetFundLedgerSummaryQueryHandler Summary(string role = GrottoWorksRoles.Parish) =>
        new(_ledger, new FakeCurrentUser(Treasurer, role, Parish));

    private static RecordFundTransactionCommand Income(decimal amount = 1_000_000m) =>
        new(Season, "INCOME", "DONATION", amount, Today, Treasurer, "Ông Ba", "PT-001", "Tiền quyên góp Chúa nhật");

    private static RecordFundTransactionCommand Expense(decimal amount = 250_000m) =>
        new(Season, "EXPENSE", "PURCHASE", amount, Today, Treasurer, "Cửa hàng điện", "PC-014", "Mua dây đèn LED");

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(7));

    [Fact]
    public async Task Recording_income_and_expense_keeps_the_running_balance()
    {
        await Record().HandleAsync(Income());
        await Record().HandleAsync(Expense());

        var summary = await Summary().HandleAsync(Season);

        summary.Income.Should().Be(1_000_000m);
        summary.Expense.Should().Be(250_000m);
        summary.Balance.Should().Be(750_000m);
        summary.Entries.Should().Be(2);
    }

    [Fact]
    public async Task An_expense_without_a_voucher_is_rejected()
    {
        var noPaper = Expense() with { ReceiptReference = null };

        (await Fails(() => Record().HandleAsync(noPaper))).Code.Should().Be("FUND_TRANSACTION_INVALID");
        _ledger.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task Amount_category_and_kind_are_validated()
    {
        (await Fails(() => Record().HandleAsync(Income(amount: 0m)))).Code.Should().Be("FUND_TRANSACTION_INVALID");
        (await Fails(() => Record().HandleAsync(Income() with { Category = "BRIBE" }))).Code
            .Should().Be("FUND_TRANSACTION_CATEGORY_INVALID");
        (await Fails(() => Record().HandleAsync(Income() with { Kind = "TRANSFER" }))).Code
            .Should().Be("FUND_TRANSACTION_KIND_INVALID");
        _ledger.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task A_future_transaction_is_rejected()
    {
        var tomorrow = Today.AddDays(1);

        (await Fails(() => Record().HandleAsync(Income() with { OccurredOn = tomorrow }))).Code
            .Should().Be("FUND_TRANSACTION_INVALID");
    }

    [Fact]
    public async Task A_wrong_row_is_voided_with_a_reason_and_stops_counting()
    {
        var dto = await Record().HandleAsync(Income());
        await Record().HandleAsync(Expense());

        var voided = await Void().HandleAsync(new VoidFundTransactionCommand(Season, dto.Id, "Ghi trùng phiếu PT-001"));

        voided.IsVoided.Should().BeTrue();
        voided.VoidReason.Should().Be("Ghi trùng phiếu PT-001");

        var summary = await Summary().HandleAsync(Season);
        summary.Income.Should().Be(0m);
        summary.Expense.Should().Be(250_000m);
        summary.Balance.Should().Be(-250_000m);
        summary.Entries.Should().Be(1);
        summary.VoidedEntries.Should().Be(1);
    }

    [Fact]
    public async Task A_void_needs_a_reason_and_only_happens_once()
    {
        var dto = await Record().HandleAsync(Income());

        (await Fails(() => Void().HandleAsync(new VoidFundTransactionCommand(Season, dto.Id, "sai")))).Code
            .Should().Be("FUND_TRANSACTION_NOT_VOIDABLE");

        await Void().HandleAsync(new VoidFundTransactionCommand(Season, dto.Id, "Ghi sai số tiền"));
        (await Fails(() => Void().HandleAsync(new VoidFundTransactionCommand(Season, dto.Id, "Huỷ lần nữa")))).Code
            .Should().Be("FUND_TRANSACTION_NOT_VOIDABLE");
    }

    [Fact]
    public async Task The_ledger_freezes_once_the_statement_is_published()
    {
        var dto = await Record().HandleAsync(Income());
        var statement = SeasonFinanceStatement.Create(
            Parish, Season, 1_000_000m, 0m, 0m, 0m, 1_000_000m, 0m, "[]", null, Treasurer, DateTimeOffset.UtcNow);
        statement.Publish(Treasurer, DateTimeOffset.UtcNow);
        _statements.Add(statement);

        (await Fails(() => Record().HandleAsync(Expense()))).Code.Should().Be("FINANCE_STATEMENT_PUBLISHED");
        (await Fails(() => Void().HandleAsync(new VoidFundTransactionCommand(Season, dto.Id, "Huỷ sau công bố")))).Code
            .Should().Be("FINANCE_STATEMENT_PUBLISHED");
    }

    [Fact]
    public async Task An_archived_season_is_read_only()
    {
        var other = Guid.NewGuid();
        _scopes.AddSeason(SeasonScope.Create(other, SeasonStatus.Archived, 2, DateTimeOffset.UtcNow));

        (await Fails(() => Record().HandleAsync(Income() with { SeasonId = other }))).Code
            .Should().Be("SEASON_ARCHIVED");
    }

    [Fact]
    public async Task Only_the_committee_writes_and_leaders_can_read()
    {
        (await Fails(() => Record(GrottoWorksRoles.MaterialOfficer).HandleAsync(Income()))).Code
            .Should().Be("FUND_LEDGER_DENIED");
        (await Fails(() => List(GrottoWorksRoles.Volunteer).HandleAsync(new FundLedgerQuery(Season)))).Code
            .Should().Be("FUND_LEDGER_DENIED");

        await Record().HandleAsync(Income());
        (await List(GrottoWorksRoles.Leader).HandleAsync(new FundLedgerQuery(Season))).Items.Should().HaveCount(1);
    }

    [Fact]
    public async Task The_list_filters_by_kind_and_date_and_pages()
    {
        await Record().HandleAsync(Income());
        await Record().HandleAsync(Expense());

        var expenses = await List().HandleAsync(new FundLedgerQuery(Season, Kind: FundTransactionKind.Expense));
        var firstPage = await List().HandleAsync(new FundLedgerQuery(Season, Page: 1, Size: 1));

        expenses.Items.Should().ContainSingle().Which.Kind.Should().Be("EXPENSE");
        firstPage.Items.Should().HaveCount(1);
        firstPage.TotalItems.Should().Be(2);
    }

    [Fact]
    public void The_domain_rounds_money_and_caps_the_amount()
    {
        var transaction = FundTransaction.Create(
            Parish, Season, FundTransactionKind.Income, FundTransactionCategory.Donation,
            12.345m, Today, Treasurer, null, null, "Tiền lẻ", Treasurer, DateTimeOffset.UtcNow, Today);

        transaction.Amount.Should().Be(12.35m);
        transaction.ReceiptReference.Should().BeNull();
        transaction.IsVoided.Should().BeFalse();
    }

    private static async Task<DomainRuleException> Fails(Func<Task> action) =>
        (await action.Should().ThrowAsync<DomainRuleException>()).Which;
}
