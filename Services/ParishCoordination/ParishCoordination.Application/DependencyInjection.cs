using Microsoft.Extensions.DependencyInjection;
using ParishCoordination.Application.Communities.Commands.CreateCommunity;
using ParishCoordination.Application.Communities.Commands.UpdateCommunity;
using ParishCoordination.Application.Communities.Queries.GetCommunities;
using ParishCoordination.Application.Parishes.Commands.CreateParish;
using ParishCoordination.Application.Seasons.Queries.GetSeasons;
using ParishCoordination.Application.Seasons.Queries.GetSeason;
using ParishCoordination.Application.WorkAreas.Queries.GetWorkArea;
using ParishCoordination.Application.WorkAreas.Queries.GetWorkAreaProgress;
using ParishCoordination.Application.WorkAreas.Queries.ListWorkAreas;
using ParishCoordination.Application.WorkAreas.Commands.CreateWorkArea;
using ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaCommunity;
using ParishCoordination.Application.WorkAreas.Commands.AssignWorkAreaLeader;
using ParishCoordination.Application.WorkAreas.Commands.AssignMaterialOfficer;
using ParishCoordination.Application.WorkAreas.Commands.UpdateWorkArea;
using ParishCoordination.Application.WorkAreas.Commands.ConfirmNoWork;
using ParishCoordination.Application.WorkAreaCategories.Queries.ListWorkAreaCategories;
using ParishCoordination.Application.WorkAreaCategories.Commands.CreateWorkAreaCategory;
using ParishCoordination.Application.WorkAreaCategories.Commands.UpdateWorkAreaCategory;
using ParishCoordination.Application.Seasons.Commands.CreateSeason;
using ParishCoordination.Application.Seasons.Commands.CloneSeason;
using ParishCoordination.Application.Seasons.Commands.ActivateSeason;
using ParishCoordination.Application.Seasons.Commands.ArchiveSeason;
using ParishCoordination.Application.Seasons.Commands.CompleteSeason;
using ParishCoordination.Application.Seasons.Commands.SettleSeason;
using ParishCoordination.Application.Seasons.Commands.UpdateSeason;
using ParishCoordination.Application.Parishes.Commands.UpdateParish;
using ParishCoordination.Application.Parishes;
using ParishCoordination.Application.Parishes.Queries.GetParish;
using ParishCoordination.Application.Parishes.Queries.GetParishes;

namespace ParishCoordination.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<GetCommunitiesQueryHandler>();
        services.AddScoped<CreateCommunityCommandHandler>();
        services.AddScoped<UpdateCommunityCommandHandler>();
        services.AddScoped<CreateParishCommandHandler>();
        services.AddScoped<UpdateParishCommandHandler>();
        services.AddScoped<SaveParishMapCommandHandler>();
        services.AddScoped<GetParishMapQueryHandler>();
        services.AddScoped<GetParishQueryHandler>();
        services.AddScoped<GetParishesQueryHandler>();
        services.AddScoped<GetSeasonsQueryHandler>();
        services.AddScoped<GetSeasonQueryHandler>();
        services.AddScoped<ListWorkAreasQueryHandler>();
        services.AddScoped<GetWorkAreaQueryHandler>();
        services.AddScoped<GetWorkAreaProgressQueryHandler>();
        services.AddScoped<CreateWorkAreaCommandHandler>();
        services.AddScoped<AssignWorkAreaCommunityCommandHandler>();
        services.AddScoped<AssignWorkAreaLeaderCommandHandler>();
        services.AddScoped<AssignMaterialOfficerCommandHandler>();
        services.AddScoped<UpdateWorkAreaCommandHandler>();
        services.AddScoped<ConfirmNoWorkCommandHandler>();
        services.AddScoped<ParishCoordination.Application.WorkAreas.Scenes.GetWorkAreaSceneQueryHandler>();
        services.AddScoped<ParishCoordination.Application.WorkAreas.Scenes.SaveWorkAreaSceneCommandHandler>();
        services.AddScoped<ParishCoordination.Application.WorkAreas.Scenes.ListSceneVersionsQueryHandler>();
        services.AddScoped<ParishCoordination.Application.WorkAreas.Scenes.GetSceneVersionQueryHandler>();
        services.AddScoped<ParishCoordination.Application.DesignAssets.ListDesignAssetsQueryHandler>();
        services.AddScoped<ParishCoordination.Application.DesignAssets.CreateDesignAssetCommandHandler>();
        services.AddScoped<ParishCoordination.Application.DesignAssets.UpdateDesignAssetCommandHandler>();
        services.AddScoped<ParishCoordination.Application.DesignAssets.PublishDesignAssetCommandHandler>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.ListSceneTemplatesQueryHandler>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.GetSceneTemplateQueryHandler>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.CreateSceneTemplateCommandHandler>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.ChangeSceneTemplateStatusCommandHandler>();
        services.AddScoped<ParishCoordination.Application.SceneTemplates.RenameSceneTemplateCommandHandler>();
        services.AddScoped<CreateSeasonCommandHandler>();
        services.AddScoped<CloneSeasonCommandHandler>();
        services.AddScoped<ActivateSeasonCommandHandler>();
        services.AddScoped<ArchiveSeasonCommandHandler>();
        services.AddScoped<CompleteSeasonCommandHandler>();
        services.AddScoped<SettleSeasonCommandHandler>();
        services.AddScoped<UpdateSeasonCommandHandler>();
        services.AddScoped<ListWorkAreaCategoriesQueryHandler>();
        services.AddScoped<CreateWorkAreaCategoryCommandHandler>();
        services.AddScoped<UpdateWorkAreaCategoryCommandHandler>();

        return services;
    }
}
