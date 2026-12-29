namespace NativeBrowser;

/// <summary>Fit global tabs to the space left by fixed browser controls.</summary>
internal static class TabStripSizing
{
    internal const double MinimumWidth=64;
    internal static double Width(double viewport,int count,double preferred,double gap)
    {
        preferred=Math.Max(MinimumWidth,preferred);
        if(count<=0||!double.IsFinite(viewport)||viewport<=0)return preferred;
        double available=viewport-Math.Max(0,count-1)*Math.Max(0,gap);
        return Math.Clamp(Math.Floor(available/count),MinimumWidth,preferred);
    }
    internal static double RevealOffset(double current,double viewport,double extent,double start,double width)
    {
        if(viewport<=0)return current;
        if(start<current)return Math.Clamp(start,0,Math.Max(0,extent-viewport));
        if(start+width>current+viewport)
            return Math.Clamp(start+width-viewport,0,Math.Max(0,extent-viewport));
        return Math.Clamp(current,0,Math.Max(0,extent-viewport));
    }
}
