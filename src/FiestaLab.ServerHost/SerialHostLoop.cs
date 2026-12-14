using FiestaLab.WorldManager;

namespace FiestaLab.ServerHost;

/// <summary>Permanent listeners for the host lifetime; session dispatch is still serial. A cancelled session
/// is not a request to stop the server. Listener creation failures propagate
/// instead of causing an immediate retry loop. Session cleanup remains with its owner.</summary>
public static class SerialHostLoop
{
    public static async Task RunAsync(Func<LocalGameListeners> createListeners,
        Func<LocalGameListeners, CancellationToken, Task> runSession,
        Action<Exception> reportSessionFailure, CancellationToken stop)
    {
        ArgumentNullException.ThrowIfNull(createListeners);
        ArgumentNullException.ThrowIfNull(runSession);
        ArgumentNullException.ThrowIfNull(reportSessionFailure);
        if (stop.IsCancellationRequested) return;
        using var listeners = createListeners();
        while (!stop.IsCancellationRequested)
        {
            try
            {
                await runSession(listeners, stop);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // In particular, a local deadline may cancel its session without
                // cancelling the server token. Keep the same listening endpoints.
                reportSessionFailure(ex);
            }
        }
    }
}
