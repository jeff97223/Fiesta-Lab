using System.Collections.ObjectModel;

namespace FiestaLab.Diagnostics;

public enum DiagnosticLevel { Info, Warning, Error, Diagnostic }
public enum DiagnosticCategory { Lifecycle, Admission, Transport, Gameplay, Persistence, Diagnostics }
public enum DiagnosticComponent { ServerHost, LoginHost, Login, WorldManager, Zone, Diagnostics }
public enum DiagnosticSignal
{
    ProtocolVerified, ProtocolRefused, PreparationStarted, PreparationCompleted, PreparationFailed,
    ConfigurationRefused, AdmissionUnavailable, Listening, AutosaveFailed, SessionFailed,
    GameplayEnded, NetworkFailed, LoginSelectionEnded, LoginSessionCancelled, MapPrepared
}

public enum PreparationStage
{
    MapDiscovery, MapData, MapPopulation, PortalData, MapRuntime, PortalRuntime, WorldDirectory, RuntimeBuild, HostStartup
}

// Immutable envelope; only the collector may enqueue events. Data is copied
// into a read-only dictionary of approved scalar values before publication.
public sealed record DiagnosticEvent(
    int SchemaVersion, Guid RunId, int ProcessId, Guid EventId, long RunSequence,
    string TimestampUtc, long MonotonicElapsedUs, DiagnosticLevel Level,
    string Category, string Component, string Phase,
    Guid? ConnectionId, Guid? SessionId, long? CharacterRef, int? MapId, long? MapEpoch,
    ushort? Opcode, string? OpcodeName, int? PayloadLength, string? Outcome,
    string? ReasonCode, long? DurationUs, string Message, IReadOnlyDictionary<string, object?>? Data)
{
    internal bool QuietHumanLog {get;init;}
    public long? PacketIndex {get;init;}
    public int? LocalPort {get;init;}
    public Guid? TraceId {get;init;}
    public Guid? ParentEventId {get;init;}
    public string? GapKind {get;init;}
    public string? Note {get;init;}
    public string? MapName {get;init;}
    public string? ExceptionType {get;init;}
    public string? ExceptionMessage {get;init;}
}

internal static class DiagnosticPrivacy
{
    // Do not accept arbitrary string values, blobs, nested objects, or keys.
    // These are semantic counters, not a way to log credentials or payloads.
    private static readonly string[] AllowedKeys={"count","map_count","map_id","target_map_id","link_id","mobs_projected","npcs_projected","npcs_within_radius","npcs_catalog","character_id","local_port","timeout_seconds",
        "autosave_seconds","spawned","unplaced","declared_population",
        "map_tick","caster_handle","observer_handle","skill_id","skill_sequence","targets_selected","targets_excluded",
        "targets_eligible","targets_in_radius","sp_cost","sp_before","sp_after","cast_error","duration_us",
        "movement_history_age_ms","movement_history_window_ms","tcp_rtt_us","tcp_min_rtt_us","movement_server_x","movement_server_y","movement_from_x","movement_from_y","movement_goal_x","movement_goal_y",
        "persisted","accepted","written_events","dropped_events","purged_runs","purged_bytes","purge_errors",
        "retained_bytes","dropped_lifecycle","dropped_admission","dropped_transport","dropped_gameplay",
        "dropped_persistence","dropped_diagnostics"};
    internal static IReadOnlyDictionary<string, object?>? Filter(IReadOnlyDictionary<string, object?>? data)
    {
        if(data is null)return null;
        var safe=new Dictionary<string,object?>(StringComparer.Ordinal);
        foreach(var key in AllowedKeys)
        {
            if(!data.TryGetValue(key,out var value))continue;
            if(key is "persisted" or "accepted")
            {
                if(value is bool flag)safe.Add(key,flag);
            }
            else
            {
                long n=value switch {byte b=>b,ushort u=>u,int i=>i,uint u=>u,long l=>l,_=>-1};
                if(n>=0 && (key!="local_port"||n<=65535))safe.Add(key,n);
            }
        }
        return safe.Count==0?null:new ReadOnlyDictionary<string,object?>(safe);
    }
}
