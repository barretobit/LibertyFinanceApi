namespace LibertyFinanceApi.Monitoring;

/// <summary>
/// Where a request came from, by its Origin header: browsers add it to every call a website makes to
/// the API, and no website can change it. A program can send any Origin it likes, so 'LibertyFinance'
/// is certain for browsers only.
/// </summary>
public static class RequestSource
{
    /// <summary>A website of Cors:AllowedOrigins.</summary>
    public const string LibertyFinance = "LibertyFinance";

    /// <summary>Another website. The browser does not let it read the answer.</summary>
    public const string OtherWebsite = "Other website";

    /// <summary>A program, a bot, or somebody who opened the address in a browser.</summary>
    public const string NoWebsite = "No website";

    public static string Of(string? origin, IReadOnlyCollection<string> allowedOrigins) =>
        string.IsNullOrEmpty(origin) ? NoWebsite
        : allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase) ? LibertyFinance
        : OtherWebsite;
}
