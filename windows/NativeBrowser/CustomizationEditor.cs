using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Input;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.UI;
using System.Collections.ObjectModel;
namespace NativeBrowser;

internal sealed partial class BrowserWindow
{
    private JsonElement customization,ui;
    private Grid? customizationTop,customizationToolbar;
    private ScrollViewer? customizationScroller;
    private StackPanel? customizationControls;
    private Button? customizationRefresh;
    private readonly Dictionary<string,KeyboardAccelerator> customKeys=new();
    private string lastToolbarKey="";
    private string Ui(string key,string fallback="")=>ui.ValueKind==JsonValueKind.Object&&ui.TryGetProperty(key,out var v)?v.GetString()??fallback:fallback;
    private bool UiOn(string key,bool fallback=true)=>Ui(key,fallback?"true":"false")=="true";
    private int UiNum(string key,int fallback)=>int.TryParse(Ui(key),out var n)?n:fallback;
    private string[] UiOrder(string key,string fallback){var value=Ui(key,fallback);return (value=="default"?fallback:value).Split(',',StringSplitOptions.RemoveEmptyEntries);}
    private void ReadCustomization(){customization=Core.Call("customization_get",("profile",profile));ui=customization.GetProperty("effective");}
    private (string Icon,Color? Accent) ProfileIdentity(long owner){if(customization.ValueKind==JsonValueKind.Object&&customization.TryGetProperty("identities",out var identities)&&identities.TryGetProperty(owner.ToString(),out var identity))return (identity.GetProperty("icon").GetString()??"",ParseUiColor(identity.GetProperty("accent").GetString()));return ("",null);}
    private double UiRadius=>UiNum("radius",24);
    private double UiScale=>UiNum("font",100)/100d;
    private double UiDensity=>Ui("density") switch{"compact"=>.85,"spacious"=>1.2,_=>1};
    private static Color? ParseUiColor(string? value){
        if(value?.Length!=7||value[0]!='#'||!uint.TryParse(value.AsSpan(1),System.Globalization.NumberStyles.HexNumber,null,out var rgb))return null;
        return Color.FromArgb(255,(byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb);
    }
    private static Color Contrast(Color c)=>(c.R*.299+c.G*.587+c.B*.114)>145?Color.FromArgb(255,15,15,15):Color.FromArgb(255,255,255,255);
    private void ApplyCustomPalette(){
        if(palette.HighContrast)return;
        if(Ui("theme")=="amoled"){palette.Surface.Color=Color.FromArgb(255,0,0,0);palette.Container.Color=Color.FromArgb(255,17,17,17);}
        if(Ui("color_mode")=="custom"&&ParseUiColor(Ui("accent")) is Color accent){palette.Primary.Color=accent;palette.OnPrimary.Color=Contrast(accent);palette.SecondaryContainer.Color=accent;palette.OnSecondaryContainer.Color=Contrast(accent);}
        if(ParseUiColor(Ui("background")) is Color bg)palette.Surface.Color=bg;
        if(ParseUiColor(Ui("surface")) is Color surface){palette.Container.Color=surface;palette.OnSurface.Color=Contrast(surface);}
    }
    private (string Icon,string Label,Func<Task> Action) CustomAction(string name)=>name switch{
        "back"=>("back","Back",()=>{if(active?.View?.CanGoBack==true)active.View.GoBack();return Task.CompletedTask;}),
        "forward"=>("forward","Forward",()=>{if(active?.View?.CanGoForward==true)active.View.GoForward();return Task.CompletedTask;}),
        "home"=>("home","Start page",()=>Navigate("about:blank")),
        "reload"=>("reload","Refresh page",()=>{if(active?.Url=="about:blank")RenderStartPage();else active?.View?.Reload();return Task.CompletedTask;}),
        "bookmarks"=>("bookmarks","Bookmarks",()=>active?.Private==true?Task.CompletedTask:Records("bookmarks")),
        "history"=>("history","History",()=>active?.Private==true?Task.CompletedTask:Records("history")),
        "downloads"=>("downloads","Downloads",Downloads),
        "profiles"=>("profile","Profiles",Profiles),
        "tabs"=>("tabs","All tabs",TabOverview),
        _=>("menu","Browser menu",Menu)
    };
    private void ApplyChromeSettings(){
        if(customizationTop!=null)Grid.SetRow(customizationTop,Ui("strip_position")=="bottom"?4:0);
        if(customizationToolbar!=null)Grid.SetRow(customizationToolbar,Ui("toolbar_position")=="bottom"?3:1);
        if(customizationScroller!=null)customizationScroller.Visibility=UiOn("strip_visible")?Visibility.Visible:Visibility.Collapsed;
        if(stripAdd!=null)stripAdd.Visibility=UiOn("strip_visible")?Visibility.Visible:Visibility.Collapsed;
        QueueTabStripLayout(true);
        address.FontSize=14*UiScale;addressTray.CornerRadius=new(Ui("address_style") switch{"flat"=>4,"rounded"=>UiRadius,_=>28});
        address.CornerRadius=addressTray.CornerRadius;pageFrame.CornerRadius=new(UiRadius);profileButton.CornerRadius=new(UiRadius);
        if(customizationControls!=null&&customizationRefresh!=null){
            var value=Ui("toolbar_buttons","default");var key=value+"|"+Ui("toolbar_size")+"|"+Ui("density");
            if(key!=lastToolbarKey){
                lastToolbarKey=key;
                customizationControls.Children.Clear();customizationRefresh.Visibility=value=="default"?Visibility.Visible:Visibility.Collapsed;
                double size=Ui("toolbar_size") switch{"compact"=>36,"large"=>52,_=>42};
                foreach(var action in UiOrder("toolbar_buttons","back,forward,home")){
                    var item=CustomAction(action);var button=IconButton(item.Icon,item.Label,item.Action);button.Width=size;button.MinHeight=Math.Max(32,size*UiDensity);customizationControls.Children.Add(button);
                }
            }
        }
        foreach(var (key,accelerator) in customKeys){var val=Ui(key);if(val.Length==1)accelerator.Key=(VirtualKey)val[0];}
    }
    private async Task CustomizationSettings(){
        ReadCustomization();
        var panel=Panel();var scope=new ComboBox{Header="Apply to",ItemsSource=new[]{"All inheriting profiles","This profile"},SelectedIndex=customization.GetProperty("inherit").GetBoolean()?0:1,HorizontalAlignment=HorizontalAlignment.Stretch};
        var inherit=new ToggleSwitch{Header="Inherit global appearance",IsOn=customization.GetProperty("inherit").GetBoolean()};
        panel.Children.Add(scope);panel.Children.Add(inherit);
        var group=new ComboBox{Header="Section",HorizontalAlignment=HorizontalAlignment.Stretch};
        var schema=customization.GetProperty("schema").EnumerateArray().ToArray();
        group.ItemsSource=schema.Select(f=>f.GetProperty("group").GetString()!).Distinct().ToArray();group.SelectedIndex=0;
        panel.Children.Add(group);
        var previewText=new TextBlock{Text="Mooncell  ·  Profile tab\nSearch or type URL",TextWrapping=TextWrapping.Wrap};
        var preview=new Border{Padding=new Thickness(14),Child=previewText};panel.Children.Add(preview);
        var fields=new StackPanel{Spacing=9};panel.Children.Add(fields);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8};panel.Children.Add(message);
        JsonObject draft=JsonNode.Parse(customization.GetProperty(scope.SelectedIndex==0?"global":"local").GetRawText())!.AsObject();
        string ValueOf(string k)=>draft[k]?.GetValue<string>()??"";
        void Preview(){preview.CornerRadius=new CornerRadius(int.TryParse(ValueOf("radius"),out var r)?r:24);previewText.FontSize=14*(int.TryParse(ValueOf("font"),out var font)?font:100)/100d;
            var color=ParseUiColor(ValueOf("surface"))??(ValueOf("theme")=="amoled"?Color.FromArgb(255,0,0,0):palette.Container.Color);
            if(!palette.HighContrast){preview.Background=new SolidColorBrush(color);previewText.Foreground=new SolidColorBrush(Contrast(color));}}
        void Change(string k,string v){draft[k]=v;Preview();}
        void Render(){
            fields.Children.Clear();var section=group.SelectedItem?.ToString();
            foreach(var f in schema.Where(f=>f.GetProperty("group").GetString()==section)){
                string k=f.GetProperty("key").GetString()!,kind=f.GetProperty("kind").GetString()!,label=f.GetProperty("label").GetString()!;
                if(k is "scroll_hide" or "swipe_left" or "swipe_right" or "long_press" or "double_tap" or "haptics" or "blur" or "favicons")continue;
                if(kind=="toggle"){var c=new ToggleSwitch{Header=label,IsOn=ValueOf(k)=="true"};c.Toggled+=(_,_)=>Change(k,c.IsOn?"true":"false");fields.Children.Add(c);}
                else if(kind=="choice"){var c=new ComboBox{Header=label,ItemsSource=f.GetProperty("choices").EnumerateArray().Select(x=>x.GetString()!).ToArray(),SelectedItem=ValueOf(k),HorizontalAlignment=HorizontalAlignment.Stretch};c.SelectionChanged+=(_,_)=>{if(c.SelectedItem is string v)Change(k,v);};fields.Children.Add(c);}
                else if(kind=="number"){var c=new Slider{Header=label,Minimum=f.GetProperty("min").GetInt32(),Maximum=f.GetProperty("max").GetInt32(),Value=int.Parse(ValueOf(k)),StepFrequency=f.GetProperty("step").GetInt32()};c.ValueChanged+=(_,_)=>Change(k,((int)c.Value).ToString());fields.Children.Add(c);}
                else if(kind=="order"){
                    var allowed=f.GetProperty("choices").EnumerateArray().Select(x=>x.GetString()!).ToArray();var required=f.GetProperty("required").EnumerateArray().Select(x=>x.GetString()!).ToHashSet();
                    var current=new ObservableCollection<string>((ValueOf(k)=="default"?"back,forward,home,reload,menu":ValueOf(k)).Split(',',StringSplitOptions.RemoveEmptyEntries));
                    fields.Children.Add(new TextBlock{Text=label,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                    var list=new ListView{ItemsSource=current,CanReorderItems=true,CanDragItems=true,AllowDrop=true,MaxHeight=230,SelectionMode=ListViewSelectionMode.Single};list.DragItemsCompleted+=(_,_)=>Change(k,string.Join(",",current));fields.Children.Add(list);
                    var move=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
                    foreach(var dir in new[]{-1,1}){var b=new Button{Content=dir<0?"↑":"↓"};b.Click+=(_,_)=>{int i=list.SelectedIndex;if(i>=0&&i+dir>=0&&i+dir<current.Count){current.Move(i,i+dir);list.SelectedIndex=i+dir;Change(k,string.Join(",",current));}};move.Children.Add(b);}fields.Children.Add(move);
                    foreach(var a in allowed){var c=new CheckBox{Content=a,IsChecked=current.Contains(a),IsEnabled=!required.Contains(a)};c.Checked+=(_,_)=>{if(!current.Contains(a))current.Add(a);Change(k,string.Join(",",current));};c.Unchecked+=(_,_)=>{current.Remove(a);Change(k,string.Join(",",current));};fields.Children.Add(c);}
                }else if(kind=="image"){
                    var button=new Button{Content="Choose local wallpaper (PNG/JPEG, ≤256 KiB)"};button.Click+=async(_,_)=>{try{var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));foreach(var ext in new[]{".png",".jpg",".jpeg"})picker.FileTypeFilter.Add(ext);var file=await picker.PickSingleFileAsync();if(file==null)return;var prop=await file.GetBasicPropertiesAsync();if(prop.Size>256*1024)throw new InvalidOperationException("Choose a smaller image.");Change(k,Convert.ToBase64String(await File.ReadAllBytesAsync(file.Path)));message.Text="Wallpaper selected";}catch(Exception e){message.Text=e.Message;}};fields.Children.Add(button);var clear=new Button{Content="Remove wallpaper"};clear.Click+=(_,_)=>Change(k,"");fields.Children.Add(clear);
                }else{var c=new TextBox{Header=label,Text=ValueOf(k)};if(kind=="key")c.MaxLength=1;c.TextChanged+=(_,_)=>Change(k,kind=="key"?c.Text.ToUpperInvariant():c.Text);fields.Children.Add(c);}
            }
            Preview();
        }
        scope.SelectionChanged+=(_,_)=>{draft=JsonNode.Parse(customization.GetProperty(scope.SelectedIndex==0?"global":"local").GetRawText())!.AsObject();Render();};
        group.SelectionChanged+=(_,_)=>Render();Render();
        var reset=new Button{Content="Reset this section"};reset.Click+=(_,_)=>{foreach(var f in schema.Where(f=>f.GetProperty("group").GetString()==group.SelectedItem?.ToString()))draft[f.GetProperty("key").GetString()!]=f.GetProperty("default").GetString();Render();};panel.Children.Add(reset);
        var all=new Button{Content="Reset all customizations"};all.Click+=(_,_)=>{foreach(var f in schema)draft[f.GetProperty("key").GetString()!]=f.GetProperty("default").GetString();Render();};panel.Children.Add(all);
        var presets=JsonNode.Parse(customization.GetProperty("presets").GetRawText())!.AsObject();
        var preset=new ComboBox{Header="Saved presets",ItemsSource=presets.Select(x=>x.Key).ToArray(),HorizontalAlignment=HorizontalAlignment.Stretch};panel.Children.Add(preset);
        var name=new TextBox{Header="Preset name",MaxLength=48};panel.Children.Add(name);
        
        foreach(var operation in new[]{"Save draft","Load selected","Rename selected","Duplicate selected","Delete selected"}){
            var b=new Button{Content=operation};b.Click+=(_,_)=>{try{var old=preset.SelectedItem?.ToString();var n=name.Text.Trim();var next=presets.DeepClone().AsObject();if(operation=="Load selected"&&old!=null){draft=next[old]!.DeepClone().AsObject();Render();return;}
                if(operation=="Save draft")next[n]=draft.DeepClone();else if(old!=null){if(operation=="Rename selected"||operation=="Duplicate selected"){next[n]=next[old]!.DeepClone();if(operation=="Rename selected"&&old!=n)next.Remove(old);}else next.Remove(old);}
                Core.Call("customization_presets",("profile",profile),("presets",next));presets=next;preset.ItemsSource=presets.Select(x=>x.Key).ToArray();message.Text="Presets updated";}catch(Exception e){message.Text=e.Message;}};panel.Children.Add(b);
        }
        var exchange=new TextBox{Header="Portable preset JSON",AcceptsReturn=true,MaxHeight=100,TextWrapping=TextWrapping.Wrap};panel.Children.Add(exchange);
        var export=new Button{Content="Export draft to clipboard"};export.Click+=(_,_)=>{try{var data=new Windows.ApplicationModel.DataTransfer.DataPackage();data.SetText(new JsonObject{["kind"]="MooncellCustomization/1",["values"]=draft.DeepClone()}.ToJsonString());Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);message.Text="Preset copied";}catch(Exception e){message.Text=e.Message;}};panel.Children.Add(export);
        var import=new Button{Content="Preview imported preset"};import.Click+=(_,_)=>{try{var parsed=JsonNode.Parse(exchange.Text)!.AsObject();if(parsed["kind"]!=null&&parsed["kind"]!.GetValue<string>()!="MooncellCustomization/1")throw new InvalidOperationException("Unsupported preset");var incoming=parsed["values"]?.AsObject()??parsed;var next=new JsonObject();foreach(var f in schema){var k=f.GetProperty("key").GetString()!;next[k]=incoming[k]?.GetValue<string>()??f.GetProperty("default").GetString();}draft=next;Render();}catch(Exception e){message.Text=e.Message;}};panel.Children.Add(import);
        var saveFile=new Button{Content="Export preset file"};saveFile.Click+=async(_,_)=>{try{var picker=new FileSavePicker{SuggestedFileName="Mooncell-customization"};WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));picker.FileTypeChoices.Add("Mooncell preset",new List<string>{".json"});var file=await picker.PickSaveFileAsync();if(file!=null){await Windows.Storage.FileIO.WriteTextAsync(file,new JsonObject{["kind"]="MooncellCustomization/1",["values"]=draft.DeepClone()}.ToJsonString());message.Text="Preset exported";}}catch(Exception e){message.Text=e.Message;}};panel.Children.Add(saveFile);
        var loadFile=new Button{Content="Import preset file"};loadFile.Click+=async(_,_)=>{try{var picker=new FileOpenPicker();WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));picker.FileTypeFilter.Add(".json");var file=await picker.PickSingleFileAsync();if(file!=null){var properties=await file.GetBasicPropertiesAsync();if(properties.Size>400000)throw new InvalidOperationException("Preset is too large.");exchange.Text=await Windows.Storage.FileIO.ReadTextAsync(file);message.Text="Choose Preview imported preset to review your changes.";}}catch(Exception e){message.Text=e.Message;}};panel.Children.Add(loadFile);
        var d=Dialog("Customization",Scroll(panel));d.PrimaryButtonText="Apply";
        d.PrimaryButtonClick+=(_,e)=>{try{Core.Call("customization_save",("profile",profile),("scope",scope.SelectedIndex==0?"global":"profile"),("values",draft));Core.Call("customization_inherit",("profile",profile),("inherit",scope.SelectedIndex==1?false:inherit.IsOn));ReadSettings(true);}catch(Exception ex){e.Cancel=true;message.Text=ex.Message;}};
        await d.ShowAsync();
    }
    private async Task SetWallpaper(Image image,string encoded){
        try{using var stream=new Windows.Storage.Streams.InMemoryRandomAccessStream();using(var writer=new Windows.Storage.Streams.DataWriter(stream)){writer.WriteBytes(Convert.FromBase64String(encoded));await writer.StoreAsync();writer.DetachStream();}stream.Seek(0);var bitmap=new BitmapImage{DecodePixelWidth=1000};await bitmap.SetSourceAsync(stream);image.Source=bitmap;}catch{}
    }
}
