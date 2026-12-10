using FiestaLab.WorldManager;

namespace FiestaLab.ServerHost;

/// <summary>Existing one-session-at-a-time listener lifetime. A cancelled session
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
        while (!stop.IsCancellationRequested)
        {
            using var listeners = createListeners();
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
                // cancelling the server token. The next iteration owns new listeners.
                reportSessionFailure(ex);
            }
        }
    }
}
