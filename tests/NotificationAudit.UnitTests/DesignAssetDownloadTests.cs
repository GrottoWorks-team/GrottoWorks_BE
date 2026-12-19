using FluentAssertions;
using Microsoft.Extensions.Options;
using NotificationAudit.Application.Files;
using NotificationAudit.Domain.Files;
using Xunit;

namespace NotificationAudit.UnitTests;

/// <summary>
/// 03/12/2026: mẫu 3D trong catalog (purpose `DesignAsset`) do ADMIN tải lên nhưng mọi tài khoản đã đăng nhập
/// phải tải được qua presigned URL (trình dựng web + app TNV), trong khi file nghiệp vụ khác vẫn chỉ chủ sở hữu đọc.
/// </summary>
public sealed class DesignAssetDownloadTests
{
    private sealed class OtherUser : BuildingBlocks.Security.ICurrentUser
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsAuthenticated => true;
        public string Role => "VOLUNTEER";
        public Guid? ParishId => null;
        public Guid? CommunityId => null;
    }

    private static GetFileDownloadHandler Handler(FileFinalizationTests.Fixture fixture) =>
        new(new OtherUser(), fixture.Repository, fixture.Storage, Options.Create(new FileUploadOptions()));

    [Fact]
    public async Task Any_signed_in_user_can_download_a_design_asset()
    {
        var fixture = new FileFinalizationTests.Fixture("model/gltf-binary", 1540, FilePurpose.DesignAsset);
        fixture.File.Complete("completed/catalog", new string('b', 64), DateTimeOffset.UtcNow);

        var download = await Handler(fixture).HandleAsync(fixture.File.Id, default);

        download.DownloadUrl.Should().Be("https://storage.example/file");
        fixture.Storage.Downloaded.Should().Equal("completed/catalog");
    }

    [Fact]
    public async Task A_business_file_is_still_private_to_its_uploader()
    {
        var fixture = new FileFinalizationTests.Fixture("image/jpeg", 4, FilePurpose.ProgressEvidence);
        fixture.File.Complete("completed/evidence", new string('c', 64), DateTimeOffset.UtcNow);

        var act = () => Handler(fixture).HandleAsync(fixture.File.Id, default);

        (await act.Should().ThrowAsync<BuildingBlocks.Web.Exceptions.DomainException>())
            .Which.Code.Should().Be("FILE_NOT_FOUND");
    }
}
