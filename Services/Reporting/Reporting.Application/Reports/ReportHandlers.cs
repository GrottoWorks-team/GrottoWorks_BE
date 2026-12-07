using Reporting.Application.ReadModels;
using Reporting.Application.Users;
using Reporting.Domain.Finance;
using Reporting.Domain.ReadModels;
using Reporting.Domain.Scope;

namespace Reporting.Application.Reports;

public sealed record ReportColumnDto(string Key, string Label, string? Unit = null);

public sealed record ReportFiltersDto(Guid SeasonId, Guid? WorkAreaId, Guid? CommunityId, DateOnly? From, DateOnly? To);

/// <summary>
/// <c>ReportData</c> (F-RPT-05, BA 12.2): parish, season, generation time, filters, units and data scope are always stated
/// (BR-57). Rows are flat objects keyed by <see cref="Columns"/> so the same data feeds the export (F-RPT-06).
/// </summary>
public sealed record ReportDataDto(
    ReportType ReportType,
    Guid ParishId,
    Guid SeasonId,
    DateTimeOffset GeneratedAt,
    Guid GeneratedBy,
    string Scope,
    ReportFiltersDto Filters,
    IReadOnlyList<ReportColumnDto> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
    IReadOnlyDictionary<string, object?> Totals,
    IReadOnlyList<string> Notes);

/// <summary>F-RPT-05: the six operational reports, built from the read models of the caller's scope.</summary>
public sealed class ReportQueryHandler(ReportScopeResolver resolver, IReadModelStore store, IUserDirectory users,
    Finance.IFinanceStatementStore statements, Finance.IFundLedgerStore fundLedger)
{
    private const string Money = "VND";

    /// <summary>Label of the parish central warehouse row in the materials report (26/11/2026).</summary>
    public const string ParishWarehouseLabel = "Kho tổng giáo xứ";

    public Task<ReportDataDto> BuildAsync(ReportType type, ReportQuery query, CancellationToken cancellationToken = default) =>
        BuildAsync(type, query, resolver.Caller(), cancellationToken);

    public async Task<ReportDataDto> BuildAsync(ReportType type, ReportQuery query, ReportRequester requester, CancellationToken cancellationToken = default)
    {
        ReportScopeResolver.EnsureRole(type, requester);
        var scope = await resolver.ResolveAsync(query, requester, cancellationToken);
        var names = scope.WorkAreas.ToDictionary(area => area.WorkAreaId, area => area.Name);
        var (columns, rows, totals, notes) = type switch
        {
            ReportType.Tasks => await TasksAsync(scope, query, names, cancellationToken),
            ReportType.Materials => await MaterialsAsync(scope, names, cancellationToken),
            ReportType.Purchases => await PurchasesAsync(scope, query, names, cancellationToken),
            ReportType.Contributions => await ContributionsAsync(scope, query, names, cancellationToken),
            ReportType.Attendance => await AttendanceAsync(scope, query, names, cancellationToken),
            ReportType.Finance => await FinanceAsync(scope, query, cancellationToken),
            _ => await ReadinessAsync(scope, query, names, cancellationToken)
        };

        return new ReportDataDto(type, scope.ParishId, scope.SeasonId, DateTimeOffset.UtcNow, requester.UserId, scope.Scope,
            new ReportFiltersDto(query.SeasonId, query.WorkAreaId, query.CommunityId, query.From, query.To), columns, rows, totals, notes);
    }

    private async Task<Parts> TasksAsync(ResolvedScope scope, ReportQuery query, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var tasks = (await store.ListTasksAsync(scope.Ids, cancellationToken))
            .Where(task => query.InRange(task.DueAt))
            .OrderBy(task => names[task.WorkAreaId], StringComparer.CurrentCulture)
            .ThenBy(task => task.DueAt ?? DateTimeOffset.MaxValue)
            .ToList();
        var rows = tasks.Select(task => Row(
                ("workArea", names[task.WorkAreaId]),
                ("task", task.Name),
                ("type", Upper(task.Type.ToString())),
                ("status", Upper(task.Status.ToString())),
                ("assignees", task.AssigneeUserIds.Length),
                ("dueAt", task.DueAt),
                ("overdue", task.IsOverdue(now))))
            .ToList();
        var totals = new Dictionary<string, object?>
        {
            ["tasks"] = tasks.Count,
            ["completed"] = tasks.Count(task => task.Status == ProjectedTaskStatus.Completed),
            ["overdue"] = tasks.Count(task => task.IsOverdue(now)),
            ["unassigned"] = tasks.Count(task => !task.IsClosed && task.AssigneeUserIds.Length == 0),
            ["revisionRequired"] = tasks.Count(task => task.Status == ProjectedTaskStatus.RevisionRequired)
        };
        return new Parts(
            [new("workArea", "Khu vực"), new("task", "Task"), new("type", "Loại"), new("status", "Trạng thái"), new("assignees", "Số người nhận"),
                new("dueAt", "Hạn"), new("overdue", "Trễ hạn")],
            rows, totals, ["Bộ lọc thời gian áp dụng theo hạn task."]);
    }

    private async Task<Parts> MaterialsAsync(ResolvedScope scope, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var lines = (await store.ListMaterialLinesAsync(scope.Ids, cancellationToken))
            .OrderBy(line => names[line.WorkAreaId], StringComparer.CurrentCulture)
            .ThenBy(line => line.MaterialName ?? line.MaterialId.ToString(), StringComparer.CurrentCulture)
            .ToList();
        // Parish warehouse first (26/11/2026): the whole parish reads how much the central store still holds.
        var parishLines = (await store.ListParishMaterialLinesAsync(scope.ParishId, scope.SeasonId, cancellationToken))
            .OrderBy(line => line.MaterialName ?? line.MaterialId.ToString(), StringComparer.CurrentCulture)
            .ToList();
        var rows = parishLines.Select(line => Row(
                ("workArea", ParishWarehouseLabel),
                ("materialCode", line.MaterialCode),
                ("material", line.MaterialName ?? line.MaterialId.ToString()),
                ("unit", line.Unit),
                ("required", (decimal?)null),
                ("confirmedAvailable", line.ConfirmedAvailable),
                ("shortage", (decimal?)null),
                ("pledged", (decimal?)null),
                ("donatedUsable", (decimal?)null),
                ("donatedUnusable", (decimal?)null),
                ("purchasedUsable", (decimal?)null),
                ("purchasedUnusable", (decimal?)null)))
            .Concat(lines.Select(line => Row(
                ("workArea", names[line.WorkAreaId]),
                ("materialCode", line.MaterialCode),
                ("material", line.MaterialName ?? line.MaterialId.ToString()),
                ("unit", line.Unit),
                ("required", line.Required),
                ("confirmedAvailable", line.ConfirmedAvailable),
                ("shortage", line.Shortage),
                ("pledged", line.Pledged),
                ("donatedUsable", line.DonatedUsable),
                ("donatedUnusable", line.DonatedUnusable),
                ("purchasedUsable", line.PurchasedUsable),
                ("purchasedUnusable", line.PurchasedUnusable))))
            .ToList();
        var totals = new Dictionary<string, object?>
        {
            ["lines"] = lines.Count,
            ["linesWithShortage"] = lines.Count(line => line.Shortage > 0),
            ["parishLines"] = parishLines.Count
        };
        return new Parts(
            [new("workArea", "Khu vực"), new("materialCode", "Mã"), new("material", "Vật tư"), new("unit", "Đơn vị"), new("required", "Cần", "unit"),
                new("confirmedAvailable", "Đã có", "unit"), new("shortage", "Còn thiếu", "unit"), new("pledged", "Cam kết tặng", "unit"),
                new("donatedUsable", "Được tặng (dùng được)", "unit"), new("donatedUnusable", "Được tặng (không dùng được)", "unit"),
                new("purchasedUsable", "Đã mua (dùng được)", "unit"), new("purchasedUnusable", "Đã mua (không dùng được)", "unit")],
            rows, totals,
            ["Số lượng tính theo đơn vị của từng vật tư nên không cộng gộp các đơn vị khác nhau.",
                $"Dòng \"{ParishWarehouseLabel}\" là tồn kho tổng của giáo xứ (không có cần / thiếu vì không thuộc khu nào).",
                "Cần / đã có / còn thiếu lấy theo lần thay đổi nhu cầu gần nhất."]);
    }

    /// <summary>
    /// P2-9 (01/12/2026): "quyết toán chi thu" as a printable/exportable report — the frozen figures when the parish
    /// already published, plus every cash-book entry of the season so the numbers can be traced to vouchers.
    /// </summary>
    private async Task<Parts> FinanceAsync(ResolvedScope scope, ReportQuery query, CancellationToken cancellationToken)
    {
        var statement = await statements.GetAsync(scope.ParishId, scope.SeasonId, cancellationToken);
        var notes = new List<string> { $"Tiền tính bằng {Money}." };
        decimal moneyIn, purchaseCost, selfPurchaseCost, parishPurchaseCost, netAmount, fundIncome, fundExpense, fundBalance;
        if (statement is null)
        {
            var (fundIn, fundOut, _, _) = await fundLedger.SumAsync(scope.ParishId, scope.SeasonId, cancellationToken);
            moneyIn = purchaseCost = selfPurchaseCost = parishPurchaseCost = 0m;
            netAmount = 0m;
            fundIncome = fundIn;
            fundExpense = fundOut;
            fundBalance = fundIn - fundOut;
            notes.Add("Mùa chưa chốt quyết toán: chỉ có số liệu sổ quỹ, các dòng thu/chi theo chứng từ còn trống.");
        }
        else
        {
            moneyIn = statement.MoneyIn;
            purchaseCost = statement.PurchaseCost;
            selfPurchaseCost = statement.SelfPurchaseCost;
            parishPurchaseCost = statement.ParishPurchaseCost;
            netAmount = statement.NetAmount;
            fundIncome = statement.FundIncome;
            fundExpense = statement.FundExpense;
            fundBalance = statement.FundBalance;
            notes.Add(statement.Status == FinanceStatementStatus.Published
                ? $"Số liệu lấy từ bản quyết toán đã công bố lúc {statement.PublishedAt:yyyy-MM-dd HH:mm} (UTC)."
                : "Số liệu lấy từ bản quyết toán đang lưu (chưa công bố).");
        }

        var (entries, _) = await fundLedger.ListAsync(
            scope.ParishId, scope.SeasonId, query.From, query.To, null, 1, 100, cancellationToken);
        var payers = await users.GetDisplayNamesAsync(
            entries.Select(entry => entry.PaidByUserId).Distinct().ToList(), cancellationToken);
        var rows = entries
            .Where(entry => !entry.IsVoided)
            .Select(entry => Row(
                ("date", entry.OccurredOn),
                ("kind", entry.Kind == FundTransactionKind.Income ? "THU" : "CHI"),
                ("category", Upper(entry.Category.ToString())),
                ("description", entry.Description),
                ("counterparty", entry.CounterpartyName),
                ("reference", entry.ReceiptReference),
                ("paidBy", payers.TryGetValue(entry.PaidByUserId, out var name) ? name : entry.PaidByUserId.ToString()),
                ("amount", entry.Kind == FundTransactionKind.Income ? entry.Amount : -entry.Amount)))
            .ToList();

        var totals = new Dictionary<string, object?>
        {
            ["moneyIn"] = moneyIn,
            ["purchaseCost"] = purchaseCost,
            ["selfPurchaseCost"] = selfPurchaseCost,
            ["parishPurchaseCost"] = parishPurchaseCost,
            ["netAmount"] = netAmount,
            ["fundIncome"] = fundIncome,
            ["fundExpense"] = fundExpense,
            ["fundBalance"] = fundBalance,
            ["entries"] = rows.Count
        };
        notes.Add("“Còn lại” là đối chiếu theo chứng từ giao hàng; “số dư quỹ” là tiền thực thu − thực chi trong sổ quỹ.");
        return new Parts(
            [new("date", "Ngày"), new("kind", "Thu/Chi"), new("category", "Nhóm"), new("description", "Nội dung"),
                new("counterparty", "Người giao dịch"), new("reference", "Số phiếu"), new("paidBy", "Người chi/nhận"),
                new("amount", "Số tiền", Money)],
            rows, totals, notes);
    }

    /// <summary>
    /// 07/12/2026: "mua hàng" = các khoản chi mua vật tư đã ghi sổ quỹ — phiếu nhập kho tổng của ban phụ trách
    /// và phiếu hoàn tiền vật tư tự mua đã được duyệt. Không còn "purchase request" và không còn "dự toán".
    /// </summary>
    private async Task<Parts> PurchasesAsync(ResolvedScope scope, ReportQuery query, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var (entries, _) = await fundLedger.ListAsync(
            scope.ParishId, scope.SeasonId, query.From, query.To, null, 1, 200, cancellationToken);
        var purchases = entries
            .Where(entry => !entry.IsVoided && entry.Category == FundTransactionCategory.Purchase)
            .OrderBy(entry => entry.OccurredOn)
            .ToList();
        var payers = await users.GetDisplayNamesAsync(
            purchases.Select(entry => entry.PaidByUserId).Distinct().ToList(), cancellationToken);
        var rows = purchases.Select(entry => Row(
                ("date", entry.OccurredOn),
                ("description", entry.Description),
                ("counterparty", entry.CounterpartyName),
                ("reference", entry.ReceiptReference),
                ("paidBy", payers.TryGetValue(entry.PaidByUserId, out var name) ? name : "—"),
                ("amount", entry.Amount)))
            .ToList();
        var totals = new Dictionary<string, object?>
        {
            ["receipts"] = purchases.Count,
            ["paidAmount"] = purchases.Sum(entry => entry.Amount)
        };
        return new Parts(
            [new("date", "Ngày"), new("description", "Nội dung"), new("counterparty", "Nhà cung cấp / người nhận"),
                new("reference", "Số phiếu"), new("paidBy", "Người chi"), new("amount", "Số tiền", Money)],
            rows, totals,
            ["Chỉ các khoản chi mua vật tư đã ghi sổ quỹ: nhập vật tư cho kho tổng của ban phụ trách hoặc hoàn tiền vật tư tự mua đã được duyệt."]);
    }

    private async Task<Parts> ContributionsAsync(ResolvedScope scope, ReportQuery query, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var areas = scope.Ids.ToHashSet();
        var donations = (await store.ListDonationsAsync(scope.ParishId, scope.SeasonId, cancellationToken))
            .Where(donation => donation.WorkAreaId is { } area ? areas.Contains(area) : scope.WholeParish && query.WorkAreaId is null && query.CommunityId is null)
            .Where(donation => query.InRange(donation.FirstReceivedAt ?? donation.UpdatedAt))
            .OrderBy(donation => donation.FirstReceivedAt ?? donation.UpdatedAt)
            .ToList();
        var rows = donations.Select(donation => Row(
                ("donorId", donation.DonorId),
                ("hasAccount", donation.DonorUserId is not null),
                ("donationType", donation.DonationType),
                ("workArea", donation.WorkAreaId is { } area ? names[area] : null),
                ("status", donation.Status),
                ("pledgedAmount", donation.PledgedAmount),
                ("receivedAmount", donation.ReceivedAmount),
                ("pledgedQuantity", donation.Pledged && donation.DonationType == "MATERIAL" ? donation.PledgedQuantity : null),
                ("receivedUsableQuantity", donation.ReceivedUsableQuantity),
                ("receivedUnusableQuantity", donation.ReceivedUnusableQuantity),
                ("receipts", donation.Receipts),
                ("firstReceivedAt", donation.FirstReceivedAt)))
            .ToList();
        var totals = new Dictionary<string, object?>
        {
            ["donations"] = donations.Count,
            ["openPledges"] = donations.Count(donation => donation.Status is "PLEDGED" or "PARTIALLY_RECEIVED" && donation.Pledged),
            ["receivedMoney"] = donations.Sum(donation => donation.ReceivedAmount),
            ["receivedUsableQuantity"] = donations.Sum(donation => donation.ReceivedUsableQuantity),
            ["receivedUnusableQuantity"] = donations.Sum(donation => donation.ReceivedUnusableQuantity)
        };
        return new Parts(
            [new("donorId", "Donor"), new("hasAccount", "Có tài khoản"), new("donationType", "Loại"), new("workArea", "Khu vực nhận"),
                new("status", "Trạng thái"), new("pledgedAmount", "Tiền cam kết", Money), new("receivedAmount", "Tiền đã nhận", Money),
                new("pledgedQuantity", "Vật tư cam kết", "unit"), new("receivedUsableQuantity", "Vật tư nhận (dùng được)", "unit"),
                new("receivedUnusableQuantity", "Vật tư nhận (không dùng được)", "unit"), new("receipts", "Số lần nhận"),
                new("firstReceivedAt", "Nhận lần đầu")],
            rows, totals,
            [$"Tiền chỉ tính từ donation đã thực nhận ({Money}); cam kết chưa phải tiền đã nhận.",
                "Số lượng vật tư là tổng các dòng, mỗi dòng theo đơn vị của vật tư."]);
    }

    private async Task<Parts> AttendanceAsync(ResolvedScope scope, ReportQuery query, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var attendance = (await store.ListAttendanceAsync(scope.Ids, cancellationToken))
            .Where(item => item.WorkAreaId is not null && query.InRange(item.ApprovedAt))
            .ToList();
        var volunteers = await users.GetDisplayNamesAsync(attendance.Select(item => item.VolunteerUserId).Distinct().ToList(), cancellationToken);
        var rows = attendance
            .GroupBy(item => (item.VolunteerUserId, WorkAreaId: item.WorkAreaId!.Value))
            .Select(group => Row(
                ("volunteerUserId", group.Key.VolunteerUserId),
                ("volunteer", volunteers.GetValueOrDefault(group.Key.VolunteerUserId)),
                ("workArea", names[group.Key.WorkAreaId]),
                ("sessions", group.Count()),
                ("approvedHours", group.Sum(item => item.ApprovedHours))))
            .OrderBy(row => (string)row["workArea"]!, StringComparer.CurrentCulture)
            .ThenByDescending(row => (decimal)row["approvedHours"]!)
            .ToList();
        var totals = new Dictionary<string, object?>
        {
            ["volunteers"] = attendance.Select(item => item.VolunteerUserId).Distinct().Count(),
            ["sessions"] = attendance.Count,
            ["approvedHours"] = attendance.Sum(item => item.ApprovedHours)
        };
        return new Parts(
            [new("volunteerUserId", "Mã volunteer"), new("volunteer", "Volunteer"), new("workArea", "Khu vực"), new("sessions", "Số lần"), new("approvedHours", "Giờ được duyệt", "h")],
            rows, totals, ["Chỉ tính giờ đã được duyệt; bộ lọc thời gian theo ngày duyệt."]);
    }

    private async Task<Parts> ReadinessAsync(ResolvedScope scope, ReportQuery query, Dictionary<Guid, string> names, CancellationToken cancellationToken)
    {
        var states = (await store.ListReadinessAsync(scope.Ids, cancellationToken)).ToDictionary(state => state.WorkAreaId);
        var history = (await store.ListReadinessHistoryAsync(scope.Ids, cancellationToken))
            .Where(entry => query.InRange(entry.OccurredAt))
            .ToList();
        var rows = new List<IReadOnlyDictionary<string, object?>>();
        foreach (var area in scope.WorkAreas)
        {
            var state = states.GetValueOrDefault(area.WorkAreaId);
            var statusLabel = state?.Status switch
            {
                "READY" => "Đạt",
                "NEEDS_CORRECTION" or "REOPENED" => "Cần sửa",
                _ => "Chưa đánh giá"
            };
            var summary = state is null
                ? "Chưa có lần đánh giá nào"
                : $"{state.FailedMandatoryItems} mục bắt buộc chưa đạt · đã mở lại {state.ReopenCount} lần";
            rows.Add(Row(
                ("workArea", area.Name), ("kind", "Tổng quan"), ("status", statusLabel), ("item", null), ("mandatory", null),
                ("note", summary), ("occurredAt", state?.UpdatedAt)));
            rows.AddRange(history.Where(entry => entry.WorkAreaId == area.WorkAreaId).OrderBy(entry => entry.OccurredAt).Select(entry => Row(
                ("workArea", area.Name), ("kind", KindLabel(entry.Kind)), ("status", null), ("item", entry.ItemName),
                ("mandatory", entry.Mandatory == true ? "Bắt buộc" : "Không bắt buộc"), ("note", entry.Note), ("occurredAt", entry.OccurredAt))));
        }

        var totals = new Dictionary<string, object?>
        {
            ["workAreas"] = scope.WorkAreas.Count,
            ["ready"] = states.Values.Count(state => state.Status == "READY"),
            ["needsCorrection"] = states.Values.Count(state => state.Status == "NEEDS_CORRECTION"),
            ["failedMandatoryItems"] = states.Values.Sum(state => state.FailedMandatoryItems)
        };
        return new Parts(
            [new("workArea", "Khu vực"), new("kind", "Loại dòng"), new("status", "Kết quả"), new("item", "Hạng mục"),
                new("mandatory", "Bắt buộc"), new("note", "Diễn giải"), new("occurredAt", "Thời điểm")],
            rows, totals,
            ["Mỗi khu có một dòng \"Tổng quan\" (kết quả hiện tại) và các dòng lịch sử: lần đánh giá, mục không đạt và lần mở lại.",
                "Khu chỉ được duyệt sẵn sàng khi mọi mục bắt buộc đạt; kết quả \"Cần sửa\" là còn mục chưa đạt."]);
    }

    /// <summary>Nhãn tiếng Việt cho loại dòng lịch sử sẵn sàng (giá trị do Readiness phát).</summary>
    private static string KindLabel(string kind) => kind switch
    {
        "CHECK" or "CHECKED" or "RESULT" => "Lần đánh giá",
        "FAILED" or "FAILED_ITEM" or "ITEM_FAILED" => "Mục không đạt",
        "REOPEN" or "REOPENED" or "AREA_REOPENED" => "Mở lại khu",
        "CONFIRM" or "CONFIRMED" or "READY" or "AREA_READY" => "Duyệt sẵn sàng",
        "SUBMIT" or "SUBMITTED" => "Gửi duyệt",
        _ => "Cập nhật"
    };

    private static IReadOnlyDictionary<string, object?> Row(params (string Key, object? Value)[] cells) =>
        cells.ToDictionary(cell => cell.Key, cell => cell.Value);

    /// <summary>PascalCase enum name → SNAKE_CASE_UPPER as in the API.</summary>
    private static string Upper(string value) =>
        string.Concat(value.Select((c, i) => i > 0 && char.IsUpper(c) ? "_" + c : c.ToString())).ToUpperInvariant();

    private sealed record Parts(
        IReadOnlyList<ReportColumnDto> Columns,
        IReadOnlyList<IReadOnlyDictionary<string, object?>> Rows,
        IReadOnlyDictionary<string, object?> Totals,
        IReadOnlyList<string> Notes);
}
