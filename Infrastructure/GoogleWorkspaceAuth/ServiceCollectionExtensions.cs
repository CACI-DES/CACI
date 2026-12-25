using CACI.Auth.Shared;
using Microsoft.Extensions.Configuration;

namespace Microsoft.Extensions.DependencyInjection;

public static class CaciAuthSharedServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="GoogleWorkspaceAuthOptions"/> and <see cref="IGoogleWorkspaceDirectoryService"/>
    /// using the "GoogleWorkspace" configuration section.
    /// </summary>
    public static IServiceCollection AddCaciGoogleWorkspaceAuth(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<GoogleWorkspaceAuthOptions>(
            configuration.GetSection(GoogleWorkspaceAuthOptions.SectionName));
        services.AddHttpClient(nameof(GoogleWorkspaceDirectoryService));
        services.AddSingleton<IGoogleWorkspaceDirectoryService, GoogleWorkspaceDirectoryService>();
        return services;
    }
}
