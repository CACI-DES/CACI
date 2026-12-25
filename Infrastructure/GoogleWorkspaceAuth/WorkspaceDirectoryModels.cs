using System.Collections.Generic;

namespace CACI.Auth.Shared;

public sealed class WorkspaceDirectoryResult
{
    public bool Success { get; init; }
    public string? ErrorMessage { get; init; }
    public string Email { get; init; } = string.Empty;
    public bool IsDomainAccount { get; init; }
    public bool ExistsInDomain { get; init; }
    public bool IsSuspended { get; init; }
    public string? FullName { get; init; }
    public IReadOnlyList<string> GroupEmails { get; init; } = [];
    public IReadOnlyList<string> MappedRoles { get; init; } = [];

    /// <summary>
    /// True if the user is not suspended and belongs to at least one mapped Workspace security group.
    /// </summary>
    public bool HasElevatedAccess => Success && !IsSuspended && MappedRoles.Count > 0;
}
