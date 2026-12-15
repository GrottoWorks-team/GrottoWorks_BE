namespace Resource.Api.Endpoints;

/// <summary>Single entry point that maps every Resource endpoint group.</summary>
public static class ResourceEndpoints
{
    public static IEndpointRouteBuilder MapResourceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapCatalogEndpoints();
        app.MapInternalScopeEndpoints();
        app.MapInternalMaterialEndpoints();
        app.MapInternalPurchaseEndpoints();
        app.MapInternalFinanceEndpoints();
        // 07/12/2026: kiểm tra đủ điều kiện chốt mùa phía kho (đồ mượn, vật tư khu, kiểm kê kho tổng, hoàn tiền).
        app.MapInternalCloseoutEndpoints();
        app.MapInternalSupportReconciliationEndpoints();
        app.MapRequirementEndpoints();
        app.MapInventoryEndpoints();
        app.MapCommunityReturnEndpoints();
        app.MapCommunityInventoryEndpoints();
        app.MapCommunityDistributionEndpoints();
        app.MapParishInventoryEndpoints();
        app.MapParishDistributionEndpoints();
        app.MapStocktakeEndpoints();
        app.MapParishReturnEndpoints();
        app.MapShortageEndpoints();
        app.MapPurchaseRequestEndpoints();
        // 06/12/2026: chỉ còn YÊU CẦU BỔ SUNG (purchase-requests). Luồng "ghi nhận lần mua" đã bỏ — Ban phụ trách
        // mua trực tiếp qua `parish-inventory/purchases`, người khác tự mua thì đi luồng hoàn tiền `self-purchases`.
        app.MapSelfPurchaseEndpoints();
        app.MapDonorEndpoints();
        app.MapDonationEndpoints();
        app.MapMaterialReportEndpoints();
        app.MapBorrowedItemEndpoints();
        return app;
    }
}
