using System.Net.Sockets;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

namespace FiestaLab.ZoneAdmissionPluginFixture;

// Separate, test-only assembly. Never returns an admitted transport.
public sealed class RejectingZoneAdmissionFixture : IZoneAdmissionProvider
{
    public RejectingZoneAdmissionFixture()
    {
        if (AppContext.TryGetSwitch("FiestaLab.Tests.ZoneAdmission.ConstructorFailure", out bool fail) && fail)
            throw new InvalidOperationException("test-only constructor failure");
    }

    public ValueTask<FiestaConnection?> AuthenticateAsync(TcpClient peer, ZoneAdmissionContext expected,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (peer.Connected && expected.AccountId == 707 && expected.WorldNumber == 1 &&
            expected.CharacterId > 0 && expected.MapId > 0)
            AppContext.SetData("FiestaLab.Tests.ZoneAdmission.Invoked", true);
        if (AppContext.TryGetSwitch("FiestaLab.Tests.ZoneAdmission.ProviderFailure", out bool fail) && fail)
            throw new InvalidOperationException("test-only provider failure");
        return ValueTask.FromResult<FiestaConnection?>(null);
    }
}
