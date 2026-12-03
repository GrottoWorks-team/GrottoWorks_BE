using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Application.SceneTemplates;
using ParishCoordination.Application.WorkAreas.Scenes;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.UnitTests;

/// <summary>
/// 03/12/2026: template công trình dùng chung — chia sẻ scene nhiều lớp, chặn chia sẻ trùng nội dung,
/// chỉ chủ sở hữu/ADMIN đổi trạng thái, và bản nháp không lộ ra ngoài.
/// </summary>
public sealed class SceneTemplateTests
{
    private static readonly Guid ParishId = Guid.NewGuid();
    private static readonly Guid LeaderId = Guid.NewGuid();
    private static readonly Guid OtherLeaderId = Guid.NewGuid();
    private static readonly Guid AdminId = Guid.NewGuid();

    private sealed class FakeTemplateStore : ISceneTemplateRepository
    {
        public List<SceneTemplate> Items { get; } = [];
        public int SaveCount { get; private set; }

        public Task<SceneTemplate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.SingleOrDefault(template => template.Id == id));

        public Task<IReadOnlyList<SceneTemplate>> ListAsync(
            SceneTemplateStatus? status,
            Guid? createdByUserId,
            CancellationToken cancellationToken = default)
        {
            var query = Items.AsEnumerable();
            if (status.HasValue) query = query.Where(template => template.Status == status.Value);
            if (createdByUserId.HasValue) query = query.Where(template => template.CreatedByUserId == createdByUserId.Value);
            return Task.FromResult<IReadOnlyList<SceneTemplate>>(query.ToList());
        }

        public Task<bool> ContentHashExistsAsync(string contentHash, CancellationToken cancellationToken = default) =>
            Task.FromResult(Items.Any(template => template.ContentHash == contentHash));

        public void Add(SceneTemplate template) => Items.Add(template);

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.CompletedTask;
        }
    }

    private static SceneDocumentDto Document(int itemCount = 2) =>
        new(
            1,
            [
                new SceneLayerDto("fnd", "Nền móng", 0, true, false, []),
                new SceneLayerDto("dec", "Trang trí", 1, true, false, [])
            ],
            Enumerable.Range(1, itemCount)
                .Select(i => new SceneItemDto($"i{i}", "da-01", i % 2 == 0 ? "dec" : "fnd", [0, 0, 0], [0, 0, 0], [1, 1, 1]))
                .ToArray());

    private static FakeCurrentUser Leader(Guid? userId = null) => new()
    {
        IsAuthenticated = true,
        Role = GrottoWorksRoles.Leader,
        ParishId = ParishId,
        UserId = userId ?? LeaderId
    };

    private static FakeCurrentUser Admin() => new()
    {
        IsAuthenticated = true,
        Role = GrottoWorksRoles.Admin,
        UserId = AdminId
    };

    private static CreateSceneTemplateCommandHandler CreateHandler(FakeTemplateStore store, ICurrentUser user) =>
        new(store, user);

    [Fact]
    public async Task Sharing_a_scene_publishes_it_with_layer_and_item_counts()
    {
        var store = new FakeTemplateStore();

        var created = await CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Hang đá Bê-lem", "Mẫu 4 lớp", Document(3), null, true));

        created.Status.Should().Be("PUBLISHED");
        created.LayerCount.Should().Be(2);
        created.ItemCount.Should().Be(3);
        store.Items.Should().ContainSingle();
        store.SaveCount.Should().Be(1);
    }

    [Fact]
    public async Task Draft_templates_are_not_published_until_published_explicitly()
    {
        var store = new FakeTemplateStore();
        var handler = CreateHandler(store, Leader());

        var draft = await handler.HandleAsync(
            new CreateSceneTemplateCommand("Bản nháp", null, Document(1), null, Publish: false));

        draft.Status.Should().Be("DRAFT");
        draft.PublishedAt.Should().BeNull();
    }

    [Fact]
    public async Task Volunteering_roles_cannot_share_templates()
    {
        var store = new FakeTemplateStore();
        var volunteer = new FakeCurrentUser
        {
            IsAuthenticated = true,
            Role = GrottoWorksRoles.Volunteer,
            UserId = Guid.NewGuid()
        };

        var act = () => CreateHandler(store, volunteer)
            .HandleAsync(new CreateSceneTemplateCommand("X", null, Document(1), null, true));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_TEMPLATE_ACCESS_DENIED");
        store.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Sharing_the_same_scene_twice_is_rejected()
    {
        var store = new FakeTemplateStore();
        var handler = CreateHandler(store, Leader());
        await handler.HandleAsync(new CreateSceneTemplateCommand("Lần 1", null, Document(2), null, true));

        var act = () => handler.HandleAsync(new CreateSceneTemplateCommand("Lần 2", null, Document(2), null, true));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_TEMPLATE_DUPLICATE");
        store.Items.Should().ContainSingle();
    }

    [Fact]
    public async Task An_empty_scene_cannot_be_shared()
    {
        var store = new FakeTemplateStore();
        var empty = new SceneDocumentDto(1, [new SceneLayerDto("fnd", "Nền móng", 0, true, false, [])], []);

        var act = () => CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Rỗng", null, empty, null, true));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_TEMPLATE_EMPTY");
    }

    [Fact]
    public async Task Invalid_scene_documents_are_rejected_with_the_scene_error_code()
    {
        var store = new FakeTemplateStore();
        var broken = new SceneDocumentDto(
            1,
            [new SceneLayerDto("fnd", "Nền móng", 0, true, false, [])],
            [new SceneItemDto("i1", "da-01", "missing-layer", [0, 0, 0], [0, 0, 0], [1, 1, 1])]);

        var act = () => CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Sai", null, broken, null, true));

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_INVALID");
    }

    [Fact]
    public async Task Only_the_author_or_admin_can_deprecate_a_template()
    {
        var store = new FakeTemplateStore();
        var created = await CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Hang đá", null, Document(2), null, true));

        var changeHandler = new ChangeSceneTemplateStatusCommandHandler(store, Leader(OtherLeaderId));
        var act = () => changeHandler.DeprecateAsync(created.Id);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_TEMPLATE_ACCESS_DENIED");

        var deprecated = await new ChangeSceneTemplateStatusCommandHandler(store, Admin())
            .DeprecateAsync(created.Id);
        deprecated.Status.Should().Be("DEPRECATED");
    }

    [Fact]
    public async Task Listing_defaults_to_published_templates_only()
    {
        var store = new FakeTemplateStore();
        var author = Leader();
        var createHandler = CreateHandler(store, author);
        await createHandler.HandleAsync(new CreateSceneTemplateCommand("Đã chia sẻ", null, Document(2), null, true));
        await createHandler.HandleAsync(new CreateSceneTemplateCommand("Còn nháp", null, Document(3), null, Publish: false));

        var listHandler = new ListSceneTemplatesQueryHandler(store, OtherLeader(store));
        var published = await listHandler.HandleAsync(null, mine: false);

        published.Should().ContainSingle().Which.Name.Should().Be("Đã chia sẻ");
    }

    [Fact]
    public async Task Authors_see_their_own_drafts_and_nobody_else_does()
    {
        var store = new FakeTemplateStore();
        var author = Leader();
        await CreateHandler(store, author)
            .HandleAsync(new CreateSceneTemplateCommand("Còn nháp", null, Document(3), null, Publish: false));

        var authorView = await new ListSceneTemplatesQueryHandler(store, author)
            .HandleAsync(null, mine: true);
        authorView.Should().ContainSingle().Which.Status.Should().Be("DRAFT");

        var otherView = await new ListSceneTemplatesQueryHandler(store, OtherLeader(store))
            .HandleAsync(null, mine: true);
        otherView.Should().BeEmpty();
    }

    private static FakeCurrentUser OtherLeader(FakeTemplateStore store) => new()
    {
        IsAuthenticated = true,
        Role = GrottoWorksRoles.Leader,
        ParishId = ParishId,
        UserId = OtherLeaderId
    };

    [Fact]
    public async Task Applying_a_draft_of_someone_else_returns_not_found()
    {
        var store = new FakeTemplateStore();
        var created = await CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Nháp riêng", null, Document(2), null, Publish: false));

        var act = () => new GetSceneTemplateQueryHandler(store, OtherLeader(store)).HandleAsync(created.Id);

        (await act.Should().ThrowAsync<DomainException>())
            .Which.Code.Should().Be("SCENE_TEMPLATE_NOT_FOUND");
    }

    [Fact]
    public async Task Reading_a_published_template_returns_its_scene_document()
    {
        var store = new FakeTemplateStore();
        var created = await CreateHandler(store, Leader())
            .HandleAsync(new CreateSceneTemplateCommand("Hang đá", null, Document(2), null, true));

        var template = await new GetSceneTemplateQueryHandler(store, OtherLeader(store))
            .HandleAsync(created.Id);

        template.Scene.Layers.Should().HaveCount(2);
        template.Scene.Items.Should().HaveCount(2);
        template.Status.Should().Be("PUBLISHED");
    }
}
