using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CACI.Auth.Shared;

public sealed class GoogleWorkspaceDirectoryService : IGoogleWorkspaceDirectoryService
{
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string DirectoryBaseUrl = "https://admin.googleapis.com/admin/directory/v1";
    private const string Scopes =
        "https://www.googleapis.com/auth/admin.directory.group.readonly " +
        "https://www.googleapis.com/auth/admin.directory.user.readonly";

    private readonly IOptionsMonitor<GoogleWorkspaceAuthOptions> _optionsMonitor;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly ILogger<GoogleWorkspaceDirectoryService> _logger;
    private readonly SemaphoreSlim _tokenLock = new(1, 1);

    private string? _cachedAccessToken;
    private DateTimeOffset _tokenExpiresAtUtc = DateTimeOffset.MinValue;

    public GoogleWorkspaceDirectoryService(
        IOptionsMonitor<GoogleWorkspaceAuthOptions> optionsMonitor,
        IHttpClientFactory httpClientFactory,
        ILogger<GoogleWorkspaceDirectoryService> logger)
    {
        _optionsMonitor = optionsMonitor;
        _httpClientFactory = httpClientFactory;
        _logger = logger;
    }

    public bool IsConfigured
    {
        get
        {
            var opts = _optionsMonitor.CurrentValue;
            if (!opts.Enabled || string.IsNullOrWhiteSpace(opts.ImpersonatedAdminEmail))
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(opts.ServiceAccountJson) ||
                   (!string.IsNullOrWhiteSpace(opts.ServiceAccountKeyPath) && File.Exists(opts.ServiceAccountKeyPath));
        }
    }

    public async Task<WorkspaceDirectoryResult> GetUserDirectoryInfoAsync(string email, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return new WorkspaceDirectoryResult
            {
                Success = false,
                ErrorMessage = "Email is required."
            };
        }

        var normalizedEmail = email.Trim();
        var opts = _optionsMonitor.CurrentValue;

        if (!IsConfigured)
        {
            return new WorkspaceDirectoryResult
            {
                Success = false,
                Email = normalizedEmail,
                ErrorMessage = "Google Workspace Directory integration is not enabled or configured."
            };
        }

        try
        {
            var accessToken = await GetAccessTokenAsync(opts, cancellationToken);
            var http = _httpClientFactory.CreateClient(nameof(GoogleWorkspaceDirectoryService));

            var isDomainAccount = !string.IsNullOrWhiteSpace(opts.Domain) &&
                                  normalizedEmail.EndsWith("@" + opts.Domain.Trim(), StringComparison.OrdinalIgnoreCase);

            var existsInDomain = false;
            var isSuspended = false;
            string? fullName = null;

            // Only domain accounts exist in /users/{email}; external @gmail.com group members return 404 here.
            if (isDomainAccount)
            {
                using var userReq = new HttpRequestMessage(
                    HttpMethod.Get,
                    $"{DirectoryBaseUrl}/users/{Uri.EscapeDataString(normalizedEmail)}");
                userReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

                using var userResp = await http.SendAsync(userReq, cancellationToken);
                if (userResp.IsSuccessStatusCode)
                {
                    existsInDomain = true;
                    var userJson = await userResp.Content.ReadAsStringAsync(cancellationToken);
                    using var userDoc = JsonDocument.Parse(userJson);
                    var root = userDoc.RootElement;

                    if (root.TryGetProperty("suspended", out var suspProp) && suspProp.ValueKind == JsonValueKind.True)
                    {
                        isSuspended = true;
                    }

                    if (root.TryGetProperty("name", out var nameObj) &&
                        nameObj.TryGetProperty("fullName", out var fullNameProp))
                    {
                        fullName = fullNameProp.GetString();
                    }
                }
                else if (userResp.StatusCode != HttpStatusCode.NotFound)
                {
                    var errBody = await userResp.Content.ReadAsStringAsync(cancellationToken);
                    _logger.LogWarning("Google Directory user lookup failed for {Email} ({Status}): {Body}",
                        normalizedEmail, (int)userResp.StatusCode, errBody);
                }
            }

            if (isSuspended)
            {
                return new WorkspaceDirectoryResult
                {
                    Success = true,
                    Email = normalizedEmail,
                    IsDomainAccount = isDomainAccount,
                    ExistsInDomain = existsInDomain,
                    IsSuspended = true,
                    FullName = fullName,
                    GroupEmails = [],
                    MappedRoles = []
                };
            }

            var groupEmails = await FetchUserGroupsAsync(http, accessToken, normalizedEmail, cancellationToken);
            var mappedRoles = ResolveRoles(groupEmails, opts.GroupRoleMap);

            return new WorkspaceDirectoryResult
            {
                Success = true,
                Email = normalizedEmail,
                IsDomainAccount = isDomainAccount,
                ExistsInDomain = existsInDomain,
                IsSuspended = false,
                FullName = fullName,
                GroupEmails = groupEmails,
                MappedRoles = mappedRoles
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to query Google Workspace Directory for {Email}", normalizedEmail);
            return new WorkspaceDirectoryResult
            {
                Success = false,
                Email = normalizedEmail,
                ErrorMessage = ex.Message
            };
        }
    }

    private async Task<List<string>> FetchUserGroupsAsync(
        HttpClient http,
        string accessToken,
        string email,
        CancellationToken cancellationToken)
    {
        var results = new List<string>();
        string? pageToken = null;

        do
        {
            var url = $"{DirectoryBaseUrl}/groups?userKey={Uri.EscapeDataString(email)}";
            if (!string.IsNullOrEmpty(pageToken))
            {
                url += $"&pageToken={Uri.EscapeDataString(pageToken)}";
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

            using var resp = await http.SendAsync(req, cancellationToken);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken);

            if (!resp.IsSuccessStatusCode)
            {
                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    // External Google user not in any domain group
                    break;
                }

                throw new InvalidOperationException($"Google Directory groups query failed ({(int)resp.StatusCode}): {body}");
            }

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("groups", out var groupsArr) && groupsArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in groupsArr.EnumerateArray())
                {
                    if (item.TryGetProperty("email", out var emailProp))
                    {
                        var groupEmail = emailProp.GetString();
                        if (!string.IsNullOrWhiteSpace(groupEmail))
                        {
                            results.Add(groupEmail.Trim());
                        }
                    }
                }
            }

            pageToken = doc.RootElement.TryGetProperty("nextPageToken", out var nextProp)
                ? nextProp.GetString()
                : null;
        }
        while (!string.IsNullOrEmpty(pageToken));

        return results;
    }

    private static List<string> ResolveRoles(
        IReadOnlyList<string> groupEmails,
        Dictionary<string, string[]> groupRoleMap)
    {
        if (groupEmails.Count == 0 || groupRoleMap.Count == 0)
        {
            return [];
        }

        // Build case-insensitive lookup in case configuration binder used default comparer
        var lookup = new Dictionary<string, string[]>(groupRoleMap, StringComparer.OrdinalIgnoreCase);
        var roles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var groupEmail in groupEmails)
        {
            if (lookup.TryGetValue(groupEmail, out var mapped))
            {
                foreach (var role in mapped)
                {
                    if (!string.IsNullOrWhiteSpace(role))
                    {
                        roles.Add(role.Trim());
                    }
                }
            }
        }

        return roles.ToList();
    }

    private async Task<string> GetAccessTokenAsync(GoogleWorkspaceAuthOptions opts, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(_cachedAccessToken) && DateTimeOffset.UtcNow < _tokenExpiresAtUtc)
        {
            return _cachedAccessToken;
        }

        await _tokenLock.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrEmpty(_cachedAccessToken) && DateTimeOffset.UtcNow < _tokenExpiresAtUtc)
            {
                return _cachedAccessToken;
            }

            var serviceAccountJson = !string.IsNullOrWhiteSpace(opts.ServiceAccountJson)
                ? opts.ServiceAccountJson
                : await File.ReadAllTextAsync(opts.ServiceAccountKeyPath!, cancellationToken);

            using var keyDoc = JsonDocument.Parse(serviceAccountJson);
            var clientEmail = keyDoc.RootElement.GetProperty("client_email").GetString()
                ?? throw new InvalidOperationException("Service account JSON missing 'client_email'.");
            var privateKeyPem = keyDoc.RootElement.GetProperty("private_key").GetString()
                ?? throw new InvalidOperationException("Service account JSON missing 'private_key'.");

            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var headerJson = JsonSerializer.Serialize(new { alg = "RS256", typ = "JWT" });
            var payloadJson = JsonSerializer.Serialize(new
            {
                iss = clientEmail,
                sub = opts.ImpersonatedAdminEmail.Trim(),
                scope = Scopes,
                aud = TokenEndpoint,
                iat = now,
                exp = now + 3600
            });

            var unsignedToken = $"{Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson))}.{Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson))}";
            using var rsa = RSA.Create();
            rsa.ImportFromPem(privateKeyPem);
            var signature = rsa.SignData(Encoding.UTF8.GetBytes(unsignedToken), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            var jwt = $"{unsignedToken}.{Base64UrlEncode(signature)}";

            var http = _httpClientFactory.CreateClient(nameof(GoogleWorkspaceDirectoryService));
            using var tokenResp = await http.PostAsync(TokenEndpoint, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:jwt-bearer",
                ["assertion"] = jwt
            }), cancellationToken);

            var tokenBody = await tokenResp.Content.ReadAsStringAsync(cancellationToken);
            if (!tokenResp.IsSuccessStatusCode)
            {
                throw new InvalidOperationException($"Google OAuth2 token exchange failed ({(int)tokenResp.StatusCode}): {tokenBody}");
            }

            using var tokenDoc = JsonDocument.Parse(tokenBody);
            var accessToken = tokenDoc.RootElement.GetProperty("access_token").GetString()
                ?? throw new InvalidOperationException("Google OAuth2 response missing 'access_token'.");
            var expiresIn = tokenDoc.RootElement.TryGetProperty("expires_in", out var expProp)
                ? expProp.GetInt32()
                : 3600;

            _cachedAccessToken = accessToken;
            _tokenExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(Math.Max(60, expiresIn - 120));

            return _cachedAccessToken;
        }
        finally
        {
            _tokenLock.Release();
        }
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
