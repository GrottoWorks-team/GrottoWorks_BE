using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Reporting.Domain.Finance;

namespace Reporting.Infrastructure.Data.Configurations;

/// <summary><c>fund_transaction</c> (P1-5): append-only cash book of one parish season.</summary>
public sealed class FundTransactionConfiguration : IEntityTypeConfiguration<FundTransaction>
{
    public void Configure(EntityTypeBuilder<FundTransaction> builder)
    {
        builder.ToTable("fund_transaction", table =>
        {
            table.HasCheckConstraint("fund_transaction_amount_positive", "\"amount\" > 0");
            table.HasCheckConstraint(
                "fund_transaction_expense_needs_voucher",
                "\"kind\" <> 'EXPENSE' OR \"receipt_reference\" IS NOT NULL");
        });

        builder.HasKey(transaction => transaction.FundTransactionId);
        builder.Property(transaction => transaction.FundTransactionId)
            .HasColumnName("fund_transaction_id")
            .ValueGeneratedNever();
        builder.Property(transaction => transaction.ParishId).HasColumnName("parish_id").IsRequired();
        builder.Property(transaction => transaction.SeasonId).HasColumnName("season_id").IsRequired();
        builder.Property(transaction => transaction.Kind).HasColumnName("kind")
            .HasConversion(EnumText.Converter<FundTransactionKind>()).HasMaxLength(20).IsRequired();
        builder.Property(transaction => transaction.Category).HasColumnName("category")
            .HasConversion(EnumText.Converter<FundTransactionCategory>()).HasMaxLength(20).IsRequired();
        builder.Property(transaction => transaction.Amount).HasColumnName("amount").HasPrecision(14, 2).IsRequired();
        builder.Property(transaction => transaction.OccurredOn).HasColumnName("occurred_on").HasColumnType("date").IsRequired();
        builder.Property(transaction => transaction.PaidByUserId).HasColumnName("paid_by_user_id").IsRequired();
        builder.Property(transaction => transaction.CounterpartyName)
            .HasColumnName("counterparty_name").HasMaxLength(FundTransaction.MaxCounterpartyLength);
        builder.Property(transaction => transaction.ReceiptReference)
            .HasColumnName("receipt_reference").HasMaxLength(FundTransaction.MaxReceiptReferenceLength);
        builder.Property(transaction => transaction.Description)
            .HasColumnName("description").HasMaxLength(FundTransaction.MaxDescriptionLength).IsRequired();
        builder.Property(transaction => transaction.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(transaction => transaction.CreatedAt)
            .HasColumnName("created_at").HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(transaction => transaction.VoidedByUserId).HasColumnName("voided_by_user_id");
        builder.Property(transaction => transaction.VoidedAt)
            .HasColumnName("voided_at").HasColumnType("timestamp with time zone");
        builder.Property(transaction => transaction.VoidReason)
            .HasColumnName("void_reason").HasMaxLength(FundTransaction.MaxVoidReasonLength);
        builder.Property(transaction => transaction.Version).IsRowVersion();

        builder.HasIndex(transaction => new { transaction.ParishId, transaction.SeasonId, transaction.OccurredOn })
            .HasDatabaseName("ix_fund_transaction_parish_season_date");
    }
}
