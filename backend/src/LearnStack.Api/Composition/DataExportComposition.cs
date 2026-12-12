using LearnStack.Api.Jobs;
using LearnStack.Application.DataProtection;
using LearnStack.Infrastructure.DataProtection;
using LearnStack.Modules.Audit.Infrastructure.DataRequests;
using LearnStack.Modules.Customization.Infrastructure.DataRequests;
using LearnStack.Modules.Education.Infrastructure.DataRequests;
using LearnStack.Modules.Tenancy.Infrastructure.DataRequests;
using LearnStack.SharedKernel.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LearnStack.Api.Composition;

/// <summary>
/// The composition root's half of subject data requests
/// (<see href="../../../../docs/decisions/0107-data-request-fulfillment-and-account-closure.md">ADR-0107 § 1, § 4</see>):
/// the bundle ceiling, the export key ring, its startup check and the participants of the modules that register
/// through this root. Identity's participant and artifact store come with its contextual foundation.
/// </summary>
internal static class DataExportComposition
{
    internal static IServiceCollection AddDataExportCustody(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        // Fail fast: an invalid ceiling refuses composition, and the key ring is checked before workers start.
        services.AddLearnStackUserDataProtection(DataExportOptions.FromSetting(configuration[DataExportOptions.MaxBytesKey]));
        services.TryAddSingleton<DataExportCipher>();
        services.TryAddSingleton<SubjectExportSigner>();
        services.TryAddScoped<IDataRequestExportWitness, DataRequestExportWitness>();
        services.AddHostedService<DataExportStartupService>();
        services.AddTenancyUserDataParticipant();
        services.AddCustomizationUserDataParticipant();
        services.AddEducationUserDataParticipant();
        services.AddAuditUserDataParticipant();
        return services;
    }
}

/// <summary>Validate artifact and witness custody before workers start.</summary>
internal sealed class DataExportStartupService(DataExportCipher cipher, SubjectExportSigner signer) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        // Construction validates both key sources and their separation.
        ArgumentNullException.ThrowIfNull(cipher);
        ArgumentNullException.ThrowIfNull(signer);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
