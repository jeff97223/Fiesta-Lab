using System.Globalization;

namespace FiestaLab.Diagnostics;

internal readonly record struct RetentionResult(int Runs,long Bytes,int Errors,long RetainedBytes);

internal static class RunRetention
{
    internal static string RunName(DateTime utc,Guid id)=>utc.ToString("yyyy-MM-dd_HHmmss'Z'",CultureInfo.InvariantCulture)+"_"+id.ToString("N");
    private static bool IsRunName(string s)=>s.Length==51&&s[18]=='_'&&
        DateTime.TryParseExact(s[..18],"yyyy-MM-dd_HHmmss'Z'",CultureInfo.InvariantCulture,
            DateTimeStyles.None,out _)&&Guid.TryParseExact(s[19..],"N",out _);
    // Only directories positively identified as finished runs are eligible.
    // Never follow reparse points, delete active/abandoned runs, or touch arbitrary directories.
    internal static RetentionResult Purge(string root,DateTime utc,long budget,TimeSpan maxAge)
    {
        var candidates=new List<(DirectoryInfo Dir,DateTime End,long Size,bool Pinned)>();
        int errors=0,removed=0;long removedBytes=0,total=0;
        foreach(var dir in new DirectoryInfo(root).EnumerateDirectories())
        {
            if(!IsRunName(dir.Name))continue;
            try
            {
                if((dir.Attributes&FileAttributes.ReparsePoint)!=0||dir.EnumerateDirectories().Any())continue;
                var files=dir.GetFiles();
                if(files.Any(f=>(f.Attributes&FileAttributes.ReparsePoint)!=0))continue;
                var marker=files.SingleOrDefault(f=>f.Name==".completed");
                if(marker is null)continue;
                long size=files.Sum(f=>f.Length);
                total=checked(total+size);
                candidates.Add((dir,marker.LastWriteTimeUtc,size,files.Any(f=>f.Name==".pin")));
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or OverflowException){errors++;}
        }
        foreach(var item in candidates.OrderBy(x=>x.End).ThenBy(x=>x.Dir.Name,StringComparer.Ordinal))
        {
            if(item.Pinned||utc-item.End<=maxAge&&total<=budget)continue;
            try
            {
                // Check pin and marker again immediately before deleting.
                if(File.Exists(Path.Combine(item.Dir.FullName,".pin"))||
                    !File.Exists(Path.Combine(item.Dir.FullName,".completed")))continue;
                item.Dir.Delete(recursive:true);removed++;removedBytes+=item.Size;total-=item.Size;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException){errors++;}
        }
        return new(removed,removedBytes,errors,total);
    }
}
