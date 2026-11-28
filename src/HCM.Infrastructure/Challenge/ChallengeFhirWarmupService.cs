using Hl7.Fhir.Model;
using Hl7.Fhir.Serialization;
using Microsoft.Extensions.Hosting;

namespace HCM.Infrastructure.Challenge;

/// <summary>
/// Warms up the Firely SDK's reflection-based model metadata in the background at
/// startup. Without this the first challenge request after a deploy took ~17 s
/// (measured 2026-11-28); afterwards requests take well under 1 s. No network I/O.
/// </summary>
public sealed class ChallengeFhirWarmupService : IHostedService
{
    /// <summary>Starts the warm-up without delaying application startup.</summary>
    public System.Threading.Tasks.Task StartAsync(CancellationToken cancellationToken)
    {
        _ = System.Threading.Tasks.Task.Run(() =>
        {
            // Touch the R4 model inspector and both serializer directions once
            _ = ModelInfo.ModelInspector;
            var json = new FhirJsonSerializer().SerializeToString(new Bundle { Type = Bundle.BundleType.Searchset, Entry = [new() { Resource = new Patient() }] });
            _ = FhirJsonDeserializer.RECOVERABLE.Deserialize<Bundle>(json);
        }, CancellationToken.None);
        return System.Threading.Tasks.Task.CompletedTask;
    }

    /// <summary>Nothing to stop.</summary>
    public System.Threading.Tasks.Task StopAsync(CancellationToken cancellationToken) => System.Threading.Tasks.Task.CompletedTask;
}
