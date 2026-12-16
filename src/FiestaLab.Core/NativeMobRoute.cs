namespace FiestaLab.Core;

// An immutable named route shared by independent actor cursors.
// Terminal records are control instructions, not world coordinates.
public sealed class NativeMobRoute
{
    public IReadOnlyList<PursuitPoint> Points {get;}
    public bool Rotate {get;}
    public PursuitPoint Spawn=>Points[0];
    public NativeMobRoute(IEnumerable<PursuitPoint> points,bool rotate)
    {
        ArgumentNullException.ThrowIfNull(points);
        var copy=points.ToArray();
        if(copy.Length is <2 or >32767||copy.Any(p=>p.X is <0 or >1_000_000||p.Y is <0 or >1_000_000))
            throw new ArgumentException("Invalid roaming route");
        Points=Array.AsReadOnly(copy);Rotate=rotate;
    }
}
