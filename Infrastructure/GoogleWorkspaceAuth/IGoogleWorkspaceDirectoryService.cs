using System.Threading;
using System.Threading.Tasks;

namespace CACI.Auth.Shared;

public interface IGoogleWorkspaceDirectoryService
{
    /// <summary>
    /// True when Google Workspace integration is enabled and credentials are configured.
    /// </summary>
    bool IsConfigured { get; }

    /// <summary>
    /// Queries the Google Admin SDK Directory API for the user's status and security group memberships,
    /// and resolves matching CACI roles from <see cref="GoogleWorkspaceAuthOptions.GroupRoleMap"/>.
    /// </summary>
    Task<WorkspaceDirectoryResult> GetUserDirectoryInfoAsync(string email, CancellationToken cancellationToken = default);
}
