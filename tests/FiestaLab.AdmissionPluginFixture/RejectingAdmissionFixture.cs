using FiestaLab.Login;

namespace FiestaLab.AdmissionPluginFixture;

// A separately compiled fixture for the actual loader. It never grants admission.
public sealed class RejectingAdmissionFixture : ISecurityAdmissionProvider
{
    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default) =>
        ValueTask.FromResult(false);
}
