using System;
using System.Threading;
using System.Threading.Tasks;
using CACI_Life.Core.Domain.Congregations;
using Dapper;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace CACI_Life.Features.Events;

public sealed class CalendarSettingsService(
    IDbConnectionFactory connectionFactory,
    IMemoryCache cache,
    ILogger<CalendarSettingsService> logger)
{
    public const string DefaultCalendarScriptUrl =
        "https://script.google.com/macros/s/AKfycbw36u9BI_FNBDISDi9LB7lxCC4J62PId6_5cKMm4DjoYEsykJ2T1ls57JuZlk9IojcZoQ/exec";

    public const string DefaultCalendarPublicParams = "mode=public";

    private const string CacheKey = "CACI_CalendarSettings";

    public async Task<string> GetPublicCalendarUrlAsync(CancellationToken cancellationToken = default)
    {
        var (baseUrl, publicParams) = await GetCalendarSettingsAsync(cancellationToken);
        return BuildPublicUrl(baseUrl, publicParams);
    }

    private async Task<(string BaseUrl, string PublicParams)> GetCalendarSettingsAsync(CancellationToken cancellationToken)
    {
        if (cache.TryGetValue(CacheKey, out (string BaseUrl, string PublicParams) cached) &&
            !string.IsNullOrWhiteSpace(cached.BaseUrl))
        {
            return cached;
        }

        try
        {
            using var conn = await connectionFactory.CreateOpenConnectionAsync(cancellationToken);
            var rows = (await conn.QueryAsync<(string Key, string? Value)>(
                new CommandDefinition(
                    "SELECT [Key], [Value] FROM EVENTS.SiteSettings WHERE [Key] IN ('CalendarScriptUrl', 'CalendarPublicParams')",
                    cancellationToken: cancellationToken))).ToList();

            var urlRow = rows.FirstOrDefault(r => string.Equals(r.Key, "CalendarScriptUrl", StringComparison.OrdinalIgnoreCase));
            var paramsRow = rows.FirstOrDefault(r => string.Equals(r.Key, "CalendarPublicParams", StringComparison.OrdinalIgnoreCase));

            var resolvedUrl = NormalizeBaseUrl(urlRow.Value);
            var hasParamsRow = rows.Any(r => string.Equals(r.Key, "CalendarPublicParams", StringComparison.OrdinalIgnoreCase));
            var resolvedParams = hasParamsRow
                ? (paramsRow.Value ?? string.Empty).Trim().TrimStart('?', '&')
                : DefaultCalendarPublicParams;

            var result = (resolvedUrl, resolvedParams);
            cache.Set(CacheKey, result, TimeSpan.FromSeconds(30));
            return result;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Unable to load Calendar settings from EVENTS.SiteSettings; falling back to default.");
            var fallback = (DefaultCalendarScriptUrl, DefaultCalendarPublicParams);
            cache.Set(CacheKey, fallback, TimeSpan.FromSeconds(15));
            return fallback;
        }
    }

    public static string NormalizeBaseUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultCalendarScriptUrl;
        }

        var trimmed = raw.Trim();
        if (!trimmed.Contains("://", StringComparison.Ordinal) && !trimmed.Contains('/', StringComparison.Ordinal))
        {
            return $"https://script.google.com/macros/s/{trimmed}/exec";
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            if (string.IsNullOrEmpty(uri.Query))
            {
                return trimmed;
            }

            var queryParts = uri.Query.TrimStart('?')
                .Split('&', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => !p.StartsWith("mode=", StringComparison.OrdinalIgnoreCase))
                .ToArray();

            var basePart = uri.GetLeftPart(UriPartial.Path);
            return queryParts.Length == 0 ? basePart : $"{basePart}?{string.Join("&", queryParts)}";
        }

        return trimmed;
    }

    public static string BuildPublicUrl(string baseUrl, string? publicParams = DefaultCalendarPublicParams)
    {
        var cleanBase = NormalizeBaseUrl(baseUrl);
        var cleanParams = (publicParams ?? string.Empty).Trim().TrimStart('?', '&');
        if (string.IsNullOrEmpty(cleanParams))
        {
            return cleanBase;
        }

        return cleanBase.Contains('?', StringComparison.Ordinal)
            ? $"{cleanBase}&{cleanParams}"
            : $"{cleanBase}?{cleanParams}";
    }
}
