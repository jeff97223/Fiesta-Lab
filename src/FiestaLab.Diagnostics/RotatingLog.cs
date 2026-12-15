using System.Text;

namespace FiestaLab.Diagnostics;

internal sealed class RotatingLog(string directory,string stem,string suffix,long limit,Func<string,Stream> open)
    :IAsyncDisposable
{
    private Stream? stream;
    private long bytes;
    private int index;
    internal void EnsureOpen()
    {
        if(stream is not null)return;
        stream=open(Path.Combine(directory,$"{stem}_{++index:D4}.{suffix}"));
        bytes=0;
    }
    internal async ValueTask WriteLineAsync(string line,CancellationToken ct)
    {
        // Only the single consumer encodes. No byte-order mark and exactly one LF.
        byte[] body=Encoding.UTF8.GetBytes(line+"\n");
        EnsureOpen();
        if(bytes>0&&bytes+body.Length>limit)
        {
            await stream!.FlushAsync(ct);
            await stream.DisposeAsync();
            stream=null;EnsureOpen();
        }
        await stream!.WriteAsync(body.AsMemory(),ct);
        bytes+=body.Length;
    }
    internal Task FlushAsync(CancellationToken ct)=>stream?.FlushAsync(ct)??Task.CompletedTask;
    public async ValueTask DisposeAsync()
    {
        if(stream is not null){var current=stream;stream=null;await current.DisposeAsync();}
    }
}
