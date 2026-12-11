#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;

namespace CACI_Life.Features.Communication.Services;

public sealed record SpamCheckRequest(
    string? FullName,
    string? Email,
    string? MessageBody,
    string? HoneypotPrimary,
    string? HoneypotSecondary,
    long FormLoadedUtcTicks,
    string FormName
);

public sealed record SpamCheckResult(
    bool IsBlocked,
    bool IsRateLimited,
    string? Reason
)
{
    public static SpamCheckResult Clean() => new(false, false, null);
    public static SpamCheckResult Spam(string reason) => new(true, false, reason);
    public static SpamCheckResult RateLimited(string reason) => new(true, true, reason);
}

public interface IContactSpamGuard
{
    SpamCheckResult Evaluate(SpamCheckRequest request);
}

public sealed partial class ContactSpamGuard(
    IMemoryCache memoryCache,
    IHttpContextAccessor httpContextAccessor,
    ILogger<ContactSpamGuard> logger) : IContactSpamGuard
{
    private static readonly TimeSpan MinFillDuration = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan MaxFormAge = TimeSpan.FromHours(12);
    private static readonly TimeSpan BurstCooldown = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(15);
    private const int MaxSubmissionsPerWindow = 3;

    private static readonly string[] BlockedNames =
    [
        "roberttrons",
        "eric jones",
        "cryto",
        "seo expert"
    ];

    private static readonly string[] SpamPhrases =
    [
        "seo services", "backlinks", "guest post", "web traffic", "increase your traffic",
        "google ranking", "first page of google", "rank #1", "domain authority",
        "marketing agency", "lead generation", "buy followers", "social media growth",
        "crypto", "bitcoin", "forex", "casino", "viagra", "cialis", "escort",
        "whatsapp", "telegram", "t.me/", "wa.me/", "bit.ly/", "tinyurl.com/",
        "click here to unsubscribe", "unsubscribe here", "adult dating", "essay writing"
    ];

    [GeneratedRegex(@"https?://|www\.", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex UrlRegex();

    [GeneratedRegex(@"<a\s+href|\[url=|\[link=", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex LinkMarkupRegex();

    [GeneratedRegex(@"[bcdfghjklmnpqrstvwxyz]{8,}", RegexOptions.IgnoreCase | RegexOptions.Compiled)]
    private static partial Regex ConsonantsGibberishRegex();

    public SpamCheckResult Evaluate(SpamCheckRequest request)
    {
        var clientIp = GetClientIp();

        // 1. Stealth Honeypot check
        if (!string.IsNullOrWhiteSpace(request.HoneypotPrimary) || !string.IsNullOrWhiteSpace(request.HoneypotSecondary))
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: honeypot triggered.", request.FormName, clientIp);
            return SpamCheckResult.Spam("Honeypot triggered");
        }

        // 2. Minimum form fill-time check (bots submit almost instantly)
        if (request.FormLoadedUtcTicks > 0)
        {
            var elapsed = DateTime.UtcNow - new DateTime(request.FormLoadedUtcTicks, DateTimeKind.Utc);
            if (elapsed < MinFillDuration)
            {
                logger.LogWarning("Spam blocked [{Form}] from {Ip}: submitted too fast ({ElapsedMs}ms).",
                    request.FormName, clientIp, (int)elapsed.TotalMilliseconds);
                return SpamCheckResult.Spam("Submitted too fast");
            }

            if (elapsed > MaxFormAge)
            {
                logger.LogWarning("Spam blocked [{Form}] from {Ip}: stale form token ({Hours:F1}h).",
                    request.FormName, clientIp, elapsed.TotalHours);
                return SpamCheckResult.Spam("Stale form token");
            }
        }

        // 3. Known spammer names & content pattern checks
        var name = (request.FullName ?? string.Empty).Trim();
        var body = (request.MessageBody ?? string.Empty).Trim();
        var combined = $"{name} {body}";

        if (BlockedNames.Any(b => name.Contains(b, StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: blocked sender name '{Name}'.", request.FormName, clientIp, name);
            return SpamCheckResult.Spam("Blocked sender name");
        }

        if (UrlRegex().IsMatch(name))
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: URL in name field.", request.FormName, clientIp);
            return SpamCheckResult.Spam("URL in name field");
        }

        if (LinkMarkupRegex().IsMatch(combined))
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: HTML/BBCode link markup detected.", request.FormName, clientIp);
            return SpamCheckResult.Spam("Link markup detected");
        }

        if (UrlRegex().Matches(body).Count >= 2)
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: multiple URLs in message.", request.FormName, clientIp);
            return SpamCheckResult.Spam("Multiple URLs in message");
        }

        var matchedPhrase = SpamPhrases.FirstOrDefault(p => combined.Contains(p, StringComparison.OrdinalIgnoreCase));
        if (matchedPhrase != null)
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: matched spam phrase '{Phrase}'.", request.FormName, clientIp, matchedPhrase);
            return SpamCheckResult.Spam($"Matched spam phrase: {matchedPhrase}");
        }

        if (name.Length >= 10 && !name.Contains(' ') && ConsonantsGibberishRegex().IsMatch(name))
        {
            logger.LogWarning("Spam blocked [{Form}] from {Ip}: gibberish name '{Name}'.", request.FormName, clientIp, name);
            return SpamCheckResult.Spam("Gibberish name");
        }

        // 4. Per-IP Rate Limiting (burst + sliding window)
        var cacheKey = $"contact_rate:{clientIp}";
        var now = DateTime.UtcNow;

        lock (GetIpLock(clientIp))
        {
            var timestamps = memoryCache.GetOrCreate(cacheKey, entry =>
            {
                entry.SlidingExpiration = RateWindow;
                return new List<DateTime>();
            })!;

            timestamps.RemoveAll(t => now - t > RateWindow);

            if (timestamps.Count > 0 && now - timestamps[^1] < BurstCooldown)
            {
                logger.LogWarning("Rate limit triggered [{Form}] from {Ip}: burst cooldown.", request.FormName, clientIp);
                return SpamCheckResult.RateLimited("Please wait a moment before sending another message.");
            }

            if (timestamps.Count >= MaxSubmissionsPerWindow)
            {
                logger.LogWarning("Rate limit triggered [{Form}] from {Ip}: {Count} submissions in 15m.", request.FormName, clientIp, timestamps.Count);
                return SpamCheckResult.RateLimited("You have sent several messages recently. Please wait 15 minutes before trying again.");
            }

            timestamps.Add(now);
        }

        return SpamCheckResult.Clean();
    }

    private string GetClientIp()
    {
        var context = httpContextAccessor.HttpContext;
        if (context == null) return "unknown";

        var cfIp = context.Request.Headers["CF-Connecting-IP"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(cfIp)) return cfIp.Trim();

        var forwarded = context.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var first = forwarded.Split(',', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim();
            if (!string.IsNullOrWhiteSpace(first)) return first;
        }

        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }

    private object GetIpLock(string ip)
    {
        return memoryCache.GetOrCreate($"contact_rate_lock:{ip}", entry =>
        {
            entry.SlidingExpiration = TimeSpan.FromMinutes(20);
            return new object();
        })!;
    }
}
