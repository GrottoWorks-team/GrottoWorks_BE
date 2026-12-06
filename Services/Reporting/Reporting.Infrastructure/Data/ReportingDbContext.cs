using Microsoft.EntityFrameworkCore;
using Reporting.Domain.Exports;
using Reporting.Domain.Finance;
using Reporting.Domain.Inbox;
using Reporting.Domain.ReadModels;
using Reporting.Domain.Recognition;
using Reporting.Domain.Scope;

namespace Reporting.Infrastructure.Data;

/// <summary>reporting_db — tables owned by the Reporting service (spec section 3, ERD v3.6.2).</summary>
public sealed class ReportingDbContext(DbContextOptions<ReportingDbContext> options) : DbContext(options)
{
    public DbSet<WorkAreaScope> WorkAreaScopes => Set<WorkAreaScope>();

    public DbSet<SeasonScope> SeasonScopes => Set<SeasonScope>();

    public DbSet<TaskProjection> TaskProjections => Set<TaskProjection>();

    public DbSet<ContributionType> ContributionTypes => Set<ContributionType>();

    public DbSet<RecognitionRule> RecognitionRules => Set<RecognitionRule>();

    public DbSet<Contribution> Contributions => Set<Contribution>();

    public DbSet<RecognitionPoint> RecognitionPoints => Set<RecognitionPoint>();

    public DbSet<ProcessedEvent> ProcessedEvents => Set<ProcessedEvent>();

    public DbSet<MaterialLine> MaterialLines => Set<MaterialLine>();

    public DbSet<ParishMaterialLine> ParishMaterialLines => Set<ParishMaterialLine>();

    public DbSet<PurchaseRequestView> PurchaseRequestViews => Set<PurchaseRequestView>();

    public DbSet<DonationView> DonationViews => Set<DonationView>();

    public DbSet<AttendanceView> AttendanceViews => Set<AttendanceView>();

    public DbSet<ReadinessAreaView> ReadinessAreaViews => Set<ReadinessAreaView>();

    public DbSet<ReadinessHistoryEntry> ReadinessHistory => Set<ReadinessHistoryEntry>();

    public DbSet<ReportExportJob> ReportExportJobs => Set<ReportExportJob>();

    /// <summary>F-RPT-07: the frozen (or draft) money statement of a parish season.</summary>
    public DbSet<SeasonFinanceStatement> SeasonFinanceStatements => Set<SeasonFinanceStatement>();

    /// <summary>P1-5: append-only cash book (thu/chi) of a parish season.</summary>
    public DbSet<FundTransaction> FundTransactions => Set<FundTransaction>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // integration_event_outbox is configured by Outbox/OutboxMessageConfiguration (same assembly).
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportingDbContext).Assembly);
    }
}
