using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reporting.Domain.Finance;

namespace Reporting.Infrastructure.Data.Configurations;

/// <summary><c>season_finance_statement</c> (F-RPT-07): the frozen money statement of one parish season.</summary>
public sealed class SeasonFinanceStatementConfiguration : IEntityTypeConfiguration<SeasonFinanceStatement>
{
    public void Configure(EntityTypeBuilder<SeasonFinanceStatement> builder)
    {
        builder.ToTable("season_finance_statement", table =>
            table.HasCheckConstraint(
                "season_finance_statement_non_negative",
                "\"money_in\" >= 0 AND \"purchase_cost\" >= 0 AND \"self_purchase_cost\" >= 0 AND \"parish_purchase_cost\" >= 0"));
        builder.HasKey(statement => statement.SeasonFinanceStatementId);
        builder.Property(statement => statement.SeasonFinanceStatementId).HasColumnName("season_finance_statement_id").ValueGeneratedNever();
        builder.Property(statement => statement.ParishId).HasColumnName("parish_id").IsRequired();
        builder.Property(statement => statement.SeasonId).HasColumnName("season_id").IsRequired();
        builder.Property(statement => statement.Status).HasColumnName("statement_status")
            .HasConversion(EnumText.Converter<FinanceStatementStatus>()).HasMaxLength(20).IsRequired();
        builder.Property(statement => statement.MoneyIn).HasColumnName("money_in").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.PurchaseCost).HasColumnName("purchase_cost").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.SelfPurchaseCost).HasColumnName("self_purchase_cost").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.ParishPurchaseCost).HasColumnName("parish_purchase_cost").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.NetAmount).HasColumnName("net_amount").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.FundIncome).HasColumnName("fund_income").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.FundExpense).HasColumnName("fund_expense").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.FundBalance).HasColumnName("fund_balance").HasPrecision(14, 2).IsRequired();
        builder.Property(statement => statement.LinesJson).HasColumnName("lines").HasColumnType("jsonb").IsRequired();
        builder.Property(statement => statement.Note).HasColumnName("statement_note").HasMaxLength(SeasonFinanceStatement.MaxNoteLength);
        builder.Property(statement => statement.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(statement => statement.CreatedAt).HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(statement => statement.UpdatedByUserId).HasColumnName("updated_by_user_id");
        builder.Property(statement => statement.UpdatedAt).HasColumnName("updated_at").HasColumnType("timestamp with time zone");
        builder.Property(statement => statement.PublishedByUserId).HasColumnName("published_by_user_id");
        builder.Property(statement => statement.PublishedAt).HasColumnName("published_at").HasColumnType("timestamp with time zone");
        builder.Property(statement => statement.Version).IsRowVersion();

        builder.HasIndex(statement => new { statement.ParishId, statement.SeasonId })
            .IsUnique()
            .HasDatabaseName("ux_season_finance_statement_parish_season");
    }
}
