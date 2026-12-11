using System.Reflection;
using System.Runtime.Loader;

namespace FiestaLab.Login;

/// <summary>Validates the response for one server-owned session. Never reuse an instance between peers.</summary>
public interface ISecurityAdmissionProvider
{
    ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default);
}

public sealed class StrictDenyAdmissionProvider : ISecurityAdmissionProvider
{
    public ValueTask<bool> ValidateSessionAsync(ReadOnlyMemory<byte> payload, CancellationToken ct = default) =>
        ValueTask.FromResult(false);
}

/// <summary>Loads trusted operator-supplied code, not a sandbox. Prepare once and create one provider per connection.</summary>
public sealed class ExternalAdmissionLoader
{
    public const string EnvironmentVariable = "FIESTALAB_ADMISSION_PLUGIN";
    private readonly ConstructorInfo? constructor;

    public ExternalAdmissionLoader() : this(Environment.GetEnvironmentVariable(EnvironmentVariable)) { }

    public ExternalAdmissionLoader(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        PluginContext? context = null;
        try
        {
            var fullPath = Path.GetFullPath(path);
            if (!string.Equals(Path.GetExtension(fullPath), ".dll", StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(fullPath))
                return;
            context = new PluginContext(fullPath);
            var contract = typeof(ISecurityAdmissionProvider);
            var candidates = context.LoadFromAssemblyPath(fullPath).GetExportedTypes()
                .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters &&
                    contract.IsAssignableFrom(type)).ToArray();
            if (candidates.Length == 1)
                constructor = candidates[0].GetConstructor(Type.EmptyTypes);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Invalid configuration must not enable an admission fallback or leak host paths.
        }
        finally
        {
            if (constructor is null) context?.Unload();
        }
    }

    public bool IsConfigured => constructor is not null;

    public ISecurityAdmissionProvider CreateProvider()
    {
        try
        {
            if (constructor?.Invoke(null) is ISecurityAdmissionProvider provider)
                return provider;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // Constructor failures are scoped to this connection.
        }
        return new StrictDenyAdmissionProvider();
    }

    private sealed class PluginContext(string path) : AssemblyLoadContext(isCollectible: true)
    {
        private readonly AssemblyDependencyResolver resolver = new(path);
        private static readonly Assembly Contract = typeof(ISecurityAdmissionProvider).Assembly;

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == Contract.GetName().Name)
                return Contract; // One type identity across the host and the plugin.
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
