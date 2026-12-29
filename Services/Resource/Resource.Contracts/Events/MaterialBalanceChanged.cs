namespace Resource.Contracts.Events;

/// <summary>Absolute stock/requirement snapshot. Quantities retain the material's unit.</summary>
public sealed record MaterialBalanceChanged(Guid WorkAreaId, Guid SeasonId, Guid ParishId, Guid MaterialId,
    decimal RequiredQuantity, decimal ConfirmedAvailable, decimal Shortage, DateTimeOffset OccurredAt,
    string MaterialCode, string MaterialName, string Unit)
{
    public const string EventType = "material.balance.changed";
    public const int Version = 1;
}
