namespace NativeBrowser;

/// <summary>Desktop measurements in device-independent pixels, independent of WinUI.</summary>
internal static class DesktopLayout
{
    internal static double BodyWidth(double windowWidth,double preferred)
        =>Math.Max(160,Math.Min(preferred,windowWidth>0?windowWidth-96:preferred));
    internal static double BodyHeight(double windowHeight,double preferred)
        =>Math.Max(80,Math.Min(preferred,windowHeight>0?windowHeight-176:preferred));
    internal static int Columns(double available,int requested,double minimum,double gap)
        =>Math.Clamp((int)Math.Floor((Math.Max(0,available)+gap)/(minimum+gap)),1,Math.Max(1,requested));
}
