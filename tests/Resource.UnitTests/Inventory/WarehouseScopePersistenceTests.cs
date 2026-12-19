using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Resource.Infrastructure.Data;
using BuildingBlocks.Security;
using Resource.Application.Inventory;
using Resource.Application.Scope;
using Resource.Domain;
using Resource.Domain.Inventory;
using Resource.Domain.Scope;
using Resource.Infrastructure.SystemExport;

namespace Resource.UnitTests.Inventory;

public sealed class WarehouseScopePersistenceTests
{
    private readonly Guid _parish = Guid.NewGuid();
    private readonly Guid _community = Guid.NewGuid();
    private readonly Guid _season = Guid.NewGuid();
    private readonly Guid _material = Guid.NewGuid();

    [Fact]
    public void Npgsql_model_maps_nullable_community_scope_on_all_warehouse_documents()
    {
        using var db = new ResourceDbContext(new DbContextOptionsBuilder<ResourceDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only").Options);
        var model = db.GetService<IDesignTimeModel>().Model;

        foreach (var (entityType, tableName) in new[]
        {
            (typeof(ParishMaterialTransaction), "parish_material_transaction"),
            (typeof(ParishDistribution), "parish_distribution"),
            (typeof(ParishReturn), "parish_return")
        })
        {
            var entity = model.FindEntityType(entityType)!;
            Assert.Equal(tableName, entity.GetTableName());
            var property = entity.FindProperty("CommunityId")!;
            var table = StoreObjectIdentifier.Table(tableName, entity.GetSchema());
            Assert.Equal(typeof(Guid?), property.ClrType);
            Assert.True(property.IsNullable);
            Assert.Equal("community_id", property.GetColumnName(table));
            Assert.Equal("uuid", property.GetColumnType());
        }
    }

    [Fact]
    public void Npgsql_ledger_unique_indexes_separate_parish_null_and_community_nonnull_scope()
    {
        using var db = new ResourceDbContext(new DbContextOptionsBuilder<ResourceDbContext>()
            .UseNpgsql("Host=localhost;Database=metadata_only").Options);
        var model = db.GetService<IDesignTimeModel>().Model;
        var ledger = model.FindEntityType(typeof(ParishMaterialTransaction))!;
        var table = StoreObjectIdentifier.Table("parish_material_transaction", ledger.GetSchema());
        var indexes = ledger.GetIndexes().Where(index => index.IsUnique).ToList();
        Assert.Equal(4, indexes.Count);

        var expectedIndexes = new (string Name, string Filter, string[] Columns)[]
        {
            ("ux_parish_material_transaction_opening_stock",
                "\"transaction_type\" = 'OPENING_STOCK' AND community_id IS NULL",
                ["parish_id", "season_id", "material_id"]),
            ("ux_parish_material_transaction_reference", "community_id IS NULL",
                ["reference_type", "reference_id", "transaction_type"]),
            ("ux_community_opening_stock",
                "transaction_type = 'OPENING_STOCK' AND community_id IS NOT NULL",
                ["community_id", "parish_id", "season_id", "material_id"]),
            ("ux_community_transaction_reference", "community_id IS NOT NULL",
                ["community_id", "reference_type", "reference_id", "transaction_type"])
        };
        foreach (var expected in expectedIndexes)
        {
            var index = Assert.Single(indexes, candidate => candidate.GetDatabaseName() == expected.Name);
            Assert.True(index.IsUnique);
            Assert.Equal(expected.Filter, index.GetFilter());
            Assert.Equal(expected.Columns, index.Properties.Select(property => property.GetColumnName(table)).ToArray());
        }
    }

    [Fact]
    public async Task Parish_totals_and_history_exclude_both_community_warehouses()
    {
        var store = new FakeParishInventoryStore();
        foreach (var scope in new Guid?[] { null, _community, Guid.NewGuid() })
            store.Append(ParishMaterialTransaction.Post(_parish, _season, _material,
                TransactionType.OpeningStock, 10, DateTimeOffset.UtcNow, null, null, communityId: scope));
        Assert.Equal(10, Assert.Single(await store.GetTotalsAsync(_parish, _season, null)).Quantity);
        Assert.Equal(10, Assert.Single(await store.GetTotalsAsync(_parish, _season, null, communityId: _community)).Quantity);
        Assert.Null(Assert.Single(await store.ListTransactionsAsync(new(_parish, _season, _material, null, null, 50))).CommunityId);
    }

    [Fact]
    public async Task Opening_stock_is_independent_for_each_warehouse()
    {
        var store = new FakeParishInventoryStore();
        store.Append(ParishMaterialTransaction.Post(_parish, _season, _material, TransactionType.OpeningStock,
            10, DateTimeOffset.UtcNow, null, null, communityId: _community));
        Assert.False(await store.OpeningStockExistsAsync(_parish, _season, _material));
        Assert.True(await store.OpeningStockExistsAsync(_parish, _season, _material, communityId: _community));
        Assert.False(await store.OpeningStockExistsAsync(_parish, _season, _material, communityId: Guid.NewGuid()));
    }

    [Fact]
    public async Task Community_distribution_is_hidden_from_parish_store_reads()
    {
        var store = new FakeParishDistributionStore();
        var distribution = ParishDistribution.Issue(_parish, _season, Guid.NewGuid(), [new(_material, 5)],
            ParishDistributionOrigin.Manual, ParishDistributionKind.Initial, null, null, Guid.NewGuid(), DateTimeOffset.UtcNow, _community);
        store.Add(distribution);
        Assert.Null(await store.GetAsync(distribution.ParishDistributionId));
        Assert.Same(distribution, await store.GetAsync(distribution.ParishDistributionId, communityId: _community));
        Assert.Empty((await store.SearchAsync(new(_parish, _season, null, null, 1, 20))).Items);
    }

    [Fact]
    public async Task Return_persists_warehouse_and_is_hidden_from_parish_routes()
    {
        var store = new FakeParishReturnStore();
        var document = ParishReturn.Issue(_parish, _season, Guid.NewGuid(), [new(_material, 5)], null,
            Guid.NewGuid(), DateTimeOffset.UtcNow, _community);
        store.Add(document);
        Assert.Null(await store.GetAsync(document.ParishReturnId));
        Assert.Same(document, await store.GetAsync(document.ParishReturnId, communityId: _community));
        Assert.Equal(_community, document.CommunityId);
    }

    [Fact]
    public void Export_preserves_warehouse_ownership_and_return_documents()
    {
        foreach (var table in new[] { "parish_material_transaction", "parish_distribution", "parish_return" })
            Assert.Contains("community_id", SystemExportSource.Columns[table]);
        Assert.Contains("parish_return_item", SystemExportSource.Columns.Keys);
    }
}
