using Microsoft.Extensions.DependencyInjection;
using Resource.Application.Catalog;
using Resource.Application.Scope;
using Resource.Application.Requirements;
using Resource.Application.Inventory;
using Resource.Application.Shortages;
using Resource.Application.Purchases;
using Resource.Application.Contributions;

namespace Resource.Application;

/// <summary>
/// Plain handler classes registered as scoped services (no MediatR — plan.md "Pattern Application").
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<SupportReconciliationQueries>();
        // F-RES-02 material catalog
        services.AddScoped<ListMaterialCategoriesQueryHandler>();
        services.AddScoped<CreateMaterialCategoryCommandHandler>();
        services.AddScoped<UpdateMaterialCategoryCommandHandler>();
        services.AddScoped<ListMaterialsQueryHandler>();
        services.AddScoped<GetInternalMaterialsHandler>();
        services.AddScoped<CreateMaterialCommandHandler>();
        services.AddScoped<UpdateMaterialCommandHandler>();

        // F-RES-01 work-area scope projection
        services.AddScoped<ApplyWorkAreaSnapshotHandler>();
        services.AddScoped<ApplySeasonStatusHandler>();
        services.AddScoped<ApplyTaskSnapshotHandler>();
        services.AddScoped<ScopeReplicationHandler>();
        services.AddScoped<TaskMaterialPlanProjector>();
        services.AddScoped<TaskMaterialEventIngestion>();
        services.AddScoped<ApplyTaskEventHandler>();
        services.AddScoped<WorkAreaAccess>();
        services.AddScoped<CommunityDistributionIssuer>();
        services.AddScoped<CreateCommunityDistributionCommandHandler>();
        services.AddScoped<CommunityDistributionLimits>();
        services.AddScoped<ListCommunitySupplementCandidatesHandler>();
        services.AddScoped<ListCommunityDistributionsQueryHandler>();
        services.AddScoped<GetCommunityDistributionQueryHandler>();
        services.AddScoped<ConfirmCommunityDistributionCommandHandler>();
        services.AddScoped<CancelCommunityDistributionCommandHandler>();
        services.AddScoped<CommunityDistributionProjector>();
        services.AddScoped<CommunityReturnAccess>();
        services.AddScoped<CreateCommunityReturnCommandHandler>();
        services.AddScoped<ConfirmCommunityReturnCommandHandler>();
        services.AddScoped<CancelCommunityReturnCommandHandler>();
        services.AddScoped<ListCommunityReturnsQueryHandler>();
        services.AddScoped<GetCommunityReturnQueryHandler>();
        services.AddScoped<RecordCommunityReceiptCommandHandler>();
        services.AddScoped<CommunityWarehouseAccess>();
        services.AddScoped<RecordCommunityOpeningStockCommandHandler>();
        services.AddScoped<ListCommunityInventoryQueryHandler>();
        services.AddScoped<GetCommunityMaterialHistoryQueryHandler>();
        services.AddScoped<CreateCommunityAdjustmentCommandHandler>();
        services.AddScoped<ParishWarehouseAccess>();

        // F-RES-03 material requirements
        services.AddScoped<ListMaterialRequirementsQueryHandler>();
        services.AddScoped<CreateMaterialRequirementCommandHandler>();
        services.AddScoped<UpdateMaterialRequirementCommandHandler>();

        // F-RES-04 stock ledger
        services.AddScoped<InventoryReader>();
        services.AddScoped<RecordOpeningStockCommandHandler>();
        services.AddScoped<ListInventoryQueryHandler>();
        // P2-5: “còn vướng gì” trước khi trả vật tư / duyệt kiểm kê.
        services.AddScoped<StockBlockersQueryHandler>();        services.AddScoped<GetMaterialHistoryQueryHandler>();

        // F-RES-15 allocations
        services.AddScoped<AllocationProjector>();
        services.AddScoped<AllocateMaterialCommandHandler>();
        services.AddScoped<ListMaterialAllocationsQueryHandler>();

        // F-RES-16 inventory adjustments
        services.AddScoped<CreateInventoryAdjustmentCommandHandler>();

        // 26/11/2026 self-purchase receipts (materials bought outside the purchase flow)
        services.AddScoped<CreateSelfPurchaseReceiptCommandHandler>();
        services.AddScoped<RecordEmergencyPurchaseCommandHandler>();
        services.AddScoped<DecideSelfPurchaseCommandHandler>();
        services.AddScoped<ListSelfPurchaseReceiptsQueryHandler>();

        // F-RES-21 parish warehouse (central store) and two-step distributions
        services.AddScoped<RecordParishOpeningStockCommandHandler>();
        services.AddScoped<ListParishInventoryQueryHandler>();
        services.AddScoped<GetParishMaterialHistoryQueryHandler>();
        services.AddScoped<CreateParishAdjustmentCommandHandler>();

        // 26/11/2026: vật tư Ban phụ trách đã mua → nhập vào kho tổng (bắt buộc hoá đơn)
        services.AddScoped<RecordParishPurchaseCommandHandler>();
        services.AddScoped<ListParishPurchasesQueryHandler>();
        services.AddScoped<ParishDistributionIssuer>();
        services.AddScoped<ParishDistributionProjector>();
        services.AddScoped<ParishDistributionLimits>();
        services.AddScoped<CreateParishDistributionCommandHandler>();
        services.AddScoped<ListParishDistributionsQueryHandler>();
        services.AddScoped<GetParishDistributionQueryHandler>();
        services.AddScoped<ConfirmParishDistributionCommandHandler>();
        services.AddScoped<CancelParishDistributionCommandHandler>();

        // F-RES-22 physical counts (end-of-season snapshot + variance)
        services.AddScoped<StocktakeAccess>();
        services.AddScoped<StocktakeContext>();
        services.AddScoped<OpenStocktakeCommandHandler>();
        services.AddScoped<UpdateStocktakeCountsCommandHandler>();
        services.AddScoped<AddStocktakeItemCommandHandler>();        services.AddScoped<SubmitStocktakeCommandHandler>();
        services.AddScoped<ApproveStocktakeCommandHandler>();
        services.AddScoped<StocktakeLedgerPoster>();
        services.AddScoped<FinalizeStocktakeCommandHandler>();
        services.AddScoped<RejectStocktakeCommandHandler>();
        services.AddScoped<ListStocktakesQueryHandler>();
        services.AddScoped<GetStocktakeQueryHandler>();

        // F-RES-23 unused stock returned from a work area to the parish warehouse
        services.AddScoped<ParishReturnAccess>();
        services.AddScoped<CreateParishReturnCommandHandler>();
        services.AddScoped<ConfirmParishReturnCommandHandler>();
        services.AddScoped<CancelParishReturnCommandHandler>();
        services.AddScoped<ListParishReturnsQueryHandler>();
        services.AddScoped<GetParishReturnQueryHandler>();

        // Internal totals for the Reporting finance statement (F-RPT-07)
        services.AddScoped<InternalFinanceQueries>();

        // F-RES-17 task material reports
        services.AddScoped<MaterialReportContext>();
        services.AddScoped<SubmitMaterialReportCommandHandler>();
        services.AddScoped<ListTaskMaterialReportsQueryHandler>();
        services.AddScoped<ListTaskAllocationLinesQueryHandler>();
        services.AddScoped<VerifyMaterialReportCommandHandler>();
        services.AddScoped<RequestReportRevisionCommandHandler>();

        // F-RES-20 support transfers
        services.AddScoped<StartSupportTransferCommandHandler>();
        services.AddScoped<ISupportTransferStarter>(provider => provider.GetRequiredService<StartSupportTransferCommandHandler>());
        services.AddScoped<SupportTransferOperationHandler>();
        services.AddScoped<ConfirmTransferReceiptCommandHandler>();
        services.AddScoped<GetSupportTransferQueryHandler>();

        // F-RES-05 shortages
        services.AddScoped<ShortageTracker>();
        services.AddScoped<GetWorkAreaShortagesQueryHandler>();
        services.AddScoped<ListMaterialNeedsQueryHandler>();

        // F-RES-06/07 purchase requests
        services.AddScoped<PurchaseRequestLoader>();
        services.AddScoped<PurchaseShortageGuard>();
        services.AddScoped<ListPurchaseRequestsQueryHandler>();
        services.AddScoped<GetPurchaseRequestQueryHandler>();
        services.AddScoped<GetPurchaseRequestHistoryQueryHandler>();
        services.AddScoped<CreatePurchaseRequestCommandHandler>();
        services.AddScoped<UpdatePurchaseRequestCommandHandler>();
        services.AddScoped<SubmitPurchaseRequestCommandHandler>();
        services.AddScoped<CancelPurchaseRequestCommandHandler>();
        services.AddScoped<DecidePurchaseRequestCommandHandler>();

        // F-RES-09/10/11 purchases, delivery, cost overrun
        services.AddScoped<PurchaseBuyerSync>();
        services.AddScoped<PurchaseContext>();
        services.AddScoped<RecordPurchaseCommandHandler>();
        services.AddScoped<AttachPurchaseReceiptsCommandHandler>();
        services.AddScoped<PurchaseReviewCommandHandler>();
        services.AddScoped<ConfirmPurchaseDeliveryCommandHandler>();

        // F-RES-12 donors
        services.AddScoped<DonorAccess>();
        services.AddScoped<ListDonorsQueryHandler>();
        services.AddScoped<CreateDonorCommandHandler>();
        services.AddScoped<UpdateDonorCommandHandler>();

        // F-RES-13 direct donations
        services.AddScoped<DonationProjector>();
        services.AddScoped<MaterialOfficerScope>();
        services.AddScoped<DonationReceiptPoster>();
        services.AddScoped<RecordDirectDonationCommandHandler>();
        services.AddScoped<ListDonationsQueryHandler>();
        services.AddScoped<GetDonationQueryHandler>();
        services.AddScoped<ListMyContributionsQueryHandler>();

        // F-RES-13b pledges
        services.AddScoped<VolunteerDonorResolver>();
        services.AddScoped<ListContributionNeedsQueryHandler>();
        services.AddScoped<PledgeMaterialCommandHandler>();
        services.AddScoped<PledgeMoneyCommandHandler>();
        services.AddScoped<CancelPledgeCommandHandler>();

        // F-RES-14 donation corrections
        services.AddScoped<AdjustDonationCommandHandler>();

        // F-RES-18 loan offers and borrowed items
        services.AddScoped<BorrowedItemAccess>();
        services.AddScoped<OfferItemForLoanCommandHandler>();
        services.AddScoped<ListLoanOffersQueryHandler>();
        services.AddScoped<ListBorrowedItemsQueryHandler>();
        services.AddScoped<ListOverdueBorrowedItemsQueryHandler>();
        services.AddScoped<BorrowedItemCommandHandler>();
        services.AddScoped<BorrowedItemReminderJob>();

        // F-RES-13c receipts of pledges
        services.AddScoped<RecordDonationReceiptCommandHandler>();

        services.AddScoped<Resource.Application.Files.PurchaseReceiptDownload>();
        services.AddScoped<InternalPurchaseQueries>();
        return services;
    }
}
