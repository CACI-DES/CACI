using System;
using System.Collections.Generic;

namespace CACI.Auth.Shared;

public sealed class GoogleWorkspaceAuthOptions
{
    public const string SectionName = "GoogleWorkspace";

    public bool Enabled { get; set; }

    public string Domain { get; set; } = "caci.life";

    /// <summary>
    /// Optional path to the Google Service Account JSON file on disk.
    /// </summary>
    public string? ServiceAccountKeyPath { get; set; }

    /// <summary>
    /// Optional inline Google Service Account JSON (e.g. from environment variables or user secrets).
    /// Takes precedence over ServiceAccountKeyPath if both are provided.
    /// </summary>
    public string? ServiceAccountJson { get; set; }

    /// <summary>
    /// Google Workspace Super Admin email to impersonate via Domain-Wide Delegation.
    /// </summary>
    public string ImpersonatedAdminEmail { get; set; } = string.Empty;

    /// <summary>
    /// Maps Google Workspace Security Group emails (e.g. "hq-org-admins@caci.life")
    /// to one or more CACI ASP.NET Identity role names.
    /// </summary>
    public Dictionary<string, string[]> GroupRoleMap { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Optional fallback role when a Google user authenticates but matches no mapped security group
    /// (e.g. "PublicLearner" in CACI_Study).
    /// </summary>
    public string? FallbackRole { get; set; }
}
