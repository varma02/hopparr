using System.Text.Json;
using System.Text.Json.Nodes;
using Hopparr.Server.Alerts;

namespace Hopparr.Server.Api;

/// <summary>Which settings an admin can save.</summary>
public static class SettingsRules
{
    /// <summary>A century, which keeps the dates calculated from it valid.</summary>
    private const int MaxDenialDays = 36_500;

    private const int MaxMissingEpisodeDays = 365;

    /// <summary>The settings with some of them changed. What is not mentioned stays.</summary>
    /// <param name="changes">New values by the settings' names. Null is a value, too: it does not bring back the default.</param>
    /// <param name="json">Of the API.</param>
    /// <exception cref="ApiException">One of them does not exist or cannot have this value.</exception>
    public static ServerSettings Change(ServerSettings settings, JsonObject changes, JsonSerializerOptions json)
    {
        var merged = JsonSerializer.SerializeToNode(settings, json)!.AsObject();
        foreach (var (name, value) in changes)
        {
            if (!merged.ContainsKey(name)) throw new ApiException(ErrorCode.InvalidInput);
            merged[name] = value?.DeepClone();
        }
        try
        {
            var changed = merged.Deserialize<ServerSettings>(json)!;
            return IsValid(changed) ? changed : throw new ApiException(ErrorCode.InvalidInput);
        }
        catch (JsonException)
        {
            throw new ApiException(ErrorCode.InvalidInput);
        }
    }

    /// <exception cref="ApiException">One of the limits contradicts itself.</exception>
    public static void Check(RequestLimits limits)
    {
        if (!IsValid(limits.Movies) || !IsValid(limits.Series)) throw new ApiException(ErrorCode.InvalidInput);
    }

    private static bool IsValid(ServerSettings settings) =>
        settings.RetryHours >= 1
        && AlertText.Languages.Contains(settings.AlertLanguage)
        && settings.DenialDays is null or (>= 0 and <= MaxDenialDays)
        && settings.WatchablePercent is null or (>= 1 and <= 99)
        && settings.MissingEpisodeDays is >= 1 and <= MaxMissingEpisodeDays
        && IsValid(settings.Profile) && IsValid(settings.SeriesProfile)
        && IsValid(settings.GlobalLimit) && IsValid(settings.GlobalSeriesLimit);

    /// <summary>False for a profile that contradicts itself, so that some of its qualities could never match.</summary>
    private static bool IsValid(QualityProfile profile) =>
        profile.MinSeeders >= 0
        && profile.Qualities.DistinctBy(q => q.Quality).Count() == profile.Qualities.Count
        && profile.Qualities.All(q =>
            q.MinGiB is null or >= 0
            && q.MaxGiB is null or > 0
            && !(q.MinGiB > q.MaxGiB)
            && (q.LastResortGiB is null || q.LastResortGiB >= q.MaxGiB));

    private static bool IsValid(KindLimits limits) =>
        IsValid(limits.Global)
        && limits.Users.DistinctBy(l => l.UserId).Count() == limits.Users.Count
        && limits.Users.All(l => (l.Mode == UserLimitMode.Custom) == (l.Limit is not null) && IsValid(l.Limit));

    private static bool IsValid(RequestLimit? limit) => limit is null or { Count: >= 0, Days: >= 1 };
}
