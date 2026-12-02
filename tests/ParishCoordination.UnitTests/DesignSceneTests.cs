using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using ParishCoordination.Application.WorkAreas.Scenes;
using ParishCoordination.Domain.Entities;
using ParishCoordination.Domain.Enums;

namespace ParishCoordination.UnitTests;

/// <summary>
/// 02/12/2026 (3D phase B): lưu scene 3D của khu vực — tạo revision đầu tiên, bỏ qua lần lưu trùng nội dung,
/// tạo ảnh chụp bất biến mỗi lần nội dung đổi, chặn ghi đè khi `If-Match` lệch, và chỉ cho trưởng khu sửa.
/// </summary>
public sealed class DesignSceneTests
{
    private static readonly Guid ParishId = Guid.NewGuid();
    private static readonly Guid LeaderId = Guid.NewGuid();
    private static readonly Guid WorkAreaId = Guid.NewGuid();
    private static readonly Guid SeasonId = Guid.NewGuid();

    private sealed class FakeSceneStore : IWorkAreaSceneRepository
    {
        public List<WorkAreaScene> Scenes { get; } = [];
        public List<SceneVersion> Versions { get; } = [];
        public int SaveCount { get; private set; }

        public Task<WorkAreaScene?> GetAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Scenes.SingleOrDefault(scene => scene.WorkAreaId == workAreaId));

        public Task<WorkAreaScene?> GetForUpdateAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
            GetAsync(workAreaId, cancellationToken);

        public void Add(WorkAreaScene scene) => Scenes.Add(scene);

        public Task<int> NextVersionNoAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Versions.Where(v => v.WorkAreaId == workAreaId).Select(v => v.VersionNo).DefaultIfEmpty(0).Max() + 1);

        public void AddVersion(SceneVersion version) => Versions.Add(version);

        public Task<IReadOnlyList<SceneVersion>> ListVersionsAsync(Guid workAreaId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<SceneVersion>>(Versions.Where(v => v.WorkAreaId == workAreaId).ToList());

        public Task<SceneVersion?> GetVersionAsync(Guid versionId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Versions.SingleOrDefault(v => v.Id == versionId));

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.CompletedTask;
        }
    }

    private static SceneDocumentDto Document(int itemCount = 1) =>
        new(
            1,
            [new SceneLayerDto("fnd", "Nền móng", 0, true, false, [])],
            Enumerable.Range(1, itemCount)
                .Select(i => new SceneItemDto($"i{i}", "da-01", "fnd", [0, 0, 0], [0, 0, 0], [1, 1, 1]))
                .ToArray());

    private static SaveWorkAreaSceneCommandHandler Handler(
        FakeSceneStore store,
        ICurrentUser user,
        SeasonStatus seasonStatus = SeasonStatus.Active)
    {
        var workAreas = new FakeWorkAreaRepository();
        workAreas.Items.Add(WorkArea.Create(
            WorkAreaId, SeasonId, null, null, LeaderId, null, "Hang đá", null,
            new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 24), WorkAreaStatus.Planned, DateTimeOffset.UtcNow));

        var seasons = new FakeSeasonRepository();
        seasons.Items.Add(Season.Create(
            SeasonId, ParishId, LeaderId, "Giáng sinh 2026", 2026,
            new DateOnly(2026, 10, 1), new DateOnly(2027, 1, 15), seasonStatus, null, null, DateTimeOffset.UtcNow));

        return new SaveWorkAreaSceneCommandHandler(workAreas, seasons, store, user);
    }

    private static FakeCurrentUser Leader() =>
        new() { IsAuthenticated = true, Role = GrottoWorksRoles.Leader, ParishId = ParishId, UserId = LeaderId };

    [Fact]
    public async Task First_save_creates_revision_one_and_first_version()
    {
        var store = new FakeSceneStore();

        var result = await Handler(store, Leader())
            .HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(), "Chốt phương án", null));

        result.Outcome.Should().Be(SaveSceneOutcome.Success);
        result.VersionCreated.Should().BeTrue();
        result.Scene!.Revision.Should().Be(1);
        store.Versions.Should().ContainSingle().Which.VersionNo.Should().Be(1);
        store.Versions[0].Note.Should().Be("Chốt phương án");
    }

    [Fact]
    public async Task Saving_identical_content_does_not_create_another_version()
    {
        var store = new FakeSceneStore();
        var handler = Handler(store, Leader());

        await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(), null, null));
        var second = await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(), null, 1));

        second.Outcome.Should().Be(SaveSceneOutcome.Success);
        second.VersionCreated.Should().BeFalse();
        second.Scene!.Revision.Should().Be(1);
        store.Versions.Should().ContainSingle();
    }

    [Fact]
    public async Task Changing_content_bumps_revision_and_appends_a_snapshot()
    {
        var store = new FakeSceneStore();
        var handler = Handler(store, Leader());

        await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(1), null, null));
        var second = await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(2), null, 1));

        second.Scene!.Revision.Should().Be(2);
        store.Versions.Select(v => v.VersionNo).Should().Equal(1, 2);
    }

    [Fact]
    public async Task Stale_if_match_reports_a_conflict_without_writing()
    {
        var store = new FakeSceneStore();
        var handler = Handler(store, Leader());
        await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(1), null, null));

        var stale = await handler.HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(2), null, 5));

        stale.Outcome.Should().Be(SaveSceneOutcome.RevisionConflict);
        stale.CurrentRevision.Should().Be(1);
        store.SaveCount.Should().Be(1);
    }

    [Fact]
    public async Task A_leader_of_another_area_cannot_save()
    {
        var store = new FakeSceneStore();
        var otherLeader = new FakeCurrentUser
        {
            IsAuthenticated = true,
            Role = GrottoWorksRoles.Leader,
            ParishId = ParishId,
            UserId = Guid.NewGuid()
        };

        var action = () => Handler(store, otherLeader)
            .HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, Document(), null, null));

        var exception = await action.Should().ThrowAsync<DomainException>();
        exception.Which.Code.Should().Be("WORK_AREA_ACCESS_DENIED");
        exception.Which.StatusCode.Should().Be(403);
    }

    [Fact]
    public async Task Item_name_and_lock_are_persisted_without_changing_schema_version()
    {
        var store = new FakeSceneStore();
        var document = Document() with
        {
            Items =
            [
                new SceneItemDto(
                    "i1", "da-01", "fnd", [0, 0, 0], [0, 0, 0], [1, 1, 1], "Cột trụ chính", true)
            ]
        };

        var result = await Handler(store, Leader())
            .HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, 1, document, null, null));

        result.Outcome.Should().Be(SaveSceneOutcome.Success);
        result.Scene!.SchemaVersion.Should().Be(1);
        var items = result.Scene.Scene.Items!;
        items.Should().ContainSingle();
        items[0].Name.Should().Be("Cột trụ chính");
        items[0].Locked.Should().BeTrue();
    }

    [Theory]
    [InlineData("ITEM_IN_UNKNOWN_LAYER")]
    [InlineData("ZERO_SCALE")]
    [InlineData("UNSUPPORTED_SCHEMA")]
    [InlineData("EMPTY_ITEM_NAME")]
    public async Task Invalid_documents_are_rejected_with_422(string scenario)
    {
        var store = new FakeSceneStore();
        var document = scenario switch
        {
            "ITEM_IN_UNKNOWN_LAYER" => Document() with
            {
                Items = [new SceneItemDto("i1", "da-01", "missing", [0, 0, 0], [0, 0, 0], [1, 1, 1])]
            },
            "ZERO_SCALE" => Document() with
            {
                Items = [new SceneItemDto("i1", "da-01", "fnd", [0, 0, 0], [0, 0, 0], [0, 1, 1])]
            },
            "EMPTY_ITEM_NAME" => Document() with
            {
                Items = [new SceneItemDto("i1", "da-01", "fnd", [0, 0, 0], [0, 0, 0], [1, 1, 1], "   ")]
            },
            _ => Document() with { SchemaVersion = 99 }
        };

        var action = () => Handler(store, Leader())
            .HandleAsync(new SaveWorkAreaSceneCommand(WorkAreaId, document.SchemaVersion, document, null, null));

        var exception = await action.Should().ThrowAsync<DomainException>();
        exception.Which.StatusCode.Should().Be(422);
        store.SaveCount.Should().Be(0);
    }
}
