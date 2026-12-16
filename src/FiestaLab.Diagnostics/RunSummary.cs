using System.Globalization;
using System.Text;

namespace FiestaLab.Diagnostics;

// Single consumer only. Bounded aggregates, no retained payloads or unbounded
// list of packets. Dynamic coverage is observed opcodes, not static implementation %.
internal sealed class RunSummary
{
    private const int MaxGroups=4096,MaxMarkers=512,MaxIdentities=8192;
    private sealed record Signature(string Component,string Phase,ushort? Opcode,string Kind,string Reason);
    private sealed class Occurrence(Guid id)
    {internal long Count=1;internal Guid First=id,Last=id;}
    private readonly Dictionary<Signature,Occurrence> gaps=new();
    private readonly Dictionary<string,long> gapTotals=new(StringComparer.Ordinal);
    private readonly HashSet<Guid> connections=new(),sessions=new();
    private readonly HashSet<ushort> rx=new(),tx=new();
    private readonly List<DiagnosticEvent> markers=new();
    private long received,sent,overflow,markerOverflow,identityOverflow;
    internal static string SafeBuild(string? value)=>value is {Length:>0 and <=128}&&value.All(c=>
        char.IsAsciiLetterOrDigit(c)||c is '.' or '+' or '-')?value:"indetermine";
    internal void Observe(DiagnosticEvent e)
    {
        if(e.ConnectionId is Guid conn&&!connections.Contains(conn))
        {if(connections.Count<MaxIdentities)connections.Add(conn);else identityOverflow++;}
        if(e.SessionId is Guid session&&!sessions.Contains(session))
        {if(sessions.Count<MaxIdentities)sessions.Add(session);else identityOverflow++;}
        if(e.Message=="packet.received"){received++;if(e.Opcode is ushort op)rx.Add(op);}
        if(e.Message=="packet.write_completed"){sent++;if(e.Opcode is ushort op)tx.Add(op);}
        if(e.Message=="incident.marker")
        {if(markers.Count<MaxMarkers)markers.Add(e);else markerOverflow++;}
        if(e.GapKind is not {} kind)return;
        gapTotals[kind]=gapTotals.GetValueOrDefault(kind)+1;
        var key=new Signature(e.Component,e.Phase,e.Opcode,kind,e.ReasonCode??e.Outcome??e.Message);
        if(gaps.TryGetValue(key,out var prior)){prior.Count++;prior.Last=e.EventId;}
        else if(gaps.Count<MaxGroups)gaps.Add(key,new Occurrence(e.EventId));
        else overflow++;
    }

    internal async Task WriteAsync(string dir,Guid run,string build,TimeSpan elapsed,long written,long dropped,CancellationToken ct)
    {
        var md=new StringBuilder("# Fiesta Lab — synthèse du run\n\n");
        md.AppendLine($"- Run : `{run:N}`").AppendLine($"- Build : `{build}`")
          .AppendLine($"- Durée : {elapsed.TotalSeconds.ToString("F3",CultureInfo.InvariantCulture)} s")
          .AppendLine($"- Connexions / sessions observées : {connections.Count} / {sessions.Count}")
          .AppendLine($"- Événements écrits / perdus : {written} / {dropped}")
          .AppendLine($"- RX / TX canoniques : {received} / {sent}")
          .AppendLine($"- Opcodes RX / TX distincts : {rx.Count} / {tx.Count}")
          .AppendLine($"- Identifiés dans l'index NA2016 : RX {rx.Count(x=>NativeOpcodeNames.Find(x)!=null)}/{rx.Count}, TX {tx.Count(x=>NativeOpcodeNames.Find(x)!=null)}/{tx.Count}")
          .AppendLine($"- Agrégats non retenus (bornes mémoire) : signatures {overflow}, marqueurs {markerOverflow}, identités {identityOverflow}")
          .AppendLine($"- Référentiel natif : {NativeOpcodeNames.Count} opcodes issus des énumérations client NA2016.")
          .AppendLine("\nLes compteurs portent sur les traces conservées ; les opcodes vus ne mesurent pas la couverture statique du moteur. Un opcode absent des énumérations reste non identifié.\n")
          .AppendLine("## Catégories").AppendLine();
        foreach(var pair in gapTotals.OrderBy(x=>x.Key,StringComparer.Ordinal))md.AppendLine($"- {pair.Key} : {pair.Value}");
        md.AppendLine("\n## Principales signatures\n").AppendLine("| Composant | Phase | Opcode | Catégorie | Raison | Occurrences |")
            .AppendLine("|---|---|---|---|---|---:|");
        var sorted=gaps.OrderByDescending(x=>x.Value.Count).ThenBy(x=>x.Key.Component,StringComparer.Ordinal).ThenBy(x=>x.Key.Opcode).ToArray();
        foreach(var x in sorted.Take(40))
            md.AppendLine($"| {x.Key.Component} | {x.Key.Phase} | {Op(x.Key.Opcode)} | {x.Key.Kind} | {x.Key.Reason} | {x.Value.Count} |");
        md.AppendLine("\n## Marqueurs d'incident\n");
        foreach(var marker in markers)md.AppendLine($"- {marker.TimestampUtc} | carte {marker.MapId?.ToString(CultureInfo.InvariantCulture)??"-"} | session {marker.SessionId?.ToString("N")??"-"} | {marker.Note} | événement `{marker.EventId:N}`");
        var csv=new StringBuilder("component,phase,opcode,opcode_name,gap_kind,reason,count,first_event_id,last_event_id\n");
        foreach(var x in sorted.Where(x=>x.Key.Kind is "UNKNOWN_OPCODE" or "KNOWN_UNIMPLEMENTED" or "PARTIAL_SUPPORT" or "MISSING_DATA" or "IMPLEMENTATION_ERROR"))
        {
            var k=x.Key;var v=x.Value;
            csv.AppendLine(string.Join(",",new[]{k.Component,k.Phase,Op(k.Opcode),k.Opcode.HasValue?NativeOpcodeNames.Find(k.Opcode.Value)??"":"",
                k.Kind,k.Reason,v.Count.ToString(CultureInfo.InvariantCulture),v.First.ToString("N"),v.Last.ToString("N")}.Select(Quote)));
        }
        await File.WriteAllTextAsync(Path.Combine(dir,"run-summary.md"),md.ToString(),ct);
        await File.WriteAllTextAsync(Path.Combine(dir,"unsupported.csv"),csv.ToString(),ct);
    }
    private static string Op(ushort? opcode)=>opcode.HasValue?$"0x{opcode:X4}":"";
    private static string Quote(string s)=>"\""+s.Replace("\"","\"\"",StringComparison.Ordinal)+"\"";
}
