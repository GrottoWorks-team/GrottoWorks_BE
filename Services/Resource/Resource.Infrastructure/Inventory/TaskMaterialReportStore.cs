using Microsoft.EntityFrameworkCore;
using Resource.Application.Inventory;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Infrastructure.Data;
using Resource.Infrastructure.Data.Configurations;

namespace Resource.Infrastructure.Inventory;

public sealed class TaskMaterialReportStore(ResourceDbContext dbContext) : ITaskMaterialReportStore
{
    public Task<TaskMaterialReport?> GetAsync(Guid reportId, CancellationToken cancellationToken = default) =>
        dbContext.TaskMaterialReports.Include(report => report.Items)
            .FirstOrDefaultAsync(report => report.TaskMaterialReportId == reportId, cancellationToken);

    public Task<TaskMaterialReport?> GetByTaskAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        dbContext.TaskMaterialReports.Include(report => report.Items)
            .FirstOrDefaultAsync(report => report.TaskId == taskId, cancellationToken);

    public async Task<IReadOnlyCollection<Guid>> ListReportedAllocationItemIdsAsync(IReadOnlyCollection<Guid> allocationItemIds,
        Guid? excludeReportId, CancellationToken cancellationToken = default)
    {
        if (allocationItemIds.Count == 0)
        {
            return [];
        }

        // 06/12/2026: dòng cấp phát đã nằm trong một báo cáo khác thì không đưa vào báo cáo thu dọn nữa
        // (nếu không MO nghiệm thu cả hai sẽ nhập kho 2 lần).
        var reported = await dbContext.TaskMaterialReports.AsNoTracking()
            .Where(report => excludeReportId == null || report.TaskMaterialReportId != excludeReportId)
            .SelectMany(report => report.Items)
            .Where(item => item.MaterialAllocationItemId != null && allocationItemIds.Contains(item.MaterialAllocationItemId.Value))
            .Select(item => item.MaterialAllocationItemId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        return reported;
    }

    public async Task<IReadOnlyCollection<Guid>> ListReportedSelfPurchaseItemIdsAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default)
    {
        if (itemIds.Count == 0)
        {
            return [];
        }

        return await dbContext.TaskMaterialReports.AsNoTracking()
            .Where(report => excludeReportId == null || report.TaskMaterialReportId != excludeReportId)
            .SelectMany(report => report.Items)
            .Where(item => item.SelfPurchaseItemId != null && itemIds.Contains(item.SelfPurchaseItemId.Value))
            .Select(item => item.SelfPurchaseItemId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// 09/12/2026: tổng (còn dư + hỏng + mất) mà báo cáo khác đã NGHIỆM THU cho từng dòng — phần vật tư đã rời hiện
    /// trường. Báo cáo còn SUBMITTED/REVISION_REQUIRED không tính (chưa chốt số phận vật tư).
    /// </summary>
    public async Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedAllocationItemsAsync(
        IReadOnlyCollection<Guid> allocationItemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default)
    {
        if (allocationItemIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var rows = await dbContext.TaskMaterialReports.AsNoTracking()
            .Where(report => (excludeReportId == null || report.TaskMaterialReportId != excludeReportId) &&
                             report.Status == MaterialReportStatus.Verified)
            .SelectMany(report => report.Items)
            .Where(item => item.MaterialAllocationItemId != null && allocationItemIds.Contains(item.MaterialAllocationItemId.Value))
            .GroupBy(item => item.MaterialAllocationItemId!.Value)
            .Select(group => new
            {
                ItemId = group.Key,
                Consumed = group.Sum(item => item.VerifiedRemaining!.Value + item.VerifiedDamaged!.Value + item.VerifiedLost!.Value)
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ItemId, row => row.Consumed);
    }

    public async Task<IReadOnlyDictionary<Guid, decimal>> SumVerifiedConsumedSelfPurchaseItemsAsync(
        IReadOnlyCollection<Guid> itemIds,
        Guid? excludeReportId,
        CancellationToken cancellationToken = default)
    {
        if (itemIds.Count == 0)
        {
            return new Dictionary<Guid, decimal>();
        }

        var rows = await dbContext.TaskMaterialReports.AsNoTracking()
            .Where(report => (excludeReportId == null || report.TaskMaterialReportId != excludeReportId) &&
                             report.Status == MaterialReportStatus.Verified)
            .SelectMany(report => report.Items)
            .Where(item => item.SelfPurchaseItemId != null && itemIds.Contains(item.SelfPurchaseItemId.Value))
            .GroupBy(item => item.SelfPurchaseItemId!.Value)
            .Select(group => new
            {
                ItemId = group.Key,
                Consumed = group.Sum(item => item.VerifiedRemaining!.Value + item.VerifiedDamaged!.Value + item.VerifiedLost!.Value)
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(row => row.ItemId, row => row.Consumed);
    }

    public void Add(TaskMaterialReport report) => dbContext.TaskMaterialReports.Add(report);

    public async Task SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation(TaskMaterialReportConfiguration.TaskIndex))
        {
            throw new DomainRuleException("MATERIAL_REPORT_ALREADY_SUBMITTED", "This task already has a material report.");
        }
        catch (DbUpdateException exception) when (exception.IsUniqueViolation(MaterialTransactionConfiguration.ReferenceIndex))
        {
            throw new DomainRuleException("MATERIAL_REPORT_ALREADY_POSTED", "This report was already returned to stock.");
        }
        catch (DbUpdateConcurrencyException exception) when (exception.Entries.Any(entry => entry.Entity is TaskMaterialReport))
        {
            throw new DomainRuleException(
                "MATERIAL_REPORT_VERSION_MISMATCH",
                "The material report was changed by someone else. Reload it and try again.",
                DomainErrorKind.PreconditionFailed);
        }
    }
}
