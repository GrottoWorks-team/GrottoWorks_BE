using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc;
using ParishCoordination.Application.WorkAreas.Scenes;

namespace ParishCoordination.Api.Requests;

/// <summary>
/// 02/12/2026 (3D phase B): body `PUT /api/v1/work-areas/{id}/design-scene`.
/// `scene` là tài liệu bố cục (layers + items); model `.glb` không gửi kèm, chỉ có `assetId`.
/// </summary>
public sealed class SaveSceneRequest : IValidatableObject
{
    public SceneDocumentDto? Scene { get; init; }

    /// <summary>Ghi chú cho phiên bản (vd "Chốt phương án trước khi thi công").</summary>
    [StringLength(500)]
    public string? Note { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Scene is null)
        {
            yield return new ValidationResult("A scene document is required.", [nameof(Scene)]);
        }
    }
}
