using System.Net.Sockets;
using System.Reflection;
using System.Runtime.Loader;
using FiestaLab.WorldManager;
using FiestaLibReloaded.Networking;

namespace FiestaLab.ServerHost;

/// <summary>Loads trusted operator-supplied code, not a sandbox or an authenticator.</summary>
public sealed class ExternalZoneAdmissionLoader
{
    public const string EnvironmentVariable = "FIESTALAB_ZONE_ADMISSION_PLUGIN";
    public const string ClosedMessage = "Admission Zone fermee : authentification independante non configuree.";
    private readonly ConstructorInfo? constructor;

    public ExternalZoneAdmissionLoader() : this(Environment.GetEnvironmentVariable(EnvironmentVariable)) { }

    public ExternalZoneAdmissionLoader(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        PluginContext? context = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(fullPath)) return;
            context = new PluginContext(fullPath);
            var contract = typeof(IZoneAdmissionProvider);
            var candidates = context.LoadFromAssemblyPath(fullPath).GetExportedTypes()
                .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters &&
                    contract.IsAssignableFrom(type)).ToArray();
            if (candidates.Length == 1)
                constructor = candidates[0].GetConstructor(Type.EmptyTypes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // No fallback and no plugin paths or exception text in logs.
        }
        finally
        {
            if (constructor is null) context?.Unload();
        }
    }

    // Configuration shape only; this does not verify the provider's security implementation.
    public bool IsConfigured => constructor is not null;

    public IZoneAdmissionProvider? CreateProvider()
    {
        try { return constructor?.Invoke(null) as IZoneAdmissionProvider; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
    }

    public async ValueTask<FiestaConnection?> AdmitAsync(TcpClient peer, WorldLobbyEntry lobby,
        CancellationToken ct, Action<string>? report = null)
    {
        ArgumentNullException.ThrowIfNull(peer);
        ArgumentNullException.ThrowIfNull(lobby);
        ct.ThrowIfCancellationRequested();
        var provider = CreateProvider();
        if (provider is null)
        {
            if (IsConfigured) Report(report, ClosedMessage);
            return null;
        }

        // Give the external authenticator only an immutable expected identity,
        // never the mutable lobby session or authority to change the reservation.
        var expected = new ZoneAdmissionContext(lobby.Session.AccountId, lobby.Session.WorldNumber,
            lobby.Reservation.CharacterId, lobby.Reservation.MapId);
        FiestaConnection? transport = null;
        try
        {
            ct.ThrowIfCancellationRequested();
            transport = await provider.AuthenticateAsync(peer, expected, ct);
            ct.ThrowIfCancellationRequested();
            return transport;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            try { transport?.Dispose(); }
            catch (Exception cleanup) when (cleanup is not OutOfMemoryException) { }
            ct.ThrowIfCancellationRequested();
            Report(report, "Admission Zone refusee : fournisseur en erreur.");
            return null;
        }
    }

    private static void Report(Action<string>? report, string message)
    {
        try { report?.Invoke(message); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
    }

    private sealed class PluginContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver resolver = new(path);
        private static readonly Assembly Contract = typeof(IZoneAdmissionProvider).Assembly;
        private static readonly Assembly Transport = typeof(FiestaConnection).Assembly;

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == Contract.GetName().Name) return Contract;
            if (name.Name == Transport.GetName().Name) return Transport;
            var resolved = resolver.ResolveAssemblyToPath(name);
            return resolved is null ? null : LoadFromAssemblyPath(resolved);
        }

        protected override nint LoadUnmanagedDll(string name)
        {
            var resolved = resolver.ResolveUnmanagedDllToPath(name);
            return resolved is null ? 0 : LoadUnmanagedDllFromPath(resolved);
        }
    }
}
