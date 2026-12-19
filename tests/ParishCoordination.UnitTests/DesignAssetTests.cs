using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Application.DesignAssets;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.UnitTests;

/// <summary>
/// 02/12/2026 (3D giai đoạn C): catalog mẫu model 3D — chỉ ADMIN quản lý, người dùng thường chỉ thấy
/// mẫu PUBLISHED, mẫu đã phát hành là bất biến, và mã mẫu không được trùng.
/// </summary>
public sealed class DesignAssetTests
{
    private sealed class FakeCatalog : IDesignAssetRepository
    {
        public List<DesignAsset> Items { get; } = [];
        public int SaveCount { get; private set; }

        public Task<DesignAsset?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.SingleOrDefault(asset => asset.Id == id));

        public Task<bool> CodeExistsAsync(string code, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Any(asset => asset.Code == code));

        public Task<IReadOnlyList<DesignAsset>> ListAsync(
            DesignAssetStatus? status,
            string? category,
            CancellationToken cancellationToken = default)
        {
            var query = Items.AsEnumerable();
            if (status.HasValue) query = query.Where(asset => asset.Status == status.Value);
            if (!string.IsNullOrWhiteSpace(category)) query = query.Where(asset => asset.Category == category);
            return Task.FromResult<IReadOnlyList<DesignAsset>>(query.ToList());
        }

        public void Add(DesignAsset asset) => Items.Add(asset);

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.CompletedTask;
        }
    }

    private static FakeCurrentUser User(string role) =>
        new() { IsAuthenticated = true, Role = role, UserId = Guid.NewGuid() };

    private static CreateDesignAssetCommand Command(string code = "da-tang-01") =>
        new(code, "Đá tảng", "Vật liệu", Guid.NewGuid(), null, 1.2m, 0.8m, 0.9m, "CC0", null);

    private static DesignAsset SeedAsset(FakeCatalog catalog, string code = "seed-01")
    {
        var asset = DesignAsset.CreateDraft(
            Guid.NewGuid(), code, "Đá", "Vật liệu", Guid.NewGuid(), null, 1m, 1m, 1m, null, null,
            Guid.NewGuid(), DateTimeOffset.UtcNow);
        catalog.Items.Add(asset);
        return asset;
    }

    [Fact]
    public async Task Admin_creates_a_draft_asset()
    {
        var catalog = new FakeCatalog();

        var created = await new CreateDesignAssetCommandHandler(catalog, User(GrottoWorksRoles.Admin))
            .HandleAsync(Command());

        created.Code.Should().Be("da-tang-01");
        created.Status.Should().Be("DRAFT");
        created.Anchor.Should().Be("BASE_CENTER");
        catalog.Items.Should().ContainSingle();
        catalog.SaveCount.Should().Be(1);
    }

    [Fact]
    public async Task Only_admin_can_create_or_publish()
    {
        var catalog = new FakeCatalog();
        var leader = User(GrottoWorksRoles.Leader);

        var create = () => new CreateDesignAssetCommandHandler(catalog, leader).HandleAsync(Command());
        var createError = await create.Should().ThrowAsync<DomainException>();
        createError.Which.Code.Should().Be("DESIGN_ASSET_ADMIN_ONLY");
        createError.Which.StatusCode.Should().Be(403);

        var asset = SeedAsset(catalog);
        var publish = () => new PublishDesignAssetCommandHandler(catalog, leader).PublishAsync(asset.Id);
        var publishError = await publish.Should().ThrowAsync<DomainException>();
        publishError.Which.Code.Should().Be("DESIGN_ASSET_ADMIN_ONLY");
    }

    [Fact]
    public async Task Duplicate_code_is_rejected_with_409()
    {
        var catalog = new FakeCatalog();
        SeedAsset(catalog, "da-tang-01");

        var act = () => new CreateDesignAssetCommandHandler(catalog, User(GrottoWorksRoles.Admin))
            .HandleAsync(Command("da-tang-01"));

        var error = await act.Should().ThrowAsync<DomainException>();
        error.Which.Code.Should().Be("DESIGN_ASSET_CODE_EXISTS");
        error.Which.StatusCode.Should().Be(409);
    }

    [Fact]
    public async Task Published_asset_is_immutable_and_can_be_deprecated()
    {
        var catalog = new FakeCatalog();
        var admin = User(GrottoWorksRoles.Admin);
        var asset = SeedAsset(catalog);
        var publisher = new PublishDesignAssetCommandHandler(catalog, admin);

        var published = await publisher.PublishAsync(asset.Id);
        published.Status.Should().Be("PUBLISHED");

        var update = () => new UpdateDesignAssetCommandHandler(catalog, admin)
            .HandleAsync(new UpdateDesignAssetCommand(asset.Id, "Tên mới", null, null, null, null, null, null, null, null));
        var updateError = await update.Should().ThrowAsync<DomainException>();
        updateError.Which.Code.Should().Be("DESIGN_ASSET_IMMUTABLE");
        updateError.Which.StatusCode.Should().Be(422);

        var deprecated = await publisher.DeprecateAsync(asset.Id);
        deprecated.Status.Should().Be("DEPRECATED");
    }

    [Fact]
    public async Task Regular_users_only_list_published_assets()
    {
        var catalog = new FakeCatalog();
        var published = SeedAsset(catalog, "pub-01");
        SeedAsset(catalog, "draft-01");
        published.Publish(DateTimeOffset.UtcNow);

        var visible = await new ListDesignAssetsQueryHandler(catalog, User(GrottoWorksRoles.Leader))
            .HandleAsync(null, null);
        var all = await new ListDesignAssetsQueryHandler(catalog, User(GrottoWorksRoles.Admin))
            .HandleAsync(null, null);

        visible.Should().ContainSingle().Which.Status.Should().Be("PUBLISHED");
        all.Should().HaveCount(2);
    }

    [Theory]
    [InlineData("A", "DESIGN_ASSET_CODE_INVALID")]
    [InlineData("Da_Tang", "DESIGN_ASSET_CODE_INVALID")]
    public async Task Invalid_code_is_rejected_with_422(string code, string expectedCode)
    {
        var catalog = new FakeCatalog();

        var act = () => new CreateDesignAssetCommandHandler(catalog, User(GrottoWorksRoles.Admin))
            .HandleAsync(Command(code));

        var error = await act.Should().ThrowAsync<DomainException>();
        error.Which.Code.Should().Be(expectedCode);
        error.Which.StatusCode.Should().Be(422);
    }
}
