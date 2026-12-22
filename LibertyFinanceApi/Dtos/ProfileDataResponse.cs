namespace LibertyFinanceApi.Dtos;

/// <summary>A profile with the lists asked for, by collection name ("accounts", "asset-history", ...).</summary>
public sealed record ProfileDataResponse(ProfileDto Profile, IReadOnlyDictionary<string, object> Collections);
