namespace FiestaLab.Diagnostics;

internal static class PreparationException
{
    internal static (string Type,string Message) Describe(Exception error)
    {
        // Exact allowlisted templates can be extended as trusted producers
        // are reviewed. Never permit arbitrary exception text or type names.
        string? known=error.Message switch
        {
            "Invalid regen row or missing area" => "Invalid regen row or missing area",
            "Invalid bitmap envelope" => "Invalid bitmap envelope",
            "Invalid bitmap dimensions or length" => "Invalid bitmap dimensions or length",
            "Ambiguous native collision filename" => "Ambiguous native collision filename",
            "Missing native movement bitmap" => "Missing native movement bitmap",
            "Portal endpoint unavailable at startup" => "Portal endpoint unavailable at startup",
            "Invalid native portal binding" => "Invalid native portal binding",
            "Missing native regeneration or collision data" => "Missing native regeneration or collision data",
            "Missing native map regeneration file" => "Missing native map regeneration file",
            "Invalid native map name" => "Invalid native map name",
            "Missing link" => "Missing link",
            "Ambiguous link" => "Ambiguous link",
            "Unknown MapInfo name" => "Unknown MapInfo name",
            "Same map link" => "Same map link",
            "Portal destination has no complete map data" => "Portal destination has no complete map data",
            "Portal endpoint failed map warm-up" => "Portal endpoint failed map warm-up",
            "Spawn handle collision" => "Spawn handle collision",
            "Invalid or duplicate character ownership" => "Invalid or duplicate character ownership",
            "Unknown map or duplicate portal" => "Unknown map or duplicate portal",
            "Invalid or duplicate map" => "Invalid or duplicate map",
            "Unresolved server map ID" => "Unresolved server map ID",
            "Gate not in resolved catalogue" => "Gate not in resolved catalogue",
            "Incomplete population accounting" => "Incomplete population accounting",
            "Starter field lacks required map data." => "Starter field lacks required map data.",
            "No ordinary character start field" => "No ordinary character start field",
            "Invalid ordinary starter field name" => "Invalid ordinary starter field name",
            "Duplicate or invalid MapInfo identity" => "Duplicate or invalid MapInfo identity",
            "Invalid NPC numeric field" => "Invalid NPC numeric field",
            "Coordinate outside prototype bounds" => "Coordinate outside prototype bounds",
            "Invalid or duplicate portal ID" => "Invalid or duplicate portal ID",
            "Missing original ChrCommon movement speeds" => "Missing original ChrCommon movement speeds",
            _=>null
        };
        var (type,classified)=error switch
        {
            FileNotFoundException=>("FileNotFoundException","A required data file was not found."),
            DirectoryNotFoundException=>("DirectoryNotFoundException","A required data directory was not found."),
            InvalidDataException=>("InvalidDataException","A data file or record did not pass validation."),
            EndOfStreamException=>("EndOfStreamException","A data file ended before its record was complete."),
            UnauthorizedAccessException=>("UnauthorizedAccessException","The server could not access required data."),
            System.Net.Sockets.SocketException=>("SocketException","A network endpoint could not be opened."),
            IOException=>("IOException","A data read or write failed."),
            FormatException=>("FormatException","A data value had an invalid format."),
            OverflowException=>("OverflowException","A data value exceeded its supported range."),
            ArgumentOutOfRangeException=>("ArgumentOutOfRangeException","A runtime setting or identifier was out of range."),
            ArgumentException=>("ArgumentException","Invalid or duplicate runtime configuration."),
            InvalidOperationException=>("InvalidOperationException","A runtime graph operation could not complete."),
            _=>("OtherException","An unexpected preparation failure occurred.")
        };
        return (type,known??classified);
    }
}
