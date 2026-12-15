using BuildingBlocks.Security;
using BuildingBlocks.Web.Exceptions;
using FluentAssertions;
using NotificationAudit.Application.Files;
using NotificationAudit.Domain.Files;
using Xunit;

namespace NotificationAudit.UnitTests;

/// <summary>
/// 03/12/2026: `GET /files/{id}/content` stream nội dung file qua gateway (trình dựng web + app TNV tải model
/// `.glb` mà không phụ thuộc CORS của bucket). Luật đọc phải giống `download-url`.
/// </summary>
public sealed class FileContentTests
{
    private sealed class OtherUser : ICurrentUser
    {
        public Guid UserId { get; } = Guid.NewGuid();
        public bool IsAuthenticated => true;
        public string Role => "VOLUNTEER";
        public Guid? ParishId => null;
        public Guid? CommunityId => null;
    }

    private static GetFileContentHandler Handler(FileFinalizationTests.Fixture fixture) =>
        new(new OtherUser(), fixture.Repository, fixture.Storage);

    [Fact]
    public async Task A_published_design_asset_can_be_streamed_by_any_signed_in_user()
    {
        var fixture = new FileFinalizationTests.Fixture("model/gltf-binary", 1540, FilePurpose.DesignAsset);
        fixture.Storage.Inspection = new(1540, "model/gltf-binary", "checksum", "model/gltf-binary");
        fixture.File.Complete("completed/catalog", new string('b', 64), DateTimeOffset.UtcNow);

        var (content, fileName) = await Handler(fixture).HandleAsync(fixture.File.Id, default);

        fileName.Should().Be(fixture.File.OriginalFileName);
        content.ContentType.Should().Be("model/gltf-binary");
        content.LengthBytes.Should().Be(1540);
        fixture.Storage.Downloaded.Should().Contain("completed/catalog");
    }

    [Fact]
    public async Task A_business_file_cannot_be_streamed_by_someone_else()
    {
        var fixture = new FileFinalizationTests.Fixture("image/jpeg", 4, FilePurpose.ProgressEvidence);
        fixture.File.Complete("completed/evidence", new string('c', 64), DateTimeOffset.UtcNow);

        var act = () => Handler(fixture).HandleAsync(fixture.File.Id, default);

        (await act.Should().ThrowAsync<DomainException>()).Which.Code.Should().Be("FILE_NOT_FOUND");
        fixture.Storage.Downloaded.Should().BeEmpty();
    }

    /// <summary>
    /// 07/12/2026: row `file_object` còn nhưng object đã mất khỏi bucket (seed giữ metadata, bucket bị dời/xoá).
    /// Phải là 404 (lỗi dữ liệu) chứ không phải 503 (storage sập) để FE hiện "file không tồn tại" thay vì thử lại.
    /// </summary>
    [Fact]
    public async Task A_file_whose_object_vanished_returns_not_found_not_storage_unavailable()
    {
        var fixture = new FileFinalizationTests.Fixture("model/gltf-binary", 1540, FilePurpose.DesignAsset);
        fixture.File.Complete("completed/catalog", new string('d', 64), DateTimeOffset.UtcNow);
        fixture.Storage.MissingObject = true;

        var act = () => Handler(fixture).HandleAsync(fixture.File.Id, default);

        var error = (await act.Should().ThrowAsync<DomainException>()).Which;
        error.Code.Should().Be("FILE_NOT_FOUND");
        error.StatusCode.Should().Be(404);
    }
}
