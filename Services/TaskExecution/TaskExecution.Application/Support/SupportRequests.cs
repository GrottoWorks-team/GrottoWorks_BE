using BuildingBlocks.Security;
using TaskExecution.Application.Scopes;
using TaskExecution.Application.Users;
using TaskExecution.Domain;
using TaskExecution.Domain.Support;

namespace TaskExecution.Application.Support;

public sealed record CreateSupportCommand(Guid SeasonId,Guid WorkAreaId,SupportType SupportType,string? Description,DateOnly? Deadline,
    IReadOnlyList<SupportPositionInput> Positions,IReadOnlyList<SupportMaterialInput> Materials);
public sealed record UpdateSupportCommand(Guid Id,SupportType? SupportType,bool ChangeDescription,string? Description,
    bool ChangeDeadline,DateOnly? Deadline,bool ChangePositions,IReadOnlyList<SupportPositionInput>? Positions,
    bool ChangeMaterials,IReadOnlyList<SupportMaterialInput>? Materials,int? ExpectedVersion);
public sealed record SupportSkillDto(Guid SkillId,string? RequiredSkillLevel);
public sealed record SupportPositionDto(Guid Id,string Name,int RequiredVolunteerCount,string? Note,IReadOnlyList<SupportSkillDto> Skills,Guid? TaskId=null);
public sealed record SupportMaterialDto(Guid Id,Guid MaterialId,decimal RequiredQuantity,string? Note,
    decimal ExternalReceivedQuantity = 0m);
public sealed record SupportRequestDto(Guid Id,Guid SeasonId,Guid WorkAreaId,Guid RequestedBy,SupportType SupportType,string? Description,
    DateOnly? Deadline,SupportRequestStatus Status,DateTimeOffset CreatedAt,DateTimeOffset? UpdatedAt,int Version,
    IReadOnlyList<SupportPositionDto> Positions,IReadOnlyList<SupportMaterialDto> Materials,IReadOnlyList<SupportResponseDto> Responses,
    Guid? ClosedBy=null,DateTimeOffset? ClosedAt=null,string? CloseReason=null)
{
    public static SupportRequestDto From(SupportRequest row)=>new(row.Id,row.SeasonId,row.WorkAreaId,row.RequestedBy,row.SupportType,
        row.Description,row.Deadline,row.Status,row.CreatedAt,row.UpdatedAt,row.Version,
        row.Positions.OrderBy(p=>p.Name).ThenBy(p=>p.Id).Select(p=>new SupportPositionDto(p.Id,p.Name,p.RequiredVolunteerCount,p.Note,
            p.Skills.OrderBy(s=>s.SkillId).Select(s=>new SupportSkillDto(s.SkillId,s.RequiredSkillLevel)).ToList(),p.TaskId)).ToList(),
        row.Materials.OrderBy(m=>m.MaterialId).Select(m=>new SupportMaterialDto(m.Id,m.MaterialId,m.RequiredQuantity,m.Note,m.ExternalReceivedQuantity)).ToList(),
        row.Responses.OrderBy(response=>response.CreatedAt).ThenBy(response=>response.Id).Select(SupportResponseDto.From).ToList(),row.ClosedBy,row.ClosedAt,row.CloseReason);
}

public interface ISupportRequestRepository
{
    Task<Guid?> FindRequestIdByMemberAsync(Guid memberId, CancellationToken cancellationToken);
    Task<T> InRequestTransactionAsync<T>(Guid requestId, Func<Task<T>> operation, CancellationToken cancellationToken);
    Task<IReadOnlyList<SupportPositionTask>> GetPositionTasksAsync(IReadOnlyCollection<Guid> taskIds, CancellationToken cancellationToken);
    Task<SupportRequest?> GetAsync(Guid id, bool tracked, CancellationToken cancellationToken);

    /// <summary>
    /// 03/12/2026: các yêu cầu vật tư đang mở của một khu/mùa — dùng để cộng quyên góp thực nhận
    /// (<c>contribution.receipt.confirmed</c>) vào nhu cầu của yêu cầu.
    /// </summary>
    Task<IReadOnlyList<SupportRequest>> GetOpenMaterialRequestsAsync(Guid workAreaId, Guid seasonId,
        CancellationToken cancellationToken);

    /// <summary>
    /// 03/12/2026: yêu cầu NHÂN LỰC đang mở có vị trí gắn đúng nhiệm vụ này — để phân công trực tiếp cũng được
    /// ghi nhận vào yêu cầu (không còn "đứng độc lập").
    /// </summary>
    Task<IReadOnlyList<SupportRequest>> GetOpenStaffingRequestsForTaskAsync(Guid taskId,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<SupportRequest>>([]);
    Task<(IReadOnlyList<SupportRequest> Items, long Total)> GetPageAsync(Guid? parishId, Guid? seasonId, Guid? workAreaId,
        SupportType? type, SupportRequestStatus? status, int page, int size, bool descending, CancellationToken cancellationToken);
    void Add(SupportRequest request);
    Task SaveAsync(CancellationToken cancellationToken);
    /// <summary>Offer vật tư đang `PENDING`, chưa được leader khu nguồn duyệt, thuộc các khu user đang làm leader.</summary>
    Task<IReadOnlyList<SupportSourceOffer>> GetPendingSourceOffersAsync(Guid leaderUserId, CancellationToken cancellationToken);
}

/// <summary>
/// 02/12/2026: liên kết nhiệm vụ ↔ yêu cầu hỗ trợ nhân lực. TNV khác cộng đoàn chỉ được đăng ký nhiệm vụ
/// khi khu đã phát hành yêu cầu hỗ trợ nhân lực cho chính nhiệm vụ đó.
/// </summary>
public interface ISupportTaskLink
{
    Task<bool> HasOpenStaffingPositionAsync(Guid taskId, CancellationToken cancellationToken);

    /// <summary>
    /// 03/12/2026: khu đang có yêu cầu hỗ trợ NHÂN LỰC đã phát hành (có vị trí gắn nhiệm vụ) — dùng để mở danh sách
    /// nhiệm vụ của khu đó cho TNV cộng đoàn khác; khớp luật `TASK_APPLICATION_OUTSIDE_AREA`.
    /// </summary>
    Task<bool> HasOpenStaffingForAreaAsync(Guid workAreaId, CancellationToken cancellationToken);
}

/// <summary>02/12/2026: một offer vật tư đang chờ leader khu NGUỒN duyệt chuyển kho.</summary>
public sealed record SupportSourceOffer(Guid RequestId, Guid ItemId, Guid SourceWorkAreaId, Guid TargetWorkAreaId,
    Guid MaterialId, decimal OfferedQuantity, string? Note, int Version, DateTimeOffset OfferedAt);

public sealed partial class SupportRequestService(ISupportRequestRepository repository,TaskScopeAccess scopes,ActiveUserAccess users,ICurrentUser user)
{
    public async Task<SupportRequestDto> UpdateAsync(UpdateSupportCommand command,CancellationToken ct=default)
    {
        var request=await repository.GetAsync(command.Id,true,ct)
            ?? throw DomainRuleException.NotFound("SUPPORT_REQUEST_NOT_FOUND","The support request does not exist.");
        var effectiveType=command.SupportType ?? request.SupportType;
        if (effectiveType==SupportType.Mixed)
            throw DomainRuleException.Validation("SUPPORT_TYPE_RETIRED",
                "The combined staffing-and-material request is retired; create a manpower request or a material request instead.");
        var (area, season)=effectiveType==SupportType.Staffing
            ? await scopes.GetWorkAreaForLeaderWriteAsync(request.WorkAreaId,ct)
            : await scopes.GetWorkAreaForMaterialOfficerWriteAsync(request.WorkAreaId,ct);
        TaskScopeAccess.EnsureSeasonOpen(season);
        await users.EnsureCallerAsync(area.ParishId,ct);
        request.Update(command.SupportType,command.ChangeDescription,command.Description,command.ChangeDeadline,command.Deadline,
            command.ChangePositions,command.Positions,command.ChangeMaterials,command.Materials,command.ExpectedVersion,DateTimeOffset.UtcNow);
        await repository.SaveAsync(ct);
        return SupportRequestDto.From(request);
    }

    public async Task<(IReadOnlyList<SupportRequestDto> Items,long Total)> ListAsync(Guid? seasonId,Guid? workAreaId,
        SupportType? type,SupportRequestStatus? status,int page,int size,bool descending,CancellationToken ct=default)
    {
        Guid? parishId=user.Role==GrottoWorksRoles.Admin ? null : user.ParishId;
        if (user.Role!=GrottoWorksRoles.Admin && !parishId.HasValue)
            throw DomainRuleException.Forbidden("PARISH_ACCESS_DENIED","A parish is required to list support requests.");
        if (workAreaId.HasValue) await scopes.GetWorkAreaForReadAsync(workAreaId.Value,ct);
        var result=await repository.GetPageAsync(parishId,seasonId,workAreaId,type,status,page,size,descending,ct);
        return (result.Items.Select(SupportRequestDto.From).ToList(),result.Total);
    }

    public async Task<SupportRequestDto> CreateAsync(CreateSupportCommand command,CancellationToken ct=default)
    {
        if (command.SupportType==SupportType.Mixed)
            throw DomainRuleException.Validation("SUPPORT_TYPE_RETIRED",
                "The combined staffing-and-material request is retired; create a manpower request or a material request instead.");
        var (area, season)=command.SupportType==SupportType.Staffing
            ? await scopes.GetWorkAreaForLeaderWriteAsync(command.WorkAreaId,ct)
            : await scopes.GetWorkAreaForMaterialOfficerWriteAsync(command.WorkAreaId,ct);
        TaskScopeAccess.EnsureSeasonOpen(season);
        await users.EnsureCallerAsync(area.ParishId,ct);
        if (area.SeasonId!=command.SeasonId)
            throw DomainRuleException.Validation("SUPPORT_SEASON_MISMATCH","The work area belongs to another season.");
        var request=SupportRequest.Create(command.SeasonId,command.WorkAreaId,user.UserId,command.SupportType,command.Description,
            command.Deadline,command.Positions,command.Materials,DateTimeOffset.UtcNow);
        repository.Add(request);await repository.SaveAsync(ct);
        return SupportRequestDto.From(request);
    }

    public async Task<SupportRequestDto> GetAsync(Guid id,CancellationToken ct=default)
    {
        var request=await repository.GetAsync(id,false,ct)
            ?? throw DomainRuleException.NotFound("SUPPORT_REQUEST_NOT_FOUND","The support request does not exist.");
        await scopes.GetWorkAreaForReadAsync(request.WorkAreaId,ct);
        return SupportRequestDto.From(request);
    }
}
