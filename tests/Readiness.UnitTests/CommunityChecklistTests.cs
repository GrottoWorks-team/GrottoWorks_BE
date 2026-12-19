using BuildingBlocks.Security;
using Readiness.Application.Checklists;
using Readiness.Application.Scope;
using Readiness.Application.Files;
using Readiness.Domain;
using Readiness.Domain.Checklists;
using Readiness.Domain.Scope;

namespace Readiness.UnitTests;

public sealed class CommunityChecklistTests
{
    private readonly Guid parish = Guid.NewGuid(), community = Guid.NewGuid(), season = Guid.NewGuid();
    private readonly FakeScopeStore scopes = new();
    private readonly FakeReadinessCheckStore checks = new();
    private FakeCurrentUser User(Guid? unit = null) => new(Guid.NewGuid(), GrottoWorksRoles.Community, parish, unit ?? community);
    private WorkAreaScope Area(Guid? unit, Guid? owner = null)
    {
        var area = WorkAreaScope.FromSnapshot(new(Guid.NewGuid(), season, owner ?? parish, "Area", WorkAreaStatus.ReadinessReview,
            SeasonStatus.Planning, unit, Guid.NewGuid(), Guid.NewGuid(), 1), DateTimeOffset.UtcNow);
        scopes.Add(area);
        return area;
    }
    private WorkAreaAccess Access(ICurrentUser user) => new(scopes, user);
    private async Task<ReadinessCheckDto> Create(WorkAreaScope area, ICurrentUser user) =>
        await new CreateReadinessCheckCommandHandler(Access(user), checks).HandleAsync(new(area.WorkAreaId, "Check", [new("Safety", null, true)]));

    [Fact]
    public async Task Coordinator_creates_reads_and_replaces_only_its_own_checklist()
    {
        var user = User(); var area = Area(community);
        var created = await Create(area, user);
        var handler = new ChecklistDefinitionHandler(new(checks, Access(user)), checks);
        (await handler.GetAsync(created.Id)).Id.Should().Be(created.Id);
        (await handler.ReplaceItemsAsync(new(created.Id, null, [new("Updated", null, true)]))).Items.Single().Name.Should().Be("Updated");
    }

    [Theory]
    [InlineData("other")]
    [InlineData("parish")]
    [InlineData("foreign")]
    [InlineData("missing")]
    public async Task Scope_denies_outside_unit_before_writing(string kind)
    {
        var area = Area(kind == "parish" ? null : kind == "other" ? Guid.NewGuid() : community, kind == "foreign" ? Guid.NewGuid() : null);
        var user = kind == "missing" ? new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, parish) : User();
        var action = () => Create(area, user);
        (await action.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.NotFound);
        checks.Checklists.Should().BeEmpty();
    }

    [Fact]
    public async Task Season_summary_excludes_other_communities_and_parish_areas()
    {
        var own = Area(community); Area(Guid.NewGuid()); Area(null);
        await Create(own, User());
        var summary = await new GetSeasonReadinessQueryHandler(Access(User()), scopes, checks).HandleAsync(season);
        summary.Areas.Should().ContainSingle().Which.WorkAreaId.Should().Be(own.WorkAreaId);
        var outsider = new FakeCurrentUser(Guid.NewGuid(), GrottoWorksRoles.Community, parish, Guid.NewGuid());
        (await new GetSeasonReadinessQueryHandler(Access(outsider), scopes, checks).HandleAsync(season)).Areas.Should().BeEmpty();
    }

    [Fact]
    public async Task Definition_stays_planning_only_and_archived_season_stays_read_only()
    {
        var area = Area(community); area.ApplySeasonStatus(SeasonStatus.Active, DateTimeOffset.UtcNow);
        var action = () => Create(area, User());
        (await action.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);
        area.ApplySeasonStatus(SeasonStatus.Archived, DateTimeOffset.UtcNow);
        (await action.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("SEASON_READ_ONLY");
    }

    [Fact]
    public async Task Coordinator_inspects_confirms_and_reopens_without_inheriting_leader_submit()
    {
        var user = User(); var area = Area(community); var created = await Create(area, user);
        area.ApplySeasonStatus(SeasonStatus.Active, DateTimeOffset.UtcNow);
        var loader = new ChecklistLoader(checks, Access(user));
        var inspection = new InspectionCommandHandler(loader, checks, new FakeTaskProjectionStore(), new FakeIntegrationEventPublisher(), user,
            new FakeFileVerifier(), new FakeCorrectiveTaskCreator(), new FakeUnitOfWork());
        var createTask = () => inspection.LinkCorrectiveTaskAsync(new(created.Id, created.Items[0].Id, null, null));
        (await createTask.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);
        await inspection.RecordResultAsync(new(created.Id, created.Items[0].Id, null, InspectionResult.Passed, null, []));
        var decision = new ReadinessDecisionHandler(loader, checks, new FakeIntegrationEventPublisher(), user, new FakeUnitOfWork(), new FakeTaskProjectionStore());
        (await decision.ConfirmAsync(new(created.Id, null))).Status.Should().Be(ChecklistStatus.Ready);
        (await decision.ReopenAsync(new(created.Id, null, "Review again"))).Status.Should().NotBe(ChecklistStatus.Ready);
        var submit = () => new SubmitChecklistForReviewCommandHandler(loader, checks).HandleAsync(new(created.Id, null));
        (await submit.Should().ThrowAsync<DomainRuleException>()).Which.Kind.Should().Be(DomainErrorKind.Forbidden);
    }

    [Fact]
    public async Task Another_coordinator_cannot_read_or_replace_existing_checklist()
    {
        var created = await Create(Area(community), User());
        var other = User(Guid.NewGuid());
        var handler = new ChecklistDefinitionHandler(new(checks, Access(other)), checks);
        var read = () => handler.GetAsync(created.Id);
        var edit = () => handler.ReplaceItemsAsync(new(created.Id, null, [new("No", null, true)]));
        (await read.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_NOT_FOUND");
        (await edit.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_NOT_FOUND");
    }

    [Fact]
    public async Task Evidence_download_requires_both_unit_access_and_the_items_file_reference()
    {
        var area = Area(community); var created = await Create(area, User());
        var file = Guid.NewGuid();
        checks.Checklists.Single().Items.Single().AttachEvidence([file]);
        var files = new DownloadStub();
        ReadinessEvidenceDownload Handler(FakeCurrentUser user) => new(new(checks, Access(user)), new FakeTaskProjectionStore(), user, files);
        (await Handler(User()).GetAsync(created.Id, created.Items[0].Id, file, default)).DownloadUrl.Should().Be("https://example.invalid/evidence");
        var foreign = () => Handler(User(Guid.NewGuid())).GetAsync(created.Id, created.Items[0].Id, file, default);
        (await foreign.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_NOT_FOUND");
        var unattached = () => Handler(User()).GetAsync(created.Id, created.Items[0].Id, Guid.NewGuid(), default);
        (await unattached.Should().ThrowAsync<DomainRuleException>()).Which.Code.Should().Be("READINESS_CHECK_NOT_FOUND");
        files.Calls.Should().Be(1);
    }

    private sealed class DownloadStub : IRecordFileDownload
    {
        public int Calls { get; private set; }
        public Task<RecordFileDownload> GetAsync(Guid fileId, Guid referenceId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new RecordFileDownload("https://example.invalid/evidence", DateTimeOffset.UtcNow.AddMinutes(1)));
        }
    }
}
