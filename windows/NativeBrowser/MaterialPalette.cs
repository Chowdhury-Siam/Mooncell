using Windows.UI;
using Windows.UI.ViewManagement;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
namespace NativeBrowser;

/// <summary>Material 3-inspired tonal roles derived from the Windows accent. Keeps native accessibility behavior.</summary>
internal sealed class MaterialPalette
{
    private static Color RGB(byte r,byte g,byte b)=>Color.FromArgb(255,r,g,b);
    private static Color Blend(Color source,Color accent,double ratio)=>RGB(
        (byte)Math.Round(source.R+(accent.R-source.R)*ratio),
        (byte)Math.Round(source.G+(accent.G-source.G)*ratio),
        (byte)Math.Round(source.B+(accent.B-source.B)*ratio));
    internal readonly SolidColorBrush Surface=new(), Container=new(), Selected=new(), OnSurface=new(), OnSelected=new(), Outline=new(), Primary=new(), OnPrimary=new(), SecondaryContainer=new(), OnSecondaryContainer=new();
    internal bool HighContrast{get;private set;}
    internal void Update(ElementTheme theme){
        var ui=new UISettings();
        var accessibility=new AccessibilitySettings();
        HighContrast=accessibility.HighContrast;
        bool dark=theme==ElementTheme.Dark;
        var accent=ui.GetColorValue(UIColorType.Accent);
        Surface.Color=Blend(dark?RGB(18,19,23):RGB(249,249,252),accent,.04);
        Container.Color=Blend(dark?RGB(30,31,36):RGB(237,238,243),accent,.09);
        Selected.Color=Blend(dark?RGB(52,54,65):RGB(218,225,246),accent,.23);
        OnSurface.Color=dark?RGB(238,238,244):RGB(27,29,35);
        OnSelected.Color=OnSurface.Color;
        Primary.Color=Blend(dark?RGB(203,215,255):RGB(46,60,120),accent,.30);
        OnPrimary.Color=dark?RGB(24,32,60):RGB(255,255,255);
        SecondaryContainer.Color=Blend(dark?RGB(51,54,71):RGB(220,226,244),accent,.14);
        OnSecondaryContainer.Color=OnSurface.Color;
        Outline.Color=Blend(dark?RGB(82,84,92):RGB(186,190,202),accent,.10);
    }
}
