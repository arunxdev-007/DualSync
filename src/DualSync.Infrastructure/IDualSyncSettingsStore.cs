using DualSync.Core;

namespace DualSync.Infrastructure;

public interface IDualSyncSettingsStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AudioRoutingProfile>> GetProfilesAsync(CancellationToken cancellationToken = default);

    Task SaveProfileAsync(AudioRoutingProfile profile, CancellationToken cancellationToken = default);

    Task DeleteProfileAsync(Guid profileId, CancellationToken cancellationToken = default);

    Task<ApplicationSettings> GetApplicationSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveApplicationSettingsAsync(
        ApplicationSettings settings,
        CancellationToken cancellationToken = default);
}
