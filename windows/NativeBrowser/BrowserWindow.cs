using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Input;
using Microsoft.Web.WebView2.Core;
using Windows.Storage.Pickers;
using Windows.System;
using System.Text.Json;
using Windows.UI;
namespace NativeBrowser;

internal sealed partial class BrowserWindow : Window
{
    private sealed class Tab(long id,string url,string title,bool privateMode=false,string group="",bool pinned=false) {
        public long Id=id;
        public string Url=url, Title=title;
        public WebView2? View;
        public bool Private=privateMode,Pinned=pinned;
        public string Group=group;
        public long LastActive=0,BlockedRequests=0;
        public string? PendingUrl;
        public bool PreviewInFlight;
        public long LastPreviewTime,PreviewRevision;
        public string? LastPreviewUrl;
        public (bool Script,bool Tracking,bool Passwords)? AppliedSettings;
    }
    private readonly Grid root=new();
    private readonly Grid appSurface=new();
    private bool appLockEnabled,appLocked=true;
    private Border? unlockOverlay;
    private readonly MaterialPalette palette=new();
    private readonly SystemAppearance appearance=new();
    private AppearanceSnapshot? lastAppearance;
    private ElementTheme? lastAppearanceTheme;
    private Button? goButton, allTabsButton;
    private readonly Border pageFrame=new(){CornerRadius=new CornerRadius(20),Margin=new Thickness(8,0,8,0),BorderThickness=new Thickness(1)};
    private readonly Grid webHost=new();
    private readonly Grid startPage=new(){Visibility=Visibility.Collapsed};
    private readonly Border addressTray=new(){CornerRadius=new CornerRadius(16),Padding=new Thickness(3,1,3,1)};
    private readonly Grid browserArea=new(){ColumnSpacing=8};
    private readonly Border sideFrame=new(){Visibility=Visibility.Collapsed,CornerRadius=new CornerRadius(20),BorderThickness=new Thickness(1),Width=340};
    private WebView2? sideView;
    private string? sideExtension;
    private readonly StackPanel tabStrip=new(){Orientation=Orientation.Horizontal,Spacing=5};
    private readonly TextBox address=new(){PlaceholderText="Search or enter URL",CornerRadius=new CornerRadius(24),MinWidth=0};
    private readonly Button profileButton=new(){Content="Personal",CornerRadius=new CornerRadius(14),MaxWidth=112};
    private readonly ProgressBar progress=new(){IsIndeterminate=true,Visibility=Visibility.Collapsed,Height=3};
    private readonly TextBlock status=new(){Text="Starting…",FontSize=12,Opacity=.85,Margin=new Thickness(16,6,16,8),TextTrimming=TextTrimming.CharacterEllipsis};
    private readonly List<Tab> tabs=[];
    private readonly Dictionary<long,List<Tab>> parkedProfiles=new();
    private Tab? active;
    private long profile=1;
    private CoreWebView2Environment? environment;
    private bool busy, closed, prompting;
    private readonly bool freshInstallation=!File.Exists(Path.Combine(Core.Data,"browser.sqlite"))&&!Directory.Exists(Path.Combine(Core.Data,"WebView"));
    private readonly Microsoft.UI.Xaml.DispatcherTimer maintenanceTimer=new(){Interval=TimeSpan.FromMinutes(15)};
    private void CleanupRetiredSync(){
        try{
            foreach(var file in Directory.EnumerateFiles(Core.Data,"sync-config-*.enc*"))
                if(System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(file),@"^sync-config-[0-9]+\.enc(?:\.tmp)?$"))File.Delete(file);
            File.Delete(Path.Combine(Core.Data,"sync-device.txt"));
        }catch{}
    }
    private bool subscriptionBusy;
    private long subscriptionCheck;
    private async Task UpdateSubscriptions(string? address=null,bool manual=false){
        if(subscriptionBusy||closed||appLocked||tabs.Any(t=>t.Private)||parkedProfiles.Values.SelectMany(x=>x).Any(t=>t.Private)||(!manual&&(busy||prompting||!blockAds)))return;
        long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();if(!manual&&now-subscriptionCheck<900)return;subscriptionCheck=now;
        var p=profile;
        var custom=address!=null?new[]{address.Trim()}:Core.Call("filter_subscriptions",("profile",p)).EnumerateArray().Where(r=>manual||now-r.GetProperty("updated").GetInt64()>=86400).Select(r=>r.GetProperty("url").GetString()!).ToArray();
        var builtin=address==null&&Setting("builtin_filters")=="true"&&Setting("advanced_block")=="true"?Core.Call("builtin_filter_status",("profile",p)).EnumerateArray().Where(r=>manual||now-r.GetProperty("updated").GetInt64()>=86400).Select(r=>r.GetProperty("url").GetString()!).ToArray():Array.Empty<string>();
        var urls=builtin.Concat(custom).Distinct().ToArray();
        if(urls.Length==0)return;
        subscriptionBusy=true;int updated=0;string? failure=null;
        try{
            foreach(var url in urls)try{var body=await FilterSubscriptions.Download(url);await Task.Run(()=>Core.Call(builtin.Contains(url)?"builtin_filter_set":"filter_subscription_set",("profile",p),("url",url),("body",body)));updated++;}catch(Exception e){failure=e.Message;}
            if(!closed&&updated>0)await ReloadSubscriptionPolicies();
            if(manual)status.Text=failure??"Updated "+updated+" filter list(s)";
        }finally{subscriptionBusy=false;}
    }
    private async Task SubscriptionSettings(){
        if(tabs.Any(t=>t.Private))throw new InvalidOperationException("Close private tabs before updating subscriptions.");
        var panel=Panel();panel.Children.Add(new TextBlock{Text="Built-in uBlock & EasyList protection. Lists refresh daily; browsing data stays local.",TextWrapping=TextWrapping.Wrap,MaxWidth=350});
        foreach(var row in Core.Call("builtin_filter_status",("profile",profile)).EnumerateArray())panel.Children.Add(new TextBlock{Text=row.GetProperty("name").GetString()+" · "+(row.GetProperty("updated").GetInt64()==0?"Not downloaded":row.GetProperty("bytes").GetInt64()/1024+" KB cached"),TextWrapping=TextWrapping.Wrap});
        panel.Children.Add(new TextBlock{Text="Custom subscriptions (up to three HTTPS lists, each 2 MiB)",TextWrapping=TextWrapping.Wrap});
        var dialog=Dialog("Filter subscriptions",Scroll(panel));
        string? remove=null;bool refresh=false;
        foreach(var row in Core.Call("filter_subscriptions",("profile",profile)).EnumerateArray()){
            var url=row.GetProperty("url").GetString()!;
            panel.Children.Add(new TextBlock{Text=url,TextWrapping=TextWrapping.Wrap,MaxWidth=350});
            panel.Children.Add(new TextBlock{Text=(row.GetProperty("bytes").GetInt64()/1024)+" KB",Opacity=.7});
            var b=new Button{Content="Remove",IsEnabled=!subscriptionBusy};b.Click+=(_,_)=>{remove=url;dialog.Hide();};panel.Children.Add(b);
        }
        var input=new TextBox{Header="HTTPS filter-list URL"};panel.Children.Add(input);
        dialog.PrimaryButtonText="Add / refresh";dialog.IsPrimaryButtonEnabled=!subscriptionBusy;
        var refreshAll=new Button{Content="Refresh all",IsEnabled=!subscriptionBusy};refreshAll.Click+=(_,_)=>{refresh=true;dialog.Hide();};panel.Children.Add(refreshAll);
        var result=await dialog.ShowAsync();
        if(subscriptionBusy)return;
        if(remove!=null){Core.Call("filter_subscription_remove",("profile",profile),("url",remove));ReadFilters();}
        else if(refresh)await UpdateSubscriptions(null,true);
        else if(result==ContentDialogResult.Primary)await UpdateSubscriptions(input.Text,true);
    }

    private long clock, nextPrivate=-1;
    private JsonElement settings;
    private ContentFilters? filters;
    private bool blockAds,advancedReady;
    private sealed record ProfilePolicy(ContentFilters Filters,bool BlockAds,bool Advanced,bool HttpsOnly,string Source,HashSet<string> Exceptions);
    private readonly Dictionary<long,ProfilePolicy> policies=new();
    private void ReadFilters(){ReadFiltersFor(profile);filters=policies[profile].Filters;advancedReady=policies[profile].Advanced;}
    private void ReadFiltersFor(long owner){
        var prefs=owner==profile?settings:Core.Call("settings",("profile",owner));
        InstallPolicy(owner,BuildPolicy(owner,prefs));
    }
    private static ProfilePolicy BuildPolicy(long owner,JsonElement prefs){
        bool Get(string key)=>prefs.TryGetProperty(key,out var v)&&v.GetString()=="true";
        var enabled=Get("ad_block");var advanced=enabled&&Get("advanced_block");
        var local=new ContentFilters(Core.Call("filter_get",("profile",owner)));
        var source=advanced?Core.Call("filter_bundle",("profile",owner)).GetString()??"":"";
        var exceptions=(prefs.GetProperty("filter_exceptions").GetString()??"").Split('\n',StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return new(local,enabled,advanced,Get("https_only"),source,exceptions);
    }
    private void InstallPolicy(long owner,ProfilePolicy policy){
        policies[owner]=policy;
        if(owner==profile){filters=policy.Filters;advancedReady=policy.Advanced;}
        if(policy.Advanced)BlockingWorker.Configure(owner,policy.Source);else BlockingWorker.Clear(owner);
    }
    private async Task ReloadSubscriptionPolicies(){
        // Keep the active policy installed until each replacement is completely built.
        foreach(var (owner,before) in policies.ToArray()){
            if(closed)return;
            var next=await Task.Run(()=>BuildPolicy(owner,Core.Call("settings",("profile",owner))));
            if(!closed&&policies.TryGetValue(owner,out var current)&&ReferenceEquals(current,before))InstallPolicy(owner,next);
        }
    }
    private static bool Exempt(ProfilePolicy policy,string address){
        if(!Uri.TryCreate(address,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))return false;
        var host=uri.IdnHost.TrimEnd('.');
        return policy.Exceptions.Any(h=>host.Equals(h,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+h,StringComparison.OrdinalIgnoreCase));
    }
    // WebView2 request objects belong to the UI apartment. Snapshot them before
    // the asynchronous worker call, then complete the deferral on the dispatcher.
    private async Task FilterRequest(long owner,Tab t,WebView2 view,CoreWebView2WebResourceRequestedEventArgs args){
        if(!policies.TryGetValue(owner,out var policy)){
            args.Response=environment!.CreateWebResourceResponse(null,204,"No Content","");return;
        }
        if(!policy.BlockAds||!Uri.TryCreate(args.Request.Uri,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))return;
        var context=args.ResourceContext;
        var document=context==CoreWebView2WebResourceContext.Document;
        var kind=context.ToString().ToLowerInvariant();
        if(document){
            var headers=args.Request.Headers;
            var destination=headers.Contains("Sec-Fetch-Dest")?headers.GetHeader("Sec-Fetch-Dest"):"";
            if(destination is "iframe" or "frame"){kind="subdocument";document=false;}
        }
        var source=document?uri.AbsoluteUri:t.Url;
        if(Exempt(policy,source))return;
        if(kind=="fetch")kind="xmlhttprequest";
        if(!policy.Advanced){
            if(policy.Filters.Blocks(uri,context.ToString())){t.BlockedRequests++;args.Response=environment!.CreateWebResourceResponse(null,403,"Blocked by Mooncell","");}
            return;
        }
        var method=args.Request.Method;
        var deferral=args.GetDeferral();
        try{
            // Await, never synchronously wait on the WinUI dispatcher.
            var decision=await BlockingWorker.CheckAsync(owner,policy.Source,uri.AbsoluteUri,source,kind,method);
            if(closed||t.View!=view)return;
            if(!policies.TryGetValue(owner,out var latest)){
                args.Response=environment!.CreateWebResourceResponse(null,204,"No Content","");return;
            }
            if(!latest.BlockAds||Exempt(latest,source))return;
            // If settings changed during the await, do not apply another policy's result.
            bool blocked=ReferenceEquals(policy,latest)&&decision.HasValue?decision.Value:latest.Filters.Blocks(uri,context.ToString());
            if(blocked){t.BlockedRequests++;args.Response=environment!.CreateWebResourceResponse(null,403,"Blocked by Mooncell","");}
        }finally{deferral.Complete();}
    }
    private async Task ApplyCosmetics(long owner,Uri uri,Func<string,Task<string>> execute){
        if(!policies.TryGetValue(owner,out var policy)||!policy.BlockAds||Exempt(policy,uri.AbsoluteUri)||uri.Scheme is not ("http" or "https"))return;
        var localFilters=policy.Filters;
        try{
            string[]? selected=null;
            if(policy.Advanced){
                // Only bounded class and ID names are collected. No web-message host bridge.
                const string collect="(()=>{const c=new Set(),i=new Set();let n=0;for(const e of document.querySelectorAll('[id],[class]')){if(e.id&&i.size<2048)i.add(e.id);for(const v of e.classList){if(c.size>=2048)break;c.add(v)}if(++n>=4000)break}return {host:location.hostname,classes:[...c],ids:[...i]}})()";
                using var data=JsonDocument.Parse(await execute(collect));
                if(closed||!policies.TryGetValue(owner,out var latest)||latest!=policy)return;
                var d=data.RootElement;
                if(d.ValueKind==JsonValueKind.Object&&string.Equals(d.GetProperty("host").GetString()?.TrimEnd('.'),uri.IdnHost.TrimEnd('.'),StringComparison.OrdinalIgnoreCase)){
                    var result=await BlockingWorker.Cosmetics(owner,policy.Source,uri.AbsoluteUri,d.GetProperty("classes").Clone(),d.GetProperty("ids").Clone());
                    if(result.ValueKind==JsonValueKind.Array)selected=result.EnumerateArray().Select(v=>v.GetString()!).ToArray();
                }
            }
            if(!closed&&policies.TryGetValue(owner,out var currentPolicy)&&currentPolicy==policy)await execute(localFilters.Script(uri,selected));
        }catch{}
    }
    private Task ApplyCosmetics(long owner,CoreWebView2 engine)=>Uri.TryCreate(engine.Source,UriKind.Absolute,out var uri)?ApplyCosmetics(owner,uri,async script=>await engine.ExecuteScriptAsync(script)):Task.CompletedTask;
    private string ExtensionIndex=>Path.Combine(Core.Data,$"extensions-{profile}.json");
    private Dictionary<string,string> ExtensionFolders(){
        try{return File.Exists(ExtensionIndex)?JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(ExtensionIndex))??new():new();}
        catch{return new();}
    }
    private void RememberExtension(string id,string? folder){
        var index=ExtensionFolders();if(folder==null)index.Remove(id);else index[id]=folder;
        var next=ExtensionIndex+".tmp";File.WriteAllText(next,JsonSerializer.Serialize(index));File.Move(next,ExtensionIndex,true);
    }
    private static string? ExtensionPage(string id,string folder,bool popup,bool side=false){
        try{
            using var manifest=JsonDocument.Parse(File.ReadAllText(Path.Combine(folder,"manifest.json")));
            var m=manifest.RootElement;
            string? page=null;
            if(side&&m.TryGetProperty("side_panel",out var sidePanel)&&sidePanel.TryGetProperty("default_path",out var sidePath))page=sidePath.GetString();
            else if(side&&m.TryGetProperty("sidebar_action",out var sidebar)&&sidebar.TryGetProperty("default_panel",out var sidebarPath))page=sidebarPath.GetString();
            else if(!side&&!popup&&m.TryGetProperty("options_ui",out var options)&&options.TryGetProperty("page",out var op))page=op.GetString();
            else if(!side&&!popup&&m.TryGetProperty("options_page",out var op2))page=op2.GetString();
            else if(!side&&popup)foreach(var key in new[]{"action","browser_action","page_action"})if(m.TryGetProperty(key,out var action)&&action.TryGetProperty("default_popup",out var pop)){page=pop.GetString();break;}
            if(string.IsNullOrWhiteSpace(page)||Uri.TryCreate(page,UriKind.Absolute,out _))return null;
            var result=new Uri(new Uri($"chrome-extension://{id}/"),page);
            return result.Host==id&&result.Scheme=="chrome-extension"?result.ToString():null;
        }catch{return null;}
    }
    private readonly Dictionary<long,CoreWebView2DownloadOperation> liveDownloads=[];
    private readonly Dictionary<long,(string Name,string Path,CoreWebView2DownloadOperation Operation)> privateDownloads=[];
    private readonly HashSet<long> publishingDownloads=[];
    private readonly string? startupUrl;
    private readonly string? smokeReport;
    private string Setting(string key,string fallback="") => settings.ValueKind==JsonValueKind.Object && settings.TryGetProperty(key,out var v) ? v.GetString()??fallback : fallback;
    private void ReadChromeSettings(){
        settings=Core.Call("settings",("profile",profile));blockAds=Setting("ad_block")=="true";ReadCustomization();
        root.RequestedTheme=(Ui("theme") is "" or "legacy"?Setting("theme","system"):Ui("theme")) switch {"light"=>ElementTheme.Light,"dark" or "amoled"=>ElementTheme.Dark,_=>ElementTheme.Default};RefreshPalette();
    }
    private void ReadSettings(bool reuseFilters=false){
        ReadChromeSettings();
        if(reuseFilters&&policies.TryGetValue(profile,out var retained)){filters=retained.Filters;advancedReady=retained.Advanced;}else ReadFilters();
    }
    private async Task ReadSettingsForSwitch(bool reuseFilters){
        ReadChromeSettings();
        if(reuseFilters&&policies.TryGetValue(profile,out var retained)){filters=retained.Filters;advancedReady=retained.Advanced;return;}
        long owner=profile;var prefs=settings;
        var policy=await Task.Run(()=>BuildPolicy(owner,prefs));
        if(!closed&&profile==owner)InstallPolicy(owner,policy);
    }
    private void SetSetting(string key,string value){
        if(Setting(key)==value)return;
        Core.Call("set_setting",("profile",profile),("key",key),("value",value));
        bool affectsFilters=key is "ad_block" or "advanced_block" or "builtin_filters" or "filter_exceptions" or "https_only";
        if(key=="theme"||key=="toolbar"){ReadSettings(!affectsFilters);}
        else{
            settings=Core.Call("settings",("profile",profile));blockAds=Setting("ad_block")=="true";
            if(affectsFilters)ReadFilters();
        }
        if(key is "javascript" or "tracking" or "passwords")foreach(var t in tabs)if(t.View?.CoreWebView2 is { } e)ApplySettings(e,t);
        if(key=="tab_limit")Evict();
    }
    private void ApplySettings(CoreWebView2 e,Tab tab){
        var next=(Script:Setting("javascript","true")=="true",Tracking:Setting("tracking","true")=="true",Passwords:!tab.Private&&Setting("passwords")=="true");
        if(tab.AppliedSettings.HasValue&&tab.AppliedSettings.Value.Equals(next))return;
        e.Settings.IsScriptEnabled=next.Script;
        e.Profile.PreferredTrackingPreventionLevel=next.Tracking?CoreWebView2TrackingPreventionLevel.Strict:CoreWebView2TrackingPreventionLevel.None;
        e.Profile.IsPasswordAutosaveEnabled=next.Passwords;
        e.Profile.IsGeneralAutofillEnabled=next.Passwords;
        tab.AppliedSettings=next;
    }
    private static SolidColorBrush Brush(byte r,byte g,byte b)=>new(Color.FromArgb(255,r,g,b));

    private void RefreshPalette(bool onlyIfChanged=false){
        var snapshot=appearance.Read();
        var theme=root.ActualTheme;
        if(onlyIfChanged&&lastAppearance==snapshot&&lastAppearanceTheme==theme)return;
        lastAppearance=snapshot;lastAppearanceTheme=theme;
        palette.Update(theme,snapshot);ApplyCustomPalette();ApplyChromeSettings();
        root.Background=palette.HighContrast?null:palette.Surface;
        pageFrame.BorderBrush=palette.HighContrast?null:palette.Outline;sideFrame.BorderBrush=palette.HighContrast?null:palette.Outline;sideFrame.Background=palette.HighContrast?null:palette.Container;
        status.Foreground=palette.HighContrast?null:palette.OnSurface;
        address.Background=palette.HighContrast?null:palette.Container;
        address.Foreground=palette.HighContrast?null:palette.OnSurface;
        addressTray.Background=palette.HighContrast?null:palette.Container;
        startPage.Background=palette.HighContrast?null:palette.Surface;
        if(startPage.Visibility==Visibility.Visible)RenderStartPage();
        if(goButton!=null){goButton.Background=palette.HighContrast?null:palette.Primary;goButton.Foreground=palette.HighContrast?null:palette.OnPrimary;}
        profileButton.Background=palette.HighContrast?null:palette.SecondaryContainer;profileButton.Foreground=palette.HighContrast?null:palette.OnSecondaryContainer;
        RefreshTabs(true);
    }
    private bool appearanceRefreshQueued, layoutLoaded;
    private void AppearanceChanged(){
        if(closed||!layoutLoaded||appearanceRefreshQueued)return;
        appearanceRefreshQueued=true;
        if(!DispatcherQueue.TryEnqueue(()=>{
            appearanceRefreshQueued=false;
            if(closed)return;
            try{RefreshPalette(true);}catch(Exception e){StartupDiagnostics.Log("Refresh desktop appearance",e);}
        }))appearanceRefreshQueued=false;
    }

    internal BrowserWindow(string? url=null,string? report=null,bool startupOnly=false) {
        startupUrl=url;smokeReport=report;
        StartupDiagnostics.Mark("Construct browser window");
        Title="Mooncell";
        try{AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory,"Assets","Mooncell.ico"));}catch(Exception e){StartupDiagnostics.Log("Window icon",e);}
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var top=new Grid{Padding=new Thickness(8,6,8,4),ColumnSpacing=5};
        top.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        top.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        top.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        top.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var scroller=new ScrollViewer{Content=tabStrip,HorizontalScrollMode=ScrollMode.Enabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden,VerticalScrollMode=ScrollMode.Disabled,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,MinWidth=0};
        // Keep the overview and new-tab buttons reachable, even when tabs overflow.
        var overviewBar=new Grid{ColumnSpacing=5};overviewBar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});overviewBar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});overviewBar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        allTabsButton=IconButton("tabs","All tabs",TabOverview);Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(allTabsButton,"All tabs");
        overviewBar.Children.Add(allTabsButton);Grid.SetColumn(scroller,1);overviewBar.Children.Add(scroller);
        stripAdd=IconButton("add","New tab",AddTab);Grid.SetColumn(stripAdd,2);overviewBar.Children.Add(stripAdd);top.Children.Add(overviewBar);
        scroller.SizeChanged+=(_,_)=>QueueTabStripLayout(true);
        tabStrip.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,e)=>{
            if(scroller.ScrollableWidth<=0)return;
            var properties=e.GetCurrentPoint(scroller).Properties;
            double delta=properties.MouseWheelDelta/120.0*Math.Max(56,stripTabWidth*.8);
            if(!properties.IsHorizontalMouseWheel)delta=-delta;
            var offset=Math.Clamp(scroller.HorizontalOffset+delta,0,scroller.ScrollableWidth);
            scroller.ChangeView(offset,null,null,true);e.Handled=true;
        }),true);
        Grid.SetColumn(profileButton,1);top.Children.Add(profileButton);
        profileButton.Click+=async(_,_)=>await Run(Profiles);
        var extensions=IconButton("extension","Extensions",async()=>{if(active?.Private==true)throw new InvalidOperationException("Open a regular tab first.");await ExtensionLauncher();});Grid.SetColumn(extensions,2);top.Children.Add(extensions);
        var more=IconButton("menu","Browser menu",Menu);Grid.SetColumn(more,3);top.Children.Add(more);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more,"Browser menu");
        customizationTop=top;customizationScroller=scroller;root.Children.Add(top);
        var toolbar=new Grid{Padding=new Thickness(8,0,8,6),ColumnSpacing=5};
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        toolbar.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        toolbar.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var controls=new StackPanel{Orientation=Orientation.Horizontal,Spacing=4};
        controls.Children.Add(IconButton("back","Back",()=>{if(active?.View?.CanGoBack==true)active.View.GoBack();return Task.CompletedTask;}));
        controls.Children.Add(IconButton("forward","Forward",()=>{if(active?.View?.CanGoForward==true)active.View.GoForward();return Task.CompletedTask;}));
        controls.Children.Add(IconButton("home","Start page",()=>Navigate("about:blank")));
        toolbar.Children.Add(controls);
        var addressRow=new Grid{ColumnSpacing=3};addressRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});addressRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});addressRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var searchGlyph=IconButton("search","Choose search engine",()=>EditSettings("search"));addressRow.Children.Add(searchGlyph);
        address.BorderThickness=new Thickness(0);address.Background=palette.Container;address.Padding=new Thickness(6,8,8,8);Grid.SetColumn(address,1);addressRow.Children.Add(address);var refresh=IconButton("reload","Refresh page",()=>{if(active?.Url=="about:blank")RenderStartPage();else active?.View?.Reload();return Task.CompletedTask;});Grid.SetColumn(refresh,2);addressRow.Children.Add(refresh);addressTray.Child=addressRow;
        Grid.SetColumn(addressTray,1);toolbar.Children.Add(addressTray);
        // Select the current URL once on entry, not on every click or edit.
        // The first pointer release may move the caret after GotFocus, so run
        // the final selection after that release has passed through TextBox.
        bool selectOnFirstRelease=false;
        string? focusText=null;
        void SelectFocusedAddress(string expected){
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
                if(!closed&&address.FocusState!=FocusState.Unfocused&&address.Text==expected)address.SelectAll();
            });
        }
        address.GotFocus+=(_,_)=>{
            focusText=address.Text;
            selectOnFirstRelease=address.FocusState==FocusState.Pointer;
            SelectFocusedAddress(focusText);
        };
        address.LostFocus+=(_,_)=>{selectOnFirstRelease=false;focusText=null;};
        address.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>{
            if(!selectOnFirstRelease)return;
            selectOnFirstRelease=false;
            if(focusText is string expected)SelectFocusedAddress(expected);
        }),true);
        address.AddHandler(UIElement.PointerCanceledEvent,new PointerEventHandler((_,_)=>{selectOnFirstRelease=false;}),true);
        address.KeyDown+=async(_,e)=>{if(e.Key==VirtualKey.Enter){e.Handled=true;await Run(()=>Navigate(address.Text));}};
        var go=IconButton("forward","Go",()=>Navigate(address.Text));goButton=go;Grid.SetColumn(go,2);toolbar.Children.Add(go);
        customizationToolbar=toolbar;customizationControls=controls;customizationRefresh=refresh;Grid.SetRow(toolbar,1);root.Children.Add(toolbar);
        browserArea.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        browserArea.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        browserArea.Children.Add(webHost);browserArea.Children.Add(startPage);Grid.SetColumn(sideFrame,1);browserArea.Children.Add(sideFrame);
        pageFrame.Child=browserArea;Grid.SetRow(pageFrame,2);root.Children.Add(pageFrame);
        root.SizeChanged+=(_,_)=>{if(sideView!=null){sideFrame.Width=Math.Clamp(root.ActualWidth*.35,220,400);if(root.ActualWidth<560)CloseExtensionSide();}};
        var footer=new StackPanel();footer.Children.Add(progress);footer.Children.Add(status);Grid.SetRow(footer,5);root.Children.Add(footer);
        appSurface.Children.Add(root);Content=appSurface;
        root.ActualThemeChanged+=(_,_)=>AppearanceChanged();
        try{appearance.Subscribe(WinRT.Interop.WindowNative.GetWindowHandle(this),AppearanceChanged);}
        catch(Exception e){StartupDiagnostics.Log("Install appearance notifications",e);}
        // Never rebuild the tab UI synchronously from a Window or XAML event.
        Activated+=(_,e)=>{if(e.WindowActivationState!=WindowActivationState.Deactivated)AppearanceChanged();};
        KeyboardAccelerator Shortcut(VirtualKey key,Func<Task> action,VirtualKeyModifiers modifiers=VirtualKeyModifiers.Control){
            var shortcut=new KeyboardAccelerator{Key=key,Modifiers=modifiers};
            shortcut.Invoked+=async(_,e)=>{e.Handled=true;await Run(action);};root.KeyboardAccelerators.Add(shortcut);return shortcut;
        }
        customKeys["key_address"]=Shortcut(VirtualKey.L,()=>{address.Focus(FocusState.Programmatic);address.SelectAll();return Task.CompletedTask;});
        customKeys["key_tab"]=Shortcut(VirtualKey.T,AddTab);
        Shortcut(VirtualKey.T,TabOverview,VirtualKeyModifiers.Control|VirtualKeyModifiers.Menu);
        Shortcut(VirtualKey.N,()=>AddTab(true),VirtualKeyModifiers.Control|VirtualKeyModifiers.Shift);
        customKeys["key_close"]=Shortcut(VirtualKey.W,()=>active==null?Task.CompletedTask:CloseTab(active));
        customKeys["key_reload"]=Shortcut(VirtualKey.R,()=>{active?.View?.Reload();return Task.CompletedTask;});
        Shortcut(VirtualKey.Tab,()=>CycleWorkspaceTab(1));
        Shortcut(VirtualKey.Tab,()=>CycleWorkspaceTab(-1),VirtualKeyModifiers.Control|VirtualKeyModifiers.Shift);
        Shortcut(VirtualKey.E,ExtensionLauncher,VirtualKeyModifiers.Control|VirtualKeyModifiers.Shift);
        bool launchStarted=false;
        root.Loaded+=(_,_)=>{
            if(launchStarted)return;launchStarted=true;
            layoutLoaded=true;
            // Defer startup until the window's Loaded/layout event has returned.
            if(!DispatcherQueue.TryEnqueue(async()=>{
                try{
                    if(closed)return;
                    StartupDiagnostics.Mark("Window loaded; initialize theme");
                    RefreshPalette();
                    if(smokeReport!=null){appLocked=false;if(startupOnly)await RunStartupSmoke(smokeReport);else await RunSmoke(smokeReport);}
                    else{
                        try{appLockEnabled=Core.Call("app_lock_status").GetBoolean();}
                        catch(Exception error){ShowAppLock(error.Message);return;}
                        if(appLockEnabled)ShowAppLock();
                        else{appLocked=false;await Run(async()=>{try{await Start();}catch(Exception error){StartupDiagnostics.Failure("Initialize browser",error);throw;}});}
                    }
                }catch(Exception error){StartupDiagnostics.Failure("Window loaded startup",error);}
            }))StartupDiagnostics.Failure("Queue startup",new InvalidOperationException("UI dispatcher unavailable"));
        };
        maintenanceTimer.Tick+=async(_,_)=>{try{await UpdateSubscriptions();}catch{}};maintenanceTimer.Start();
        Closed+=(_,_)=>{closed=true;DirectDownloads.PauseAll();lastAnimatedTab=null;maintenanceTimer.Stop();appearance.Dispose();CloseExtensionSide();foreach(var (id,download) in liveDownloads.ToList())try{if(id<0)download.Cancel();else if(download.State==CoreWebView2DownloadState.InProgress)download.Pause();}catch{} foreach(var tab in tabs.Concat(parkedProfiles.Values.SelectMany(x=>x)).ToList())Dispose(tab);parkedProfiles.Clear();};
    }
    private static FontIcon Glyph(string icon,double size=18)=>new(){FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,Glyph=icon switch{
        "back"=>"\uE72B","forward"=>"\uE72A","home"=>"\uE80F","reload"=>"\uE72C","menu"=>"\uE712","add"=>"\uE710","close"=>"\uE711","search"=>"\uE721","settings"=>"\uE713","extension"=>"\uEA86","bookmarks"=>"\uE734","history"=>"\uE81C","downloads"=>"\uE896","profile"=>"\uE77B","privacy"=>"\uE72E","sync"=>"\uE895","edit"=>"\uE70F","delete"=>"\uE74D","info"=>"\uE946","tabs"=>"\uE8A9","arrow"=>"\uE76C",_=>"\uE8A5"}};
    private Button IconButton(string icon,string label,Func<Task> action){
        var b=MakeButton("",action);b.Content=Glyph(icon);b.Width=38;b.MinWidth=0;b.Padding=new Thickness(6);b.MinHeight=34;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,label);ToolTipService.SetToolTip(b,label);return b;
    }
    private Button DialogRow(string icon,string title,string subtitle,Action action,bool enabled=true){
        var row=new Grid{ColumnSpacing=9};row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var ico=new Border{Child=Glyph(icon,19),CornerRadius=new CornerRadius(9),Width=30,Height=30};if(!palette.HighContrast){ico.Background=palette.SecondaryContainer;((FontIcon)ico.Child).Foreground=palette.OnSecondaryContainer;}row.Children.Add(ico);
        var labels=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center};
        labels.Children.Add(new TextBlock{Text=title,FontSize=14*UiScale,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
        if(subtitle.Length>0)labels.Children.Add(new TextBlock{Text=subtitle,FontSize=12*UiScale,Opacity=.75,TextWrapping=TextWrapping.Wrap});
        Grid.SetColumn(labels,1);row.Children.Add(labels);var arrow=Glyph("arrow",13);Grid.SetColumn(arrow,2);row.Children.Add(arrow);
        var b=new Button{Content=row,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,BorderThickness=new Thickness(0),Padding=new Thickness(8,5,8,5),CornerRadius=new CornerRadius(Math.Clamp(UiRadius*.45,4,12)),IsEnabled=enabled};
        if(!palette.HighContrast){b.Background=palette.Container;b.Foreground=palette.OnSurface;}
        b.Click+=(_,_)=>action();AttachPressMotion(b);Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(b,title);return b;
    }
    private void AddSection(StackPanel target,string title,params UIElement[] rows){
        target.Children.Add(new TextBlock{Text=title,FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,Margin=new Thickness(9,8,0,0),Foreground=palette.HighContrast?null:palette.Primary});
        var group=new StackPanel{Spacing=3};foreach(var element in rows)group.Children.Add(element);
        target.Children.Add(group);
    }
    private void RenderStartPage(){
        if(active==null)return;
        startPage.Children.Clear();startPage.Background=palette.HighContrast?null:palette.Surface;
        if(!active.Private&&!palette.HighContrast){if(ParseUiColor(Ui("wall_color")) is Color color)startPage.Background=new SolidColorBrush(color);if(Ui("wallpaper").Length>0){var image=new Image{Stretch=Stretch.UniformToFill};startPage.Children.Add(image);_=SetWallpaper(image,Ui("wallpaper"));startPage.Children.Add(new Border{Background=new SolidColorBrush(Color.FromArgb((byte)(255*(100-UiNum("brightness",100))/100),0,0,0))});}}
        if(!active.Private&&Ui("start_mode")=="blank")return;
        var page=new StackPanel{Spacing=16,MaxWidth=580,HorizontalAlignment=HorizontalAlignment.Center,Margin=new Thickness(20,36,20,30)};
        var logo=new Border{Width=84,Height=84,CornerRadius=new CornerRadius(30,20,30,20),HorizontalAlignment=HorizontalAlignment.Center,Child=new TextBlock{Text="M",FontSize=48,FontWeight=Microsoft.UI.Text.FontWeights.Bold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center}};
        if(!palette.HighContrast){logo.Background=palette.Primary;((TextBlock)logo.Child).Foreground=palette.OnPrimary;}else logo.BorderThickness=new Thickness(1);
        if(active.Private||UiOn("logo")){
            var hero=new Grid{ColumnSpacing=16,Padding=new Thickness(18)};
            hero.ColumnDefinitions.Add(new(){Width=GridLength.Auto});hero.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            logo.Width=64;logo.Height=64;((TextBlock)logo.Child).FontSize=36;hero.Children.Add(logo);
            var heroText=new StackPanel{Spacing=5,VerticalAlignment=VerticalAlignment.Center};
            heroText.Children.Add(new TextBlock{Text=active.Private?"Private browsing":"Mooncell",FontSize=28,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
            heroText.Children.Add(new TextBlock{Text=active.Private?"Private tabs are not saved after closing.":profileButton.Content?.ToString()??"Personal",Opacity=.75,TextWrapping=TextWrapping.Wrap});
            Grid.SetColumn(heroText,1);hero.Children.Add(heroText);
            var card=new Border{CornerRadius=new CornerRadius(30,12,30,12),Child=hero};if(!palette.HighContrast)card.Background=palette.Container;page.Children.Add(card);
        }
        else if(active.Private)page.Children.Add(ExtensionText("Private tabs are not saved after closing."));
        var homeSearch=new TextBox{PlaceholderText="Search or enter an address",CornerRadius=new CornerRadius(22),FontSize=17,MinHeight=48,HorizontalAlignment=HorizontalAlignment.Stretch};
        homeSearch.KeyDown+=async(_,ev)=>{if(ev.Key==VirtualKey.Enter){ev.Handled=true;await Run(()=>Navigate(homeSearch.Text));}};
        var searchRow=new Grid{ColumnSpacing=8};searchRow.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});searchRow.ColumnDefinitions.Add(new(){Width=GridLength.Auto});searchRow.Children.Add(homeSearch);
        var submit=IconButton("search","Search",()=>Navigate(homeSearch.Text));Grid.SetColumn(submit,1);searchRow.Children.Add(submit);if(active.Private||UiOn("start_search",true)&&Ui("search_position")!="bottom"){if(Ui("search_position")=="top")page.Children.Insert(0,searchRow);else page.Children.Add(searchRow);}
        if(!active.Private&&UiOn("clock",false))page.Children.Add(new TextBlock{Text=DateTime.Now.ToShortTimeString(),FontSize=30,HorizontalAlignment=HorizontalAlignment.Center});
        if(!active.Private&&UiOn("date",false))page.Children.Add(new TextBlock{Text=DateTime.Now.ToLongDateString(),HorizontalAlignment=HorizontalAlignment.Center});
        if(!active.Private&&UiOn("shortcuts")){
            var quick=new Grid{ColumnSpacing=8};
            var actions=new (string Label,Func<Task> Action)[]{("Bookmarks",()=>Records("bookmarks")),("History",()=>Records("history")),("Downloads",Downloads)};
            for(int i=0;i<actions.Length;i++){quick.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});var button=MakeButton(actions[i].Label,actions[i].Action);button.HorizontalAlignment=HorizontalAlignment.Stretch;Grid.SetColumn(button,i);quick.Children.Add(button);}
            page.Children.Add(quick);
            var header=new Grid{ColumnSpacing=10,Margin=new Thickness(0,8,0,0)};header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            header.Children.Add(new TextBlock{Text="Quick sites",FontSize=18,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,VerticalAlignment=VerticalAlignment.Center});var edit=IconButton("edit","Manage shortcuts",ManageShortcuts);Grid.SetColumn(edit,1);header.Children.Add(edit);page.Children.Add(header);
            var tiles=new List<(string Title,string Mark,Func<Task> Action)>();
            foreach(var record in Core.Call("shortcuts",("profile",profile)).EnumerateArray()){
                string title=record.GetProperty("title").GetString()!,url=record.GetProperty("url").GetString()!;
                tiles.Add((title,title[..1].ToUpperInvariant(),()=>Navigate(url)));
            }
            tiles.Add(("Add site","add",ManageShortcuts));
            int columns=UiNum("shortcut_columns",4);double tileSize=Ui("shortcut_size") switch{"small"=>38,"large"=>68,_=>54};foreach(var group in tiles.Chunk(columns)){
                var row=new Grid{ColumnSpacing=8};for(int i=0;i<columns;i++)row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                for(int i=0;i<group.Length;i++){
                    var entry=group[i];var tile=new StackPanel{Spacing=7,HorizontalAlignment=HorizontalAlignment.Center};
                    var mark=new Border{Width=tileSize,Height=tileSize,CornerRadius=new CornerRadius(UiRadius*.75),HorizontalAlignment=HorizontalAlignment.Center};
                    mark.Child=entry.Mark is "bookmarks" or "add"?Glyph(entry.Mark,24):new TextBlock{Text=entry.Mark,FontSize=25,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
                    if(!palette.HighContrast)mark.Background=palette.SecondaryContainer;tile.Children.Add(mark);tile.Children.Add(new TextBlock{Text=entry.Title,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis,TextAlignment=TextAlignment.Center,MaxWidth=100});
                    var b=MakeButton("",entry.Action);b.Content=tile;b.HorizontalAlignment=HorizontalAlignment.Stretch;b.HorizontalContentAlignment=HorizontalAlignment.Center;b.Padding=new Thickness(4,10,4,10);b.BorderThickness=new Thickness(0);if(!palette.HighContrast)b.Background=palette.Container;
                    Grid.SetColumn(b,i);row.Children.Add(b);
                }
                page.Children.Add(row);
            }
        }
        if(!active.Private&&UiOn("recent",false))foreach(var record in Core.Call("history",("profile",profile)).EnumerateArray().Take(5)){var url=record.GetProperty("url").GetString()!;page.Children.Add(MakeButton(url,()=>Navigate(url)));}
        if(!active.Private&&UiOn("start_search",true)&&Ui("search_position")=="bottom")page.Children.Add(searchRow);
        var scroll=new ScrollViewer{Content=page,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};Enter(scroll);startPage.Children.Add(scroll);
    }
    private Tab? renderedStartTab;
    private void UpdateStartPage(){
        var show=active?.Url=="about:blank";
        var visibility=show?Visibility.Visible:Visibility.Collapsed;
        if(startPage.Visibility!=visibility)startPage.Visibility=visibility;
        var webVisibility=show?Visibility.Collapsed:Visibility.Visible;
        if(webHost.Visibility!=webVisibility)webHost.Visibility=webVisibility;
        if(show){if(renderedStartTab!=active){renderedStartTab=active;RenderStartPage();}}
        else{renderedStartTab=null;if(startPage.Children.Count>0)startPage.Children.Clear();}
    }
    private async Task ManageShortcuts(){
        if(active?.Private==true)return;
        while(!closed){
            var panel=Panel();var title=new TextBox{Header="Name",PlaceholderText="My site"};var url=new TextBox{Header="Website URL",PlaceholderText="https://example.org"};panel.Children.Add(title);panel.Children.Add(url);
            var d=Dialog("Start page shortcuts",Scroll(panel));d.PrimaryButtonText="Add shortcut";long? remove=null;bool reordered=false;
            foreach(var row in Core.Call("shortcuts",("profile",profile)).EnumerateArray()){
                var id=row.GetProperty("id").GetInt64();var label=row.GetProperty("title").GetString()!;var address=row.GetProperty("url").GetString()!;
                panel.Children.Add(DialogRow("delete",label,address,()=>{remove=id;d.Hide();}));var order=new StackPanel{Orientation=Orientation.Horizontal};foreach(var dir in new[]{-1,1}){var b=new Button{Content=dir<0?"Move up":"Move down"};b.Click+=(_,_)=>{Core.Call("shortcut_move",("profile",profile),("id",id),("direction",dir));reordered=true;d.Hide();};order.Children.Add(b);}panel.Children.Add(order);
            }
            var result=await d.ShowAsync();
            if(reordered){if(startPage.Visibility==Visibility.Visible)RenderStartPage();continue;}
            if(remove.HasValue){Core.Call("shortcut_remove",("profile",profile),("id",remove.Value));if(startPage.Visibility==Visibility.Visible)RenderStartPage();continue;}
            if(result!=ContentDialogResult.Primary)return;
            var destination=url.Text.Trim();if(!destination.Contains("://"))destination="https://"+destination;
            Core.Call("shortcut_add",("profile",profile),("title",title.Text),("url",destination));if(startPage.Visibility==Visibility.Visible)RenderStartPage();
        }
    }
    private Button MakeButton(string label,Func<Task> action) {
        var b=new Button{Content=label,CornerRadius=new CornerRadius(UiRadius*.83),Padding=new Thickness(14*UiDensity,9*UiDensity,14*UiDensity,9*UiDensity),MinHeight=38,FontSize=14*UiScale,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
        b.Click+=async(_,_)=>await Run(action);AttachPressMotion(b);
        return b;
    }
    private void AttachPressMotion(Button button){
        // Animate only the chrome, never the embedded webpage; no waiting before Click.
        var transform=new CompositeTransform();button.RenderTransformOrigin=new Windows.Foundation.Point(.5,.5);button.RenderTransform=transform;
        Storyboard? current=null;
        void Scale(double value){
            var x=transform.ScaleX;var y=transform.ScaleY;current?.Stop();
            transform.ScaleX=x;transform.ScaleY=y;
            if(!MotionEnabled){transform.ScaleX=transform.ScaleY=1;return;}
            var board=new Storyboard();
            foreach(var property in new[]{nameof(CompositeTransform.ScaleX),nameof(CompositeTransform.ScaleY)}){
                var animation=new DoubleAnimation{From=property==nameof(CompositeTransform.ScaleX)?x:y,To=value,Duration=new Duration(TimeSpan.FromMilliseconds((value<1?85:145)*100d/Math.Max(1,UiNum("motion",100)))),EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
                Storyboard.SetTarget(animation,transform);Storyboard.SetTargetProperty(animation,property);board.Children.Add(animation);
            }
            current=board;board.Completed+=(_,_)=>{if(current!=board)return;board.Stop();current=null;transform.ScaleX=transform.ScaleY=value;};board.Begin();
        }
        button.AddHandler(UIElement.PointerPressedEvent,new PointerEventHandler((_,_)=>Scale(.97)),true);
        button.AddHandler(UIElement.PointerReleasedEvent,new PointerEventHandler((_,_)=>Scale(1)),true);
        button.PointerCanceled+=(_,_)=>Scale(1);
        button.PointerCaptureLost+=(_,_)=>Scale(1);
        button.PointerExited+=(_,_)=>Scale(1);
        button.Unloaded+=(_,_)=>{current?.Stop();current=null;transform.ScaleX=transform.ScaleY=1;};
    }
    private async Task Run(Func<Task> action) {
        if(busy || closed || prompting || appLocked)return;
        busy=true;
        try { await action(); }
        catch(Exception e) { status.Text=e.Message; }
        finally {busy=false;}
    }
    // A short installed-app smoke test: no external websites, no real user profile.
    private async Task RunStartupSmoke(string report){
        var results=new Dictionary<string,object>();
        try{
            await Start();
            var engine=active?.View?.CoreWebView2??throw new InvalidOperationException("No web engine");
            StartupDiagnostics.Mark("Render startup test page");
            webHost.Visibility=Visibility.Visible;startPage.Visibility=Visibility.Collapsed;
            engine.NavigateToString("<html><title>Mooncell startup</title><body>OK</body></html>");
            var deadline=DateTime.UtcNow.AddSeconds(20);
            while(DateTime.UtcNow<deadline){
                try{if(JsonSerializer.Deserialize<string>(await engine.ExecuteScriptAsync("document.title"))=="Mooncell startup"){
                    results["passed"]=true;results["webview"]=true;break;
                }}catch{}
                await Task.Delay(200);
            }
            if(!results.ContainsKey("passed"))throw new InvalidOperationException("WebView2 did not render the startup test page");
        }catch(Exception error){results["passed"]=false;results["error"]=error.ToString();StartupDiagnostics.Log("Startup smoke",error);}
        finally{StartupDiagnostics.WriteTestReport(report,results);StartupDiagnostics.Mark("Close startup test window");Close();}
    }
    private async Task RunSmoke(string report){
        var results=new Dictionary<string,object>();
        try{
            await Start();
            var engine=active?.View?.CoreWebView2??throw new InvalidOperationException("No web engine");
            async Task NavigateCheck(Action navigate,string title){
                navigate();
                var until=DateTime.UtcNow.AddSeconds(30);
                while(DateTime.UtcNow<until){
                    await Task.Delay(250);
                    try{if(JsonSerializer.Deserialize<string>(await engine.ExecuteScriptAsync("document.title"))==title)return;}catch{}
                }
                throw new InvalidOperationException("Expected rendered title not found: "+title);
            }
            await NavigateCheck(()=>engine.NavigateToString("<html><title>NativeBrowser smoke</title><body>WebView2</body></html>"),"NativeBrowser smoke");
            results["webview"]=true;
            var second=Core.Call("create_profile",("name","Smoke separate")).GetInt64();
            Core.Call("bookmark",("profile",1L),("url","https://example.org/"),("title","Smoke"));
            if(Core.Call("bookmarks",("profile",second)).GetArrayLength()!=0)throw new InvalidOperationException("Profile isolation failed");
            results["rust_profile_scope"]=true;
            var rules=Core.Call("filter_set",("profile",1L),("rules","||example.org/ads/$image\nexample.org##.ad"));
            var filter=new ContentFilters(rules);
            if(!filter.Blocks(new Uri("https://example.org/ads/a.png"),"Image")||filter.Blocks(new Uri("https://example.org/ads/a.png"),"Script")||!filter.Select("example.org").Contains(".ad"))throw new InvalidOperationException("Filter integration failed");
            results["filter_integration"]=true;
            Core.Call("engine_configure",("profile",1L),("rules","||ads.example.com^$third-party\n||example.org/track*pixel^$image"));
            var matched=Core.Call("engine_check",("profile",1L),("url","https://ads.example.com/a.js"),("source","https://example.org/"),("type","script"),("method","GET"));
            if(!matched.GetBoolean())throw new InvalidOperationException("Advanced Rust matcher failed");
            Core.Call("engine_clear",("profile",1L));results["advanced_filter_integration"]=true;
            // Synthetic cookie only: verify that transfer respects profile ownership.
            await WithCookieManager(second,manager=>{
                var c=manager.CreateCookie("mooncell smoke".Replace(" ","_"),"isolated","example.org","/");
                c.IsHttpOnly=true;c.IsSecure=true;c.Expires=DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
                manager.AddOrUpdateCookie(c);return Task.FromResult(true);
            });
            var cookieRows=await ExportCookies();var originalIds=Core.Call("profiles").EnumerateArray().Select(x=>x.GetProperty("id").GetInt64()).ToHashSet();
            var snapshot=await Task.Run(()=>Core.Call("export_workspace",("password","native-smoke-password"),("sections",new[]{"bookmarks","cookies"}),("cookies",cookieRows)).GetString()!);
            var preview=await Task.Run(()=>Core.Call("preview_workspace",("password","native-smoke-password"),("backup",snapshot)));
            if(preview.GetProperty("cookies").GetInt32()<1)throw new InvalidOperationException("Cookie backup failed");
            var restored=await Task.Run(()=>Core.Call("restore_workspace",("password","native-smoke-password"),("backup",snapshot),("sections",new[]{"bookmarks","cookies"})));
            var cookieReport=await RestoreCookies(restored.GetProperty("cookies"));
            if(cookieReport.Restored<1||cookieReport.Failed!=0)throw new InvalidOperationException("Cookie restoration failed");
            var imported=Core.Call("profiles").EnumerateArray().Where(x=>!originalIds.Contains(x.GetProperty("id").GetInt64())).ToArray();
            var importedSecond=imported.First(x=>x.GetProperty("name").GetString()!.StartsWith("Smoke separate")).GetProperty("id").GetInt64();
            var check=await WithCookieManager(importedSecond,async manager=>(await manager.GetCookiesAsync("https://example.org/")).Any(c=>c.Name=="mooncell_smoke"&&c.Value=="isolated"&&c.IsHttpOnly&&c.IsSecure));
            if(!check)throw new InvalidOperationException("Restored isolated cookie missing");
            results["workspace_backup_cookie_roundtrip"]=true;
            var folder=Path.Combine(Core.Data,"smoke-extension");Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"manifest.json"),"{\"manifest_version\":3,\"name\":\"NativeBrowser smoke extension\",\"version\":\"1.0\",\"action\":{\"default_popup\":\"popup.html\"}}");
            File.WriteAllText(Path.Combine(folder,"popup.html"),"<html><title>Extension smoke</title><body>Extension page</body></html>");
            var extension=await engine.Profile.AddBrowserExtensionAsync(folder);
            try{
                results["extension_install"]=true;
                var page=ExtensionPage(extension.Id,folder,true)??throw new InvalidOperationException("No extension page");
                await NavigateCheck(()=>engine.Navigate(page),"Extension smoke");
                results["extension_page"]=true;
            }finally{await extension.RemoveAsync();}
            results["passed"]=true;
        }catch(Exception e){results["passed"]=false;results["error"]=e.ToString();}
        finally{
            File.WriteAllText(report,JsonSerializer.Serialize(results));
            Close();
        }
    }

    private bool startupComplete;
    private void ShowAppLock(string error=""){
        appLocked=true;
        _=StopPicker();
        root.Visibility=Visibility.Collapsed;
        if(unlockOverlay!=null)appSurface.Children.Remove(unlockOverlay);
        var panel=new StackPanel{Spacing=12,Width=340,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center};
        panel.Children.Add(Glyph("privacy",48));
        panel.Children.Add(new TextBlock{Text="Mooncell is locked",FontSize=27,TextWrapping=TextWrapping.Wrap});
        var password=new PasswordBox{Header="PIN or password",CornerRadius=new CornerRadius(16)};
        var message=new TextBlock{Text=error,TextWrapping=TextWrapping.Wrap};
        var unlock=new Button{Content="Unlock",HorizontalAlignment=HorizontalAlignment.Stretch,CornerRadius=new CornerRadius(18)};
        var countdown=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var lockTimer=new Microsoft.UI.Xaml.DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        bool checking=false;
        void RefreshLock(){
            try{var info=Core.Call("app_lock_details");long retry=info.GetProperty("remaining_seconds").GetInt64();
                countdown.Text=retry>0?"Try again in "+TimeSpan.FromSeconds(retry).ToString(@"hh\:mm\:ss"):info.GetProperty("attempts_left").GetInt64()+" attempts remaining";
                unlock.IsEnabled=password.IsEnabled=!checking&&retry==0;
            }catch{unlock.IsEnabled=password.IsEnabled=false;}
        }
        lockTimer.Tick+=(_,_)=>{if(closed||!appLocked||unlockOverlay?.Child!=panel){lockTimer.Stop();return;}if(!checking)RefreshLock();};
        RefreshLock();lockTimer.Start();
        panel.Children.Add(password);panel.Children.Add(countdown);panel.Children.Add(message);panel.Children.Add(unlock);
        unlockOverlay=new Border{Background=palette.Surface,Child=panel};
        appSurface.Children.Add(unlockOverlay);Enter(panel);
        async Task Attempt(){
            if(!unlock.IsEnabled||string.IsNullOrEmpty(password.Password))return;
            checking=true;unlock.IsEnabled=false;password.IsEnabled=false;var secret=password.Password;password.Password="";
            try{
                bool ok=await Task.Run(()=>Core.Call("app_lock_verify",("password",secret)).GetBoolean());
                if(closed)return;
                if(!ok){message.Text="Incorrect PIN or password";return;}
                lockTimer.Stop();appLocked=false;
                if(unlockOverlay!=null){appSurface.Children.Remove(unlockOverlay);unlockOverlay=null;}
                root.Visibility=Visibility.Visible;
                if(!startupComplete)await Run(Start);
            }catch(Exception e){message.Text=e.Message;}
            finally{checking=false;if(appLocked)RefreshLock();}
        }
        unlock.Click+=async(_,_)=>await Attempt();
        password.KeyDown+=async(_,e)=>{if(e.Key==VirtualKey.Enter){e.Handled=true;await Attempt();}};
        password.Loaded+=(_,_)=>password.Focus(FocusState.Programmatic);
    }
    private Tab? pickerTab;
    private string pickerUrl="";
    private async Task StopPicker(){
        var engine=pickerTab?.View?.CoreWebView2;pickerTab=null;pickerUrl="";
        if(engine!=null)try{await engine.ExecuteScriptAsync("window.__mooncellPicker?.stop()");}catch{}
    }
    private async Task PickElement(){
        var tab=active;var engine=tab?.View?.CoreWebView2;
        if(tab==null||engine==null||tab.Private||appLocked||!Uri.TryCreate(tab.Url,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https"))return;
        if(pickerTab!=tab||pickerUrl!=tab.Url){
            await StopPicker();pickerTab=tab;pickerUrl=tab.Url;
            await engine.ExecuteScriptAsync(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"element-picker.js")));
            status.Text="Click an element, then choose Save picked element from the menu.";return;
        }
        var owner=profile;var url=pickerUrl;
        using var result=JsonDocument.Parse(await engine.ExecuteScriptAsync("({selector:window.__mooncellPicker?.selector||'',host:location.hostname})"));
        if(appLocked||active!=tab||profile!=owner||tab.Url!=url||pickerTab!=tab)return;
        var selector=result.RootElement.GetProperty("selector").GetString()??"";
        var host=uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        if(selector.Length==0||!string.Equals(result.RootElement.GetProperty("host").GetString()?.TrimEnd('.'),host,StringComparison.OrdinalIgnoreCase)){status.Text="Select an element first.";return;}
        Core.Call("filter_add_cosmetic",("profile",owner),("domain",host),("selector",selector));
        await StopPicker();ReadFilters();tab.View?.Reload();status.Text="Element blocking rule saved";
    }
    private async Task AppLockSettings(){
        var info=Core.Call("app_lock_details");
        var panel=Panel();
        panel.Children.Add(new TextBlock{Text="Device-local access control. Credentials and lockouts are not in portable backups.",TextWrapping=TextWrapping.Wrap});
        var current=new PasswordBox{Header="Current PIN or password"};
        var password=new PasswordBox{Header="New PIN or password (6+ characters; blank to keep)"};
        var confirm=new PasswordBox{Header="Confirm new PIN or password"};
        var attempts=new NumberBox{Header="Maximum incorrect attempts",Minimum=1,Maximum=20,Value=info.GetProperty("max_attempts").GetInt32(),SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact};
        var minutes=new NumberBox{Header="Lockout duration (minutes)",Minimum=1,Maximum=1440,Value=info.GetProperty("minutes").GetInt32(),SpinButtonPlacementMode=NumberBoxSpinButtonPlacementMode.Compact};
        var progressive=new ToggleSwitch{Header="Progressive lockout (doubles, up to 24 hours)",IsOn=info.GetProperty("progressive").GetBoolean()};
        if(appLockEnabled)panel.Children.Add(current);
        panel.Children.Add(attempts);panel.Children.Add(minutes);panel.Children.Add(progressive);panel.Children.Add(password);panel.Children.Add(confirm);
        var d=Dialog("App lock",Scroll(panel));d.PrimaryButtonText=appLockEnabled?"Save":"Enable";
        if(appLockEnabled)d.SecondaryButtonText="Disable";
        var result=await d.ShowAsync();
        if(result==ContentDialogResult.None)return;
        var old=current.Password;var next=password.Password;var repeat=confirm.Password;
        current.Password=password.Password=confirm.Password="";
        bool disable=result==ContentDialogResult.Secondary;
        bool policyOnly=appLockEnabled&&next.Length==0&&repeat.Length==0;
        if(!disable&&(!policyOnly&&(next.Length<6||next!=repeat)||!double.IsFinite(attempts.Value)||!double.IsFinite(minutes.Value)||attempts.Value!=Math.Truncate(attempts.Value)||minutes.Value!=Math.Truncate(minutes.Value)||attempts.Value<1||attempts.Value>20||minutes.Value<1||minutes.Value>1440)){status.Text="Check the PIN confirmation, attempt limit and duration.";return;}
        if(appLockEnabled&&string.IsNullOrEmpty(old)){status.Text="Current PIN or password required.";return;}
        try{
            int max=(int)attempts.Value,min=(int)minutes.Value;bool escalate=progressive.IsOn;
            bool ok=await Task.Run(()=>disable?Core.Call("app_lock_disable",("current",old)).GetBoolean():Core.Call(policyOnly?"app_lock_configure":"app_lock_set",("current",old),("password",next),("max_attempts",max),("minutes",min),("progressive",escalate)).GetBoolean());
            if(ok){appLockEnabled=!disable;status.Text=disable?"App lock disabled":"App lock settings saved";}
            else status.Text="Incorrect current PIN or password";
        }catch(Exception e){status.Text=e.Message;}
        if(appLockEnabled){var state=Core.Call("app_lock_details");if(state.GetProperty("remaining_seconds").GetInt64()>0)ShowAppLock();else status.Text+=" · "+state.GetProperty("attempts_left").GetInt64()+" attempts left";}
    }
    private async Task Start() {
        StartupDiagnostics.Mark("Initialize data and Rust core");
        Directory.CreateDirectory(Core.Data);CleanupRetiredSync();
        try{Directory.Delete(Path.Combine(Core.Data,"downloads","private-staging"),true);}catch{}
        var options=new CoreWebView2EnvironmentOptions{AreBrowserExtensionsEnabled=true};
        StartupDiagnostics.Mark("Create WebView2 environment");
        environment=await CoreWebView2Environment.CreateWithOptionsAsync(null,Path.Combine(Core.Data,"WebView"),options);
        StartupDiagnostics.Mark("Restore workspace");
        var saved=Path.Combine(Core.Data,"profile.txt");
        if(File.Exists(saved)&&long.TryParse(File.ReadAllText(saved),out long id))profile=id;
        var profiles=Core.Call("profiles").EnumerateArray().ToArray();
        if(!profiles.Any(x=>x.GetProperty("id").GetInt64()==profile))profile=profiles[0].GetProperty("id").GetInt64();
        var workspace=Core.Call("workspace_selection");
        var owner=workspace.GetProperty("profile").GetInt64();
        if(owner>0&&profiles.Any(x=>x.GetProperty("id").GetInt64()==owner))profile=owner;
        foreach(var item in profiles)Core.Call("downloads_recover",("profile",item.GetProperty("id").GetInt64()));
        await SwitchProfile(profile);
        if(Uri.TryCreate(startupUrl,UriKind.Absolute,out var u)&&(u.Scheme=="https"||u.Scheme=="http"))await RequestNewTab(u.ToString());
        status.Text="Ready";startupComplete=true;RefreshTabs();StartupDiagnostics.Mark("Browser ready");if(!StartupDiagnostics.IsTestLaunch)DispatcherQueue.TryEnqueue(async()=>{try{await UpdateSubscriptions();}catch{}});
    }
    private void CheckProfileSwitch(){
        if(tabs.Any(t=>t.Private))throw new InvalidOperationException("Close private tabs before switching profiles.");
        if(liveDownloads.Values.Any(x=>x.State==CoreWebView2DownloadState.InProgress))throw new InvalidOperationException("Wait for or cancel active downloads before switching profiles.");
    }
    private async Task SwitchProfile(long id,long? target=null) {
        CheckProfileSwitch();
        if(target.HasValue&&!Core.Call("select_tab",("profile",id),("id",target.Value)).GetBoolean())throw new InvalidOperationException("Tab no longer exists.");
        _=CapturePreview();
        CloseExtensionSide();
        var existing=Core.Call("profiles").EnumerateArray().Select(x=>x.GetProperty("id").GetInt64()).ToHashSet();
        if(id!=profile&&tabs.Count>0&&existing.Contains(profile)){
            // Keep controllers alive. Their request/HTTPS rules are keyed by the
            // owning profile, so no active-profile settings leak across switches.
            foreach(var t in tabs)if(t.View is { } view)view.Visibility=Visibility.Collapsed;
            parkedProfiles[profile]=tabs.ToList();
        }else foreach(var t in tabs)Dispose(t);
        foreach(var key in parkedProfiles.Keys.Where(key=>!existing.Contains(key)).ToArray()){
            foreach(var t in parkedProfiles[key])Dispose(t);parkedProfiles.Remove(key);
        }
        // Keep paused regular engine operations while their profile is parked.
        privateDownloads.Clear();
        var reuseFilters=id!=profile;tabs.Clear();active=null;profile=id;await ReadSettingsForSwitch(reuseFilters);if(closed)return;
        if(!DirectDownloads.ActiveFor(id))Core.Call("downloads_recover",("profile",id));
        File.WriteAllText(Path.Combine(Core.Data,"profile.txt"),id.ToString());
        profileButton.Content=Core.Call("profiles").EnumerateArray().First(x=>x.GetProperty("id").GetInt64()==id).GetProperty("name").GetString();
        parkedProfiles.Remove(id,out var cached);
        foreach(var row in Core.Call("tabs",("profile",profile)).EnumerateArray()){
            var key=row.GetProperty("id").GetInt64();var url=row.GetProperty("url").GetString()!;
            var t=cached?.FirstOrDefault(x=>x.Id==key&&(x.Url==url||x.PendingUrl==url))??new Tab(key,url,row.GetProperty("title").GetString()!);
            t.Group=row.GetProperty("group").GetString()!;t.Pinned=row.GetProperty("pinned").GetBoolean();tabs.Add(t);
        }
        if(cached!=null)foreach(var t in cached.Where(t=>!tabs.Contains(t)))Dispose(t);
        if(tabs.Count==0)await AddTab(false);else {var chosen=Core.Call("active_tab",("profile",id)).GetInt64();var selectedTab=tabs.FirstOrDefault(t=>t.Id==chosen)??tabs[0];await Select(selectedTab,selectionRecorded:target==selectedTab.Id);}
    }
    private void Dispose(Tab t) {
        if(t.View is null)return;
        webHost.Children.Remove(t.View);
        t.View.Close();t.View=null;t.AppliedSettings=null;
    }
    private Tab AllocateTab(bool privateMode,string url,bool activate=false){
        var id=privateMode?nextPrivate--:Core.Call("new_tab",("profile",profile),("url",url),("activate",activate)).GetInt64();
        var t=new Tab(id,url,"",privateMode);tabs.Add(t);return t;
    }
    private Task AddTab()=>RequestNewTab();
    private async Task RequestNewTab(string? url=null){
        var profiles=Core.Call("profiles").EnumerateArray().ToArray();
        long? choice=profiles.Length<=1?profile:null;
        if(!choice.HasValue){
            var panel=Panel();var d=Dialog("Open tab in…",Scroll(panel));
            foreach(var p in profiles){
                long id=p.GetProperty("id").GetInt64();
                var b=DialogRow("profile",p.GetProperty("name").GetString()!,id==profile?"Current profile":"Open in this profile",()=>{choice=id;d.Hide();});panel.Children.Add(b);
            }
            await d.ShowAsync();
        }
        if(!choice.HasValue)return;
        if(choice.Value==profile){await AddTab(false,url);return;}
        CheckProfileSwitch();
        var settings=Core.Call("settings",("profile",choice.Value));
        var home=settings.TryGetProperty("homepage",out var h)?h.GetString():null;
        var initial=url??(string.IsNullOrWhiteSpace(home)?"about:blank":home);
        var tab=Core.Call("new_tab",("profile",choice.Value),("url",initial),("activate",true)).GetInt64();
        await SwitchProfile(choice.Value,tab);
    }
    private long previewGeneration;
    private string PreviewPath(long p,long id)=>Path.Combine(Core.Data,"tab-previews",p.ToString(),id+".jpg");
    private async Task CapturePreview(){
        var t=active;var view=t?.View;var engine=view?.CoreWebView2;var p=profile;var url=t?.Url;
        if(t==null||t.Private||view==null||engine==null||t.Url=="about:blank"||t.PreviewInFlight)return;
        long now=Environment.TickCount64;
        if(t.LastPreviewUrl==url&&now-t.LastPreviewTime<2500)return;
        t.PreviewInFlight=true;t.LastPreviewUrl=url;t.LastPreviewTime=now;
        long generation=previewGeneration,revision=t.PreviewRevision;
        bool StillValid()=>!closed&&generation==previewGeneration&&revision==t.PreviewRevision&&t.View==view&&t.Url==url&&(profile==p&&tabs.Contains(t)||parkedProfiles.TryGetValue(p,out var parked)&&parked.Contains(t));
        try{
            // WinUI WebView2 is projected through WinRT, not the desktop .NET API.
            using var stream=new Windows.Storage.Streams.InMemoryRandomAccessStream();
            await engine.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Jpeg,stream);
            if(!StillValid()||stream.Size==0||stream.Size>3*1024*1024)return;
            uint size=(uint)stream.Size;
            using var reader=new Windows.Storage.Streams.DataReader(stream.GetInputStreamAt(0));
            if(await reader.LoadAsync(size)!=size)return;
            var bytes=new byte[(int)size];reader.ReadBytes(bytes);
            // The user may have switched profiles while awaiting the stream read.
            if(!StillValid())return;
            var path=PreviewPath(p,t.Id);var temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                await Task.Run(async()=>{Directory.CreateDirectory(Path.GetDirectoryName(path)!);await File.WriteAllBytesAsync(temporary,bytes).ConfigureAwait(false);});
                // The durable preview is swapped only while this exact page still exists.
                if(StillValid())File.Move(temporary,path,true);
            }finally{try{File.Delete(temporary);}catch{}}
        }catch{/* Preview is optional; the durable tab record is independent. */}
        finally{t.PreviewInFlight=false;}
    }
    private record WorkspaceTab(long Id,long Owner,string Profile,string Url,string Title,bool Private,bool Pinned);
    private List<WorkspaceTab> WorkspaceTabs(){
        var list=Core.Call("all_tabs").EnumerateArray().Select(row=>new WorkspaceTab(row.GetProperty("id").GetInt64(),row.GetProperty("profile").GetInt64(),row.GetProperty("profile_name").GetString()!,row.GetProperty("url").GetString()!,row.GetProperty("title").GetString()!,false,row.GetProperty("pinned").GetBoolean())).ToList();
        list.AddRange(tabs.Where(t=>t.Private).Select(t=>new WorkspaceTab(t.Id,profile,profileButton.Content?.ToString()??"Profile",t.Url,t.Title,true,t.Pinned)));
        return list;
    }
    private async Task CycleWorkspaceTab(int direction){
        if(active==null)return;
        var rows=WorkspaceTabs().Where(t=>t.Private==active.Private).ToArray();
        int index=Array.FindIndex(rows,t=>t.Id==active.Id&&t.Owner==profile);
        if(index<0||rows.Length<2)return;
        await OpenWorkspaceTab(rows[(index+direction+rows.Length)%rows.Length]);
    }
    private static string TabTitle(WorkspaceTab t)=>string.IsNullOrWhiteSpace(t.Title)?(t.Url=="about:blank"?"New tab":t.Url):t.Title;
    private async Task OpenWorkspaceTab(WorkspaceTab t){
        if(t.Owner==profile){var local=tabs.FirstOrDefault(x=>x.Id==t.Id);if(local!=null)await Select(local);}
        else await SwitchProfile(t.Owner,t.Id);
    }
    private async Task CloseWorkspaceTab(WorkspaceTab t){
        if(t.Owner==profile){var local=tabs.FirstOrDefault(x=>x.Id==t.Id);if(local!=null)await CloseTab(local);}
        else {Core.Call("close_tab",("profile",t.Owner),("id",t.Id));if(parkedProfiles.TryGetValue(t.Owner,out var cached)){var old=cached.FirstOrDefault(x=>x.Id==t.Id);if(old!=null){Dispose(old);cached.Remove(old);}}DeletePreview(t.Owner,t.Id);RefreshTabs();}
    }
    private void DeletePreview(long p,long id){try{File.Delete(PreviewPath(p,id));}catch{}}
    private async Task TabOverview(){
        _=CapturePreview();
        while(!closed){
            var rows=WorkspaceTabs();
            var panel=new Grid{RowSpacing=8};panel.RowDefinitions.Add(new(){Height=GridLength.Auto});panel.RowDefinitions.Add(new(){Height=GridLength.Auto});panel.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});var search=new TextBox{PlaceholderText="Find tabs or profiles",CornerRadius=new CornerRadius(10)};panel.Children.Add(search);
            var filters=new Grid{ColumnSpacing=8};filters.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});filters.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});Grid.SetRow(filters,1);panel.Children.Add(filters);
            var type=new ComboBox{ItemsSource=new[]{"All tabs","Regular","Private"},SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0};filters.Children.Add(type);
            var filter=new ComboBox{ItemsSource=new[]{"All profiles"}.Concat(rows.Select(t=>t.Profile).Distinct()).ToArray(),SelectedIndex=0,HorizontalAlignment=HorizontalAlignment.Stretch,MinWidth=0};Grid.SetColumn(filter,1);filters.Children.Add(filter);
            var grid=new Grid{ColumnSpacing=10,RowSpacing=10,Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent)};if(MotionEnabled)grid.ChildrenTransitions=new TransitionCollection{new AddDeleteThemeTransition(),new RepositionThemeTransition()};
            int requested=Ui("overview")=="list"?1:Math.Clamp(UiNum("grid_columns",0)==0?2:UiNum("grid_columns",2),1,4);
            int columns=DesktopLayout.Columns(DesktopLayout.BodyWidth(root.ActualWidth,720),requested,160,10);
            double previewHeight=Ui("preview_size") switch{"small"=>76,"large"=>160,_=>110};
            var viewport=new ScrollViewer{Content=grid,VerticalScrollMode=ScrollMode.Enabled,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch,ZoomMode=ZoomMode.Disabled,MinHeight=0};
            // The inner grid owns wheel scrolling, even when a focused button
            // or the native ContentDialog's outer scroll host handles the event.
            grid.AddHandler(UIElement.PointerWheelChangedEvent,new PointerEventHandler((_,e)=>{
                var properties=e.GetCurrentPoint(viewport).Properties;
                if(properties.IsHorizontalMouseWheel)return;
                var offset=Math.Clamp(viewport.VerticalOffset-properties.MouseWheelDelta/120.0*96,0,viewport.ScrollableHeight);
                viewport.ChangeView(null,offset,null,true);e.Handled=true;
            }),true);
            Grid.SetRow(viewport,2);panel.Children.Add(viewport);
            var d=Dialog("Open tabs · "+rows.Count,panel,720,680);d.PrimaryButtonText="New tab";
            WorkspaceTab? chosen=null,remove=null;
            var previewCards=new List<(WorkspaceTab Model,Border Card)>();
            // Keep the controls fixed; only the previews scroll. Explicitly
            // bound the nested viewer to the available star row.
            ScrollViewer? outerScroll=null;bool overviewOpen=false;
            void FitOverview(){
                if(!overviewOpen)return;
                double height=DesktopLayout.BodyHeight(root.ActualHeight,680);
                if(outerScroll is { ActualHeight:>0 })height=Math.Min(height,outerScroll.ActualHeight);
                panel.Height=height;
            }
            SizeChangedEventHandler fitOuter=(_,_)=>DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,FitOverview);
            d.Opened+=(_,_)=>{
                overviewOpen=true;
                // WinUI may wrap ContentDialog.Content in another ScrollViewer.
                // Disable that enclosing scroll area so it cannot clip the
                // search/filter headers or compete with the preview viewport.
                for(DependencyObject? parent=VisualTreeHelper.GetParent(panel);parent!=null&&parent!=d;parent=VisualTreeHelper.GetParent(parent)){
                    if(parent is not ScrollViewer host)continue;
                    outerScroll=host;host.VerticalScrollMode=ScrollMode.Disabled;host.VerticalScrollBarVisibility=ScrollBarVisibility.Disabled;
                    host.ChangeView(null,0,null,true);host.SizeChanged+=fitOuter;break;
                }
                root.SizeChanged+=fitOuter;FitOverview();
                search.Focus(FocusState.Programmatic);viewport.ChangeView(null,0,null,true);
            };
            d.Closed+=(_,_)=>{overviewOpen=false;root.SizeChanged-=fitOuter;if(outerScroll!=null)outerScroll.SizeChanged-=fitOuter;};
            void Render(){
                previewCards.Clear();
                grid.Children.Clear();grid.RowDefinitions.Clear();grid.ColumnDefinitions.Clear();
                for(int c=0;c<columns;c++)grid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                var matches=rows.Where(t=>(type.SelectedIndex==0||(type.SelectedIndex==1&&!t.Private)||(type.SelectedIndex==2&&t.Private))&&(filter.SelectedIndex<=0||t.Profile==filter.SelectedItem?.ToString())&&
                    (string.IsNullOrWhiteSpace(search.Text)||TabTitle(t).Contains(search.Text,StringComparison.OrdinalIgnoreCase)||t.Profile.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||t.Url.Contains(search.Text,StringComparison.OrdinalIgnoreCase))).ToList();
                if(matches.Count==0){grid.RowDefinitions.Add(new(){Height=GridLength.Auto});grid.Children.Add(new TextBlock{Text="No matching tabs",Margin=new Thickness(10),Opacity=.8,TextWrapping=TextWrapping.Wrap});return;}
                for(int i=0;i<matches.Count;i++){
                    var t=matches[i];if(i%columns==0)grid.RowDefinitions.Add(new RowDefinition{Height=GridLength.Auto});
                    var card=new StackPanel{Spacing=3};
                    var header=new Grid{ColumnSpacing=3};header.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
                    var ownerBadge=new Border{CornerRadius=new CornerRadius(10),Padding=new Thickness(7,3,7,3),HorizontalAlignment=HorizontalAlignment.Left,Child=new TextBlock{Text=t.Profile+(t.Private?" · Private":""),FontSize=11,TextTrimming=TextTrimming.CharacterEllipsis,VerticalAlignment=VerticalAlignment.Center}};
                    if(!palette.HighContrast)ownerBadge.Background=t.Owner==profile&&t.Id==active?.Id?palette.SecondaryContainer:palette.Surface;if(UiOn("profile_labels")||t.Private)header.Children.Add(ownerBadge);
                    var close=new Button{Content=Glyph("close",14),CornerRadius=new CornerRadius(8),Padding=new Thickness(4),MinWidth=28,MinHeight=28};ToolTipService.SetToolTip(close,"Close tab");Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(close,"Close "+TabTitle(t));Grid.SetColumn(close,1);close.Click+=(_,_)=>{remove=t;d.Hide();};header.Children.Add(close);card.Children.Add(header);
                    var body=new StackPanel{Spacing=5};if(UiOn("tab_titles"))body.Children.Add(new TextBlock{Text=TabTitle(t),TextTrimming=TextTrimming.CharacterEllipsis,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                    var path=PreviewPath(t.Owner,t.Id);
                    if(!t.Private&&File.Exists(path)){
                        try{body.Children.Add(new Border{CornerRadius=new CornerRadius(12),Child=new Image{Source=new BitmapImage(new Uri(path)){DecodePixelWidth=300},Height=previewHeight,Stretch=Stretch.Uniform}});}catch{}
                    }else{
                        var empty=new Border{Height=previewHeight,CornerRadius=new CornerRadius(12),Child=new StackPanel{VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Center,Spacing=8}};
                        if(!palette.HighContrast)empty.Background=palette.Surface;
                        ((StackPanel)empty.Child).Children.Add(Glyph(t.Private?"privacy":t.Url=="about:blank"?"home":"search",26));
                        ((StackPanel)empty.Child).Children.Add(new TextBlock{Text=t.Private?"Private tab":t.Url=="about:blank"?"Start page":"Page",TextAlignment=TextAlignment.Center,FontSize=12});body.Children.Add(empty);
                    }
                    body.Children.Add(new TextBlock{Text=t.Url=="about:blank"?"New page":t.Url,TextTrimming=TextTrimming.CharacterEllipsis,FontSize=11,Opacity=.8});
                    var open=new Button{Content=body,HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Stretch,Padding=new Thickness(2),BorderThickness=new Thickness(0),MinHeight=0};if(!palette.HighContrast){open.Background=new SolidColorBrush(Microsoft.UI.Colors.Transparent);open.Foreground=palette.OnSurface;}open.Click+=(_,_)=>{chosen=t;d.Hide();};card.Children.Add(open);
                    var box=new Border{Child=card,CornerRadius=new CornerRadius(12),Padding=new Thickness(6),BorderThickness=new Thickness(t.Owner==profile&&t.Id==active?.Id?2:1)};
                    if(!palette.HighContrast){box.Background=t.Owner==profile&&t.Id==active?.Id?palette.Selected:palette.Container;box.BorderBrush=t.Owner==profile&&t.Id==active?.Id?palette.Primary:palette.Outline;}
                    Grid.SetRow(box,i/columns);Grid.SetColumn(box,i%columns);grid.Children.Add(box);
                    previewCards.Add((t,box));
                    WireTabDrag(open,close,box,viewport,()=>t,()=>previewCards,(source,target)=>{
                        ReorderWorkspaceTab(source,target);
                        rows=WorkspaceTabs();
                        var positions=rows.Select((tab,index)=>(tab.Id,index)).ToDictionary(x=>x.Id,x=>x.index);
                        // Move only existing cards. Keep images, focus, scroll
                        // position and the filter/search selection intact.
                        previewCards.Sort((a,b)=>positions[a.Model.Id].CompareTo(positions[b.Model.Id]));
                        for(int j=0;j<previewCards.Count;j++){
                            Grid.SetRow(previewCards[j].Card,j/columns);Grid.SetColumn(previewCards[j].Card,j%columns);
                        }
                    },false);
                }
            }
            search.TextChanged+=(_,_)=>Render();filter.SelectionChanged+=(_,_)=>Render();type.SelectionChanged+=(_,_)=>Render();
            viewport.SizeChanged+=(_,e)=>{int count=DesktopLayout.Columns(e.NewSize.Width-12,requested,160,10);if(count!=columns){columns=count;Render();}};
            Render();
            var result=await d.ShowAsync();
            if(remove!=null){await CloseWorkspaceTab(remove);continue;}
            if(chosen!=null)await OpenWorkspaceTab(chosen);
            if(result==ContentDialogResult.Primary)await RequestNewTab();
            return;
        }
    }
    private async Task AddTab(bool privateMode,string? url=null) {
        var home=Setting("homepage");var t=AllocateTab(privateMode,url??(privateMode||home.Length==0?"about:blank":home),true);await Select(t,selectionRecorded:!privateMode);
    }
    private async Task CloseTab(Tab t) {
        if(!t.Private){Core.Call("close_tab",("profile",profile),("id",t.Id));DeletePreview(profile,t.Id);}
        Dispose(t);tabs.Remove(t);
        if(active==t){active=null;if(tabs.Count==0)await AddTab(false);else await Select(tabs[^1]);}
        if(!tabs.Any(x=>x.Private)){foreach(var id in privateDownloads.Keys.ToArray()){if(liveDownloads.Remove(id,out var operation))try{if(operation.State==CoreWebView2DownloadState.InProgress)operation.Cancel();}catch{}}privateDownloads.Clear();}
        RefreshTabs();
    }
    private Tab? lastAnimatedTab;
    private sealed class StripCard{
        public required WorkspaceTab Model;
        public required Border Card;
        public required Button Open, Close;
        public required TextBlock ProfileLabel, TitleLabel;
        public bool Selected;
    }
    private readonly Dictionary<(long,long),StripCard> stripCards=new();
    private Button? stripAdd;
    private double stripTabWidth=162;
    private bool stripLayoutQueued,stripRevealRequested;
    private void QueueTabStripLayout(bool reveal=false){
        stripRevealRequested|=reveal;
        if(stripLayoutQueued||closed)return;
        stripLayoutQueued=true;
        if(!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            stripLayoutQueued=false;bool bringSelected=stripRevealRequested;stripRevealRequested=false;
            if(closed||customizationScroller is not { } scroller||scroller.Visibility!=Visibility.Visible)return;
            double viewport=scroller.ActualWidth;
            if(viewport<=0)return;
            double preferred=Ui("tab_style") switch{"compact"=>118,"expanded"=>216,_=>162};
            double width=TabStripSizing.Width(viewport,stripCards.Count,preferred,tabStrip.Spacing);
            stripTabWidth=width;
            foreach(var card in stripCards.Values){
                if(card.Card.Width!=width)card.Card.Width=width;
                var padding=width<82?new Thickness(2,4,1,4):width<110?new Thickness(4,4,2,4):new Thickness(8,4,4,4);
                card.Close.Width=width<82?22:26;
                if(!card.Open.Padding.Equals(padding))card.Open.Padding=padding;
            }
            // Let WinUI measure the new widths before changing the offset.
            if(bringSelected)DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,RevealSelectedStripTab);
        }))stripLayoutQueued=false;
    }
    private void RevealSelectedStripTab(){
        if(closed||customizationScroller is not { } scroller||scroller.Visibility!=Visibility.Visible||active==null)return;
        if(!stripCards.TryGetValue((profile,active.Id),out var card))return;
        int index=tabStrip.Children.IndexOf(card.Card);
        if(index<0)return;
        double viewport=scroller.ViewportWidth>0?scroller.ViewportWidth:scroller.ActualWidth;
        double extent=stripCards.Count*stripTabWidth+Math.Max(0,stripCards.Count-1)*tabStrip.Spacing;
        double offset=TabStripSizing.RevealOffset(scroller.HorizontalOffset,viewport,extent,index*(stripTabWidth+tabStrip.Spacing),stripTabWidth);
        if(Math.Abs(offset-scroller.HorizontalOffset)>.5)scroller.ChangeView(offset,null,null,!MotionEnabled);
    }
    private bool stripRefreshQueued;
    private bool pageTabRefreshQueued;
    private readonly Dictionary<(long,long),Tab> changedPageTabs=new();
    private void QueuePageTabRefresh(long owner,Tab tab){
        if(closed)return;
        changedPageTabs[(owner,tab.Id)]=tab;
        if(pageTabRefreshQueued)return;
        pageTabRefreshQueued=true;
        if(!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,()=>{
            pageTabRefreshQueued=false;
            if(closed){changedPageTabs.Clear();return;}
            foreach(var (key,changedTab) in changedPageTabs){
                if(!stripCards.TryGetValue(key,out var card))continue;
                // Ignore stale callbacks from a disposed/replaced tab controller.
                bool valid=key.Item1==profile?tabs.Contains(changedTab):parkedProfiles.TryGetValue(key.Item1,out var parked)&&parked.Contains(changedTab);
                if(!valid)continue;
                var model=card.Model with{Url=changedTab.Url,Title=changedTab.Title};
                if(model==card.Model)continue;
                card.Model=model;var title=TabTitle(model);
                card.TitleLabel.Text=(model.Pinned?"★ ":"")+title;
                ToolTipService.SetToolTip(card.Open,model.Profile+" — "+title);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card.Open,(card.Selected?"Active tab, ":"Tab, ")+model.Profile+", "+title);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(card.Close,"Close "+model.Profile+" — "+title);
            }
            changedPageTabs.Clear();
        })){pageTabRefreshQueued=false;changedPageTabs.Clear();}
    }
    private void QueueTabRefresh(){
        if(stripRefreshQueued||closed)return;stripRefreshQueued=true;
        if(!DispatcherQueue.TryEnqueue(()=>{stripRefreshQueued=false;if(!closed)RefreshTabs();}))stripRefreshQueued=false;
    }
    private StripCard CreateStripCard(WorkspaceTab t){
        var row=new Grid{ColumnSpacing=2,MinWidth=0};row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var labels=new StackPanel{Spacing=1};
        var profileLabel=new TextBlock{FontSize=13,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis};
        var titleLabel=new TextBlock{FontSize=11,Opacity=.82,TextTrimming=TextTrimming.CharacterEllipsis};
        labels.Children.Add(profileLabel);labels.Children.Add(titleLabel);
        StripCard? item=null;
        var open=MakeButton("",()=>OpenWorkspaceTab(item!.Model));open.Content=labels;open.MinWidth=0;open.Padding=new Thickness(8,4,4,4);open.BorderThickness=new Thickness(0);open.HorizontalAlignment=HorizontalAlignment.Stretch;open.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        var close=IconButton("close","Close tab",()=>CloseWorkspaceTab(item!.Model));close.Width=26;close.MinWidth=0;close.MinHeight=30;close.Padding=new Thickness(2);close.BorderThickness=new Thickness(0);
        row.Children.Add(open);Grid.SetColumn(close,1);row.Children.Add(close);
        var card=new Border{Child=row,Width=stripTabWidth,CornerRadius=new CornerRadius(16),Padding=new Thickness(3)};
        item=new StripCard{Model=t,Card=card,Open=open,Close=close,ProfileLabel=profileLabel,TitleLabel=titleLabel};
        if(customizationScroller is { } viewport)
            WireTabDrag(open,close,card,viewport,()=>item.Model,()=>stripCards.Values.Select(x=>(x.Model,x.Card)),ReorderWorkspaceTab,true);
        return item;
    }
    private void RefreshTabs(bool appearanceChanged=false) {
        var selectionChanged=lastAnimatedTab!=active;lastAnimatedTab=active;
        if(!startupComplete)return;
        var rows=WorkspaceTabs();
        bool countChanged=rows.Count!=stripCards.Count;
        var keys=rows.Select(t=>(t.Owner,t.Id)).ToHashSet();
        foreach(var key in stripCards.Keys.Where(k=>!keys.Contains(k)).ToArray()){tabStrip.Children.Remove(stripCards[key].Card);stripCards.Remove(key);}
        int index=0;
        foreach(var t in rows){
            var key=(t.Owner,t.Id);
            bool created=!stripCards.TryGetValue(key,out var item);
            if(created){item=CreateStripCard(t);stripCards[key]=item;}
            var card=item!;bool selected=t.Owner==profile&&active?.Id==t.Id;
            bool animate=selectionChanged&&selected&&MotionEnabled;
            if(!created&&!appearanceChanged&&card.Model==t&&card.Selected==selected&&!animate){
                if(index>=tabStrip.Children.Count||!ReferenceEquals(tabStrip.Children[index],card.Card)){
                    tabStrip.Children.Remove(card.Card);tabStrip.Children.Insert(index,card.Card);
                }
                index++;continue;
            }
            item=card;item.Model=t;var title=TabTitle(t);
            var identity=ProfileIdentity(t.Owner);item.ProfileLabel.Text=(identity.Icon.Length>0?identity.Icon+" ":"")+t.Profile+(t.Private?" · Private":"");item.TitleLabel.Text=(t.Pinned?"★ ":"")+title;
            item.Card.BorderThickness=new Thickness(selected?1:0);item.Card.CornerRadius=new CornerRadius(UiRadius*.67);item.ProfileLabel.Visibility=UiOn("profile_labels")||t.Private?Visibility.Visible:Visibility.Collapsed;item.TitleLabel.Visibility=UiOn("tab_titles")?Visibility.Visible:Visibility.Collapsed;item.ProfileLabel.FontSize=13*UiScale;item.TitleLabel.FontSize=11*UiScale;
            if(!palette.HighContrast){item.Card.Background=selected&&identity.Accent is Color badge?new SolidColorBrush(badge):selected?palette.Selected:palette.Container;item.Card.BorderBrush=palette.Primary;item.Open.Background=item.Card.Background;item.Close.Background=item.Card.Background;item.Open.Foreground=selected&&identity.Accent is Color badgeColor?new SolidColorBrush(Contrast(badgeColor)):selected?palette.OnSelected:palette.OnSurface;item.Close.Foreground=item.Open.Foreground;}
            else{item.Card.ClearValue(Border.BackgroundProperty);item.Card.ClearValue(Border.BorderBrushProperty);item.Open.ClearValue(Control.BackgroundProperty);item.Close.ClearValue(Control.BackgroundProperty);item.Open.ClearValue(Control.ForegroundProperty);item.Close.ClearValue(Control.ForegroundProperty);}
            ToolTipService.SetToolTip(item.Open,t.Profile+" — "+title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item.Open,(selected?"Active tab, ":"Tab, ")+t.Profile+", "+title);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(item.Close,"Close "+t.Profile+" — "+title);
            int previous=index<tabStrip.Children.Count&&ReferenceEquals(tabStrip.Children[index],item.Card)?index:tabStrip.Children.IndexOf(item.Card);
            if(animate)Enter(item.Card);else if(item.Selected&&!selected)item.Card.Transitions=null;
            if(previous!=index||animate){if(previous>=0)tabStrip.Children.RemoveAt(previous);tabStrip.Children.Insert(index,item.Card);}
            item.Selected=selected;index++;
        }
        if(countChanged||selectionChanged||appearanceChanged)QueueTabStripLayout(true);
    }
    private async Task Select(Tab t,bool navigate=true,bool selectionRecorded=false) {
        if(environment==null)throw new InvalidOperationException("Browser runtime not initialized.");
        if(active==t&&t.View?.CoreWebView2!=null)return;
        if(active!=t)_=CapturePreview();
        foreach(var other in tabs)if(other!=t&&other.View!=null&&other.View.Visibility!=Visibility.Collapsed)other.View.Visibility=Visibility.Collapsed;
        active=t;progress.Visibility=Visibility.Collapsed;if(t.Private)CloseExtensionSide();t.LastActive=++clock;if(!t.Private&&!selectionRecorded)Core.Call("select_tab",("profile",profile),("id",t.Id));Title="Mooncell — "+profileButton.Content+(t.Private?" · Private":"");address.Text=t.Url=="about:blank"?"":t.Url;RefreshTabs();
        if(t.View!=null){if(t.View.CoreWebView2 is { } retained){ApplySettings(retained,t);}t.View.Visibility=Visibility.Visible;UpdateStartPage();Evict();return;}
        webHost.Visibility=Visibility.Visible;startPage.Visibility=Visibility.Collapsed;
        var v=new WebView2();t.View=v;webHost.Children.Add(v);
        long owner=profile;
        try {
            var settings=environment.CreateCoreWebView2ControllerOptions();
            settings.ProfileName="profile-"+owner;
            settings.IsInPrivateModeEnabled=t.Private;
            if(!startupComplete)StartupDiagnostics.Mark("Create first WebView2 controller");
            await v.EnsureCoreWebView2Async(environment,settings);
            if(!startupComplete)StartupDiagnostics.Mark("Configure first WebView2 controller");
            var engine=v.CoreWebView2;
            engine.Settings.AreHostObjectsAllowed=false;
            engine.Settings.IsWebMessageEnabled=false;
            ApplySettings(engine,t);
            engine.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            engine.WebResourceRequested+=async(_,args)=>{
                try{await FilterRequest(owner,t,v,args);}
                catch(Exception error){if(!closed&&t.View==v&&!t.Private)StartupDiagnostics.Log("Content filter request",error);}
            };
            engine.DOMContentLoaded+=async(_,_)=>await ApplyCosmetics(owner,engine);
            engine.FrameCreated+=(_,e)=>{
                var frame=e.Frame;string? destination=null;
                frame.NavigationStarting+=(_,nav)=>destination=nav.Uri;
                frame.DOMContentLoaded+=async(_,_)=>
                {
                    if(!Uri.TryCreate(destination,UriKind.Absolute,out var uri)||uri.Scheme is not ("http" or "https")||!policies.TryGetValue(owner,out var framePolicy)||Exempt(framePolicy,t.Url))return;
                    await ApplyCosmetics(owner,uri,async script=>await frame.ExecuteScriptAsync(script));
                };
            };
            engine.PermissionRequested+=async(_,e)=>{if(owner!=profile){e.State=CoreWebView2PermissionState.Deny;return;}await Permission(t,e);};
            engine.DownloadStarting+=async(_,e)=>{if(owner!=profile){e.Cancel=true;return;}await Download(t,owner,e);};
            engine.NewWindowRequested+=async(_,e)=>{
                e.Handled=true;if(owner!=profile||!e.IsUserInitiated||closed||appLocked)return;
                var deferral=e.GetDeferral();
                try{var child=AllocateTab(t.Private,string.IsNullOrWhiteSpace(e.Uri)?"about:blank":e.Uri);await Select(child,false);e.NewWindow=child.View!.CoreWebView2;}
                catch(Exception ex){status.Text=ex.Message;}
                finally{deferral.Complete();}
            };
            engine.SourceChanged+=(_,_)=>{
                if(closed||t.View!=v)return;
                var next=engine.Source;bool pending=t.PendingUrl!=null;t.PendingUrl=null;bool changed=next!=t.Url;if(changed){t.PreviewRevision++;t.Title="";if(!t.Private)DeletePreview(owner,t.Id);}t.Url=next;
                if(active==t&&changed){address.Text=next=="about:blank"?"":next;UpdateStartPage();}
                if(changed||pending)Save(t,owner,changed);
                if(changed&&startupComplete)QueuePageTabRefresh(owner,t);
            };
            engine.DocumentTitleChanged+=(_,_)=>{
                if(closed||t.View!=v||t.Title==engine.DocumentTitle)return;t.Title=engine.DocumentTitle;Save(t,owner,false);if(startupComplete)QueuePageTabRefresh(owner,t);
            };
            engine.NavigationStarting+=(_,e)=>{if(!policies.TryGetValue(owner,out var policy)){e.Cancel=true;return;}t.BlockedRequests=0;if(active==t){status.Text="Loading…";progress.Visibility=Visibility.Visible;}if(policy.HttpsOnly&&e.Uri.StartsWith("http://",StringComparison.OrdinalIgnoreCase)){e.Cancel=true;engine.Navigate("https://"+e.Uri[7..]);}};
            engine.NavigationCompleted+=async(_,e)=>{
                if(closed||t.View!=v)return;
                if(active==t){progress.Visibility=Visibility.Collapsed;status.Text=e.IsSuccess?(t.Url.StartsWith("https://")?"HTTPS connection":t.Url.StartsWith("http://")?"HTTP — not encrypted":"Ready"):"Navigation error: "+e.WebErrorStatus;}
                if(e.IsSuccess&&policies.TryGetValue(owner,out var policy)&&policy.Advanced)await ApplyCosmetics(owner,engine);
                if(!closed&&t.View==v&&active==t&&e.IsSuccess)await CapturePreview();
            };
            if(navigate)engine.Navigate(t.Url);
            if(active==t)UpdateStartPage();
        } catch {Dispose(t);throw;}
        if(navigate)Evict();
    }
    private void Evict(){
        var limit=int.TryParse(Setting("tab_limit","3"),out int n)?Math.Clamp(n,1,12):3;
        if(liveDownloads.Values.Any(x=>x.State==CoreWebView2DownloadState.InProgress))return;
        var recent=parkedProfiles.Values.Append(tabs).Select(group=>group.Where(t=>t.View!=null&&!t.Private).OrderByDescending(t=>t.LastActive).FirstOrDefault())
            .OfType<Tab>().OrderByDescending(t=>t.LastActive);
        var protectedTabs=new[]{active}.OfType<Tab>().Concat(recent).Where(t=>t.View!=null).Distinct().Take(12).ToHashSet();
        foreach(var old in tabs.Where(t=>t.View!=null&&!protectedTabs.Contains(t)).OrderByDescending(t=>t.LastActive).Skip(Math.Max(0,limit-tabs.Count(t=>protectedTabs.Contains(t)))).ToList())Dispose(old);
        var live=tabs.Concat(parkedProfiles.Values.SelectMany(x=>x)).Where(t=>t.View!=null).Distinct().ToList();
        foreach(var old in live.Where(t=>!protectedTabs.Contains(t)).OrderByDescending(t=>t.LastActive).Skip(Math.Max(0,12-live.Count(t=>protectedTabs.Contains(t)))).ToList())Dispose(old);
    }
    private void Save(Tab t,long p,bool visit) {
        if(t.Private||t.PendingUrl!=null)return;
        try{Core.Call("update_tab",("profile",p),("id",t.Id),("url",t.Url),("title",t.Title),("visit",visit));}
        catch(Exception e){status.Text=e.Message;}
    }
    private Task Navigate(string input) {
        if(active?.View?.CoreWebView2==null)throw new InvalidOperationException("No active page.");
        string url=Core.Call("resolve",("input",input),("profile",profile)).GetString()!;
        if(!active.Private){Core.Call("tab_url_intent",("profile",profile),("id",active.Id),("url",url));active.PendingUrl=url;}
        if(url!="about:blank"){renderedStartTab=null;webHost.Visibility=Visibility.Visible;startPage.Visibility=Visibility.Collapsed;}
        active.View.CoreWebView2.Navigate(url);return Task.CompletedTask;
    }
    private bool MotionEnabled=>UiNum("motion",100)>0&&lastAppearance?.AnimationsEnabled==true&&!palette.HighContrast;
    private void Enter(FrameworkElement element){
        if(MotionEnabled)element.Transitions=new TransitionCollection{new EntranceThemeTransition{FromVerticalOffset=8,FromHorizontalOffset=0,IsStaggeringEnabled=false}};
    }
    private ContentDialog Dialog(string title,object content,double preferredWidth=480,double preferredHeight=640){
        // One scroll owner per dialog. Its viewport always fits the live window,
        // leaving room for the native title and command buttons.
        FrameworkElement? body=content as FrameworkElement;
        if(body is not null && body is not (ScrollViewer or Grid or WebView2)){
            body=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        }
        var dialog=new ContentDialog{Title=title,Content=(object?)body??content,CloseButtonText="Done",XamlRoot=root.XamlRoot,RequestedTheme=root.RequestedTheme,HorizontalAlignment=HorizontalAlignment.Stretch,VerticalAlignment=VerticalAlignment.Stretch,CornerRadius=new CornerRadius(Math.Clamp(UiRadius*.65,8,20))};
        if(!palette.HighContrast){dialog.Background=palette.Surface;dialog.Foreground=palette.OnSurface;}
        void Fit(){
            double width=DesktopLayout.BodyWidth(root.ActualWidth,preferredWidth),height=DesktopLayout.BodyHeight(root.ActualHeight,preferredHeight);
            dialog.Resources["ContentDialogMaxWidth"]=width+48;
            dialog.Resources["ContentDialogMinWidth"]=Math.Min(240,width+48);
            dialog.Resources["ContentDialogMaxHeight"]=height+144;
            // Size the inner dialog surface, not the full-window popup root.
            // Constraining the root itself can anchor the surface to the left.
            if(body is not null){
                body.MinWidth=0;body.MaxWidth=width;body.MaxHeight=height;
                if(body is not WebView2){body.Width=width;}
                else {body.Width=Math.Min(width,400);body.Height=Math.Min(height,420);}
                if(body is Grid)body.Height=height;
            }
        }
        Fit();
        SizeChangedEventHandler resize=(_,_)=>Fit();
        dialog.Opened+=(_,_)=>{root.SizeChanged+=resize;Fit();};
        dialog.Closed+=(_,_)=>root.SizeChanged-=resize;
        if(body is not null && body is not WebView2)Enter(body);
        return dialog;
    }
    private StackPanel Panel()=>new(){Spacing=8*UiDensity,MinWidth=0};
    private ScrollViewer Scroll(StackPanel panel)=>new(){Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalContentAlignment=HorizontalAlignment.Stretch};
    private async Task Profiles() {
        while(!closed){
            var rows=Core.Call("profiles").EnumerateArray().Select(x=>(Id:x.GetProperty("id").GetInt64(),Name:x.GetProperty("name").GetString()!)).ToList();
            long protectedId=rows.Min(x=>x.Id);
            var panel=Panel();var scroll=Scroll(panel);var d=Dialog("Profiles",scroll);long? selectedId=null;string? operation=null;
            // Canvas slots stay fixed. The held card has a direct, unanimated
            // pointer transform; only neighboring cards and the drop animate.
            const double step=82,cardHeight=74;
            var canvas=new Canvas{Height=rows.Count*step,HorizontalAlignment=HorizontalAlignment.Stretch};
            panel.Children.Add(new TextBlock{Text="Your profiles",FontSize=13,Foreground=palette.HighContrast?null:palette.Primary});
            panel.Children.Add(canvas);
            var cards=new Dictionary<long,Border>();
            var transforms=new Dictionary<long,CompositeTransform>();
            var animations=new Dictionary<long,Storyboard>();
            var destinations=new Dictionary<long,double>();
            var scales=new Dictionary<long,Storyboard>();
            var flyouts=new Dictionary<long,Action>();
            var order=rows.Select(x=>x.Id).ToList();
            long? held=null;uint pointerId=0;double grabY=0,startTop=0,startScroll=0,lastY=0;
            bool finishing=false;
            var scrollTimer=new Microsoft.UI.Xaml.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
            var name=new TextBox{PlaceholderText="New profile name",MaxLength=64};
            void StopAnimation(long id){
                destinations.Remove(id);if(!animations.Remove(id,out var old))return;
                double current=transforms[id].TranslateY;old.Stop();transforms[id].TranslateY=current;
            }
            void Slide(long id,double destination,Action? finished=null){
                if(finished==null&&destinations.TryGetValue(id,out var existing)&&Math.Abs(existing-destination)<.5)return;
                var transform=transforms[id];StopAnimation(id);
                if(!MotionEnabled||Math.Abs(transform.TranslateY-destination)<.5){
                    transform.TranslateY=destination;finished?.Invoke();return;
                }
                var board=new Storyboard();
                var animation=new DoubleAnimation{From=transform.TranslateY,To=destination,Duration=new Duration(TimeSpan.FromMilliseconds(190)),EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
                Storyboard.SetTarget(animation,transform);Storyboard.SetTargetProperty(animation,nameof(CompositeTransform.TranslateY));
                board.Children.Add(animation);animations[id]=board;destinations[id]=destination;
                board.Completed+=(_,_)=>{
                    if(!animations.TryGetValue(id,out var current)||current!=board)return;
                    animations.Remove(id);destinations.Remove(id);board.Stop();transform.TranslateY=destination;finished?.Invoke();
                };
                board.Begin();
            }
            void ScaleCard(long id,double value){
                var transform=transforms[id];
                double x=transform.ScaleX,y=transform.ScaleY;
                if(scales.Remove(id,out var previous))previous.Stop();
                transform.ScaleX=x;transform.ScaleY=y;
                if(!MotionEnabled){transform.ScaleX=transform.ScaleY=value;return;}
                var board=new Storyboard();
                foreach(var property in new[]{nameof(CompositeTransform.ScaleX),nameof(CompositeTransform.ScaleY)}){
                    var animation=new DoubleAnimation{From=property==nameof(CompositeTransform.ScaleX)?x:y,To=value,Duration=new Duration(TimeSpan.FromMilliseconds(135)),EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut}};
                    Storyboard.SetTarget(animation,transform);Storyboard.SetTargetProperty(animation,property);board.Children.Add(animation);
                }
                scales[id]=board;
                board.Completed+=(_,_)=>{if(scales.TryGetValue(id,out var current)&&current==board){scales.Remove(id);board.Stop();transform.ScaleX=transform.ScaleY=value;}};
                board.Begin();
            }
            void RestoreCard(long id){
                var card=cards[id];
                Canvas.SetZIndex(card,0);card.BorderThickness=new Thickness(0);
                if(!palette.HighContrast)card.Background=palette.Container;
                finishing=false;name.IsEnabled=true;d.IsPrimaryButtonEnabled=true;
            }
            void UpdateDrag(){
                if(!held.HasValue)return;
                long id=held.Value;var transform=transforms[id];
                double top=Math.Clamp(startTop+lastY-grabY+scroll.VerticalOffset-startScroll,0,Math.Max(0,(order.Count-1)*step));
                transform.TranslateY=top;
                if(ProfileDragOrder.Move(order,id,ProfileDragOrder.Slot(top,step,order.Count))){
                    for(int j=0;j<order.Count;j++)if(order[j]!=id)Slide(order[j],j*step);
                }
            }
            void Finish(bool commit){
                if(!held.HasValue)return;
                long id=held.Value;held=null;finishing=true;scrollTimer.Stop();ScaleCard(id,1);
                if(commit&&!order.SequenceEqual(rows.Select(x=>x.Id))){
                    try{
                        Core.Call("reorder_profiles",("ids",order.ToArray()));
                        var byId=rows.ToDictionary(x=>x.Id);rows=order.Select(x=>byId[x]).ToList();QueueTabRefresh();
                    }catch(Exception e){status.Text=e.Message;order=rows.Select(x=>x.Id).ToList();}
                }else if(!commit)order=rows.Select(x=>x.Id).ToList();
                for(int j=0;j<order.Count;j++)if(order[j]!=id)Slide(order[j],j*step);
                foreach(var rebuild in flyouts.Values)rebuild();
                Slide(id,order.IndexOf(id)*step,()=>RestoreCard(id));
            }
            canvas.SizeChanged+=(_,_)=>{foreach(var card in cards.Values)card.Width=canvas.ActualWidth;};
            scroll.ViewChanged+=(_,_)=>UpdateDrag();
            scrollTimer.Tick+=(_,_)=>{
                if(!held.HasValue){scrollTimer.Stop();return;}
                const double edge=54;
                double amount=lastY<edge?-8*Math.Clamp((edge-lastY)/edge,0,1):
                    lastY>scroll.ViewportHeight-edge?8*Math.Clamp((lastY-scroll.ViewportHeight+edge)/edge,0,1):0;
                if(amount!=0)scroll.ChangeView(null,Math.Clamp(scroll.VerticalOffset+amount,0,scroll.ScrollableHeight),null,true);
            };
            foreach(var item in rows){
                var id=item.Id;var index=rows.FindIndex(x=>x.Id==id);
                void Choose(string action){if(held.HasValue||finishing)return;selectedId=id;operation=action;d.Hide();}
                MenuFlyout Options(){
                    var menu=new MenuFlyout();int at=rows.FindIndex(x=>x.Id==id);
                    void Item(string label,string action,bool enabled=true){
                        var option=new MenuFlyoutItem{Text=label,IsEnabled=enabled};option.Click+=(_,_)=>Choose(action);menu.Items.Add(option);
                    }
                    Item("Rename","rename");Item("Delete","delete",id!=protectedId);
                    if(rows.Count>1){menu.Items.Add(new MenuFlyoutSeparator());Item("Move up","up",at>0);Item("Move down","down",at<rows.Count-1);}
                    return menu;
                }
                var row=new Grid{ColumnSpacing=4};row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                var b=DialogRow("profile",item.Name,id==profile?"Currently active":"Switch profile",()=>Choose("switch"));
                ToolTipService.SetToolTip(b,item.Name);
                if(b.Content is Grid labelsGrid&&labelsGrid.Children[1] is StackPanel labels&&labels.Children[0] is TextBlock title){title.MaxLines=2;title.TextTrimming=TextTrimming.CharacterEllipsis;}
                row.Children.Add(b);
                var more=new Button{Content=Glyph("menu"),CornerRadius=new CornerRadius(14),VerticalAlignment=VerticalAlignment.Center};
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(more,"Options for "+item.Name);Grid.SetColumn(more,2);row.Children.Add(more);
                flyouts[id]=()=>{b.ContextFlyout=Options();more.Flyout=Options();};flyouts[id]();
                var transform=new CompositeTransform{TranslateY=index*step};transforms[id]=transform;
                var card=new Border{Height=cardHeight,CornerRadius=new CornerRadius(18),Child=row,Padding=new Thickness(3),RenderTransform=transform,RenderTransformOrigin=new Windows.Foundation.Point(.5,.5)};
                if(!palette.HighContrast){card.Background=palette.Container;card.BorderBrush=palette.Primary;}
                cards[id]=card;canvas.Children.Add(card);
                if(rows.Count<=1)continue;
                var handle=new Border{Width=40,Height=48,Background=new SolidColorBrush(Color.FromArgb(0,0,0,0)),CornerRadius=new CornerRadius(12),VerticalAlignment=VerticalAlignment.Center,
                    Child=new FontIcon{Glyph="",FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=20}};
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(handle,"Drag to reorder "+item.Name);
                ToolTipService.SetToolTip(handle,"Drag to reorder");Grid.SetColumn(handle,1);row.Children.Add(handle);
                handle.PointerPressed+=(_,e)=>{
                    var point=e.GetCurrentPoint(scroll);
                    if(held.HasValue||finishing||(!point.Properties.IsLeftButtonPressed&&e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Mouse))return;
                    if(e.Pointer.PointerDeviceType==Microsoft.UI.Input.PointerDeviceType.Touch)handle.CancelDirectManipulations();
                    if(!handle.CapturePointer(e.Pointer))return;
                    held=id;pointerId=e.Pointer.PointerId;grabY=lastY=point.Position.Y;startScroll=scroll.VerticalOffset;
                    StopAnimation(id);startTop=transform.TranslateY;
                    Canvas.SetZIndex(card,10);card.BorderThickness=new Thickness(1);
                    if(!palette.HighContrast)card.Background=palette.SecondaryContainer;
                    ScaleCard(id,1.025);
                    name.IsEnabled=false;d.IsPrimaryButtonEnabled=false;
                    scrollTimer.Start();e.Handled=true;
                };
                handle.PointerMoved+=(_,e)=>{
                    if(held!=id||e.Pointer.PointerId!=pointerId)return;
                    lastY=e.GetCurrentPoint(scroll).Position.Y;UpdateDrag();e.Handled=true;
                };
                handle.PointerReleased+=(_,e)=>{
                    if(held!=id||e.Pointer.PointerId!=pointerId)return;
                    lastY=e.GetCurrentPoint(scroll).Position.Y;UpdateDrag();Finish(true);handle.ReleasePointerCapture(e.Pointer);e.Handled=true;
                };
                handle.PointerCanceled+=(_,e)=>{if(held==id&&e.Pointer.PointerId==pointerId)Finish(false);};
                handle.PointerCaptureLost+=(_,e)=>{if(held==id&&e.Pointer.PointerId==pointerId)Finish(false);};
            }
            panel.Children.Add(new TextBlock{Text="Drag the handle to rearrange profiles. Right-click or open the menu for options.",FontSize=12,TextWrapping=TextWrapping.Wrap});
            panel.Children.Add(name);d.PrimaryButtonText="Create profile";
            var result=await d.ShowAsync();
            scrollTimer.Stop();held=null;
            foreach(var id in animations.Keys.ToArray())StopAnimation(id);foreach(var scale in scales.Values.ToArray())scale.Stop();scales.Clear();
            if(result==ContentDialogResult.Primary){await SwitchProfile(Core.Call("create_profile",("name",name.Text)).GetInt64());return;}
            if(!selectedId.HasValue)return;
            long target=selectedId.Value;
            if(operation=="switch"){if(target!=profile)await SwitchProfile(target);return;}
            if(operation=="rename"){
                var input=new TextBox{Text=rows.First(x=>x.Id==target).Name,MaxLength=64};
                var rd=Dialog("Rename profile",input);rd.PrimaryButtonText="Save";
                if(await rd.ShowAsync()==ContentDialogResult.Primary){
                    Core.Call("rename_profile",("profile",target),("name",input.Text));
                    if(target==profile){profileButton.Content=input.Text.Trim();Title="Mooncell — "+profileButton.Content;if(startPage.Visibility==Visibility.Visible)RenderStartPage();}RefreshTabs();
                }
            }
            else if(operation=="delete")await DeleteProfile(target);
            else if(operation is "up" or "down"){
                var from=rows.FindIndex(x=>x.Id==target);var to=from+(operation=="up"?-1:1);
                if(to>=0&&to<rows.Count){var item=rows[from];rows.RemoveAt(from);rows.Insert(to,item);Core.Call("reorder_profiles",("ids",rows.Select(x=>x.Id).ToArray()));}
            }
        }
    }
    private Task Menu()=>Menu(false);
    private async Task Menu(bool pageTools) {
        var panel=Panel();var d=Dialog(pageTools?"Page tools":"Browser menu",Scroll(panel),pageTools?440:520);string chosen="";
        bool regular=active?.Private!=true;
        Action Choose(string value)=>()=>{chosen=value;d.Hide();};
        var items=UiOrder("quick_actions","bookmarks,history,downloads");
        var qWrap=new StackPanel{Spacing=6};
        if(!pageTools)foreach(var chunk in items.Chunk(3)){
            var line=new Grid{ColumnSpacing=6};for(int i=0;i<chunk.Length;i++){
                var action=chunk[i];var item=CustomAction(action);line.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
                var tile=new StackPanel{Spacing=4,HorizontalAlignment=HorizontalAlignment.Center};tile.Children.Add(Glyph(item.Icon,20));tile.Children.Add(new TextBlock{Text=item.Label,FontSize=12,TextWrapping=TextWrapping.Wrap,TextAlignment=TextAlignment.Center});
                var b=new Button{Content=tile,MinHeight=56,CornerRadius=new CornerRadius(Math.Clamp(UiRadius*.55,6,16)),HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Center,IsEnabled=regular||action is not ("bookmarks" or "history")};
                if(!palette.HighContrast){b.Background=palette.SecondaryContainer;b.Foreground=palette.OnSecondaryContainer;}b.Click+=(_,_)=>Choose("quick:"+action)();Grid.SetColumn(b,i);line.Children.Add(b);
            }qWrap.Children.Add(line);
        }
        if(!pageTools)panel.Children.Add(qWrap);
        var rows=new List<Button>();
        foreach(var action in UiOrder("menu_actions","new_tab,private_tab,bookmark,tab_meta,site_block,settings,lock")){
            if(pageTools!=(action is "bookmark" or "tab_meta" or "site_block"))continue;
            if(action=="settings"&&!pageTools)rows.Add(DialogRow("edit","Page tools","",Choose("Page tools")));
            Button? row=action switch{
                "new_tab"=>DialogRow("add","New tab","",Choose("New tab")),
                "private_tab"=>DialogRow("privacy","New private tab","",Choose("New private tab")),
                "bookmark"=>DialogRow("bookmarks","Bookmark current page","",Choose("Bookmark current page"),regular&&active?.Url!="about:blank"),
                "tab_meta"=>DialogRow("edit","Pin / group tab","",Choose("Pin / group tab")),
                "settings"=>DialogRow("settings","Settings","",Choose("Settings")),
                "lock" when appLockEnabled=>DialogRow("privacy","Lock now","",Choose("Lock now")),
                "site_block"=>DialogRow("privacy",active!=null&&policies.TryGetValue(profile,out var sitePolicy)&&Exempt(sitePolicy,active.Url)?"Enable blocking on this site":"Pause blocking on this site",active!=null?active.BlockedRequests+" requests blocked":"",Choose("Toggle site blocking"),regular&&blockAds&&active!=null&&Uri.TryCreate(active.Url,UriKind.Absolute,out var siteUri)&&(siteUri.Scheme is "http" or "https")&&siteUri.IdnHost.Contains('.')),
                _=>null
            };if(row!=null)rows.Add(row);
        }
        var actionGrid=new Grid{ColumnSpacing=6,RowSpacing=4};
        panel.Children.Add(actionGrid);
        int menuColumns=0;
        void LayoutActions(double width){
            int count=DesktopLayout.Columns(width,pageTools?1:2,200,6);
            if(count==menuColumns)return;menuColumns=count;
            actionGrid.Children.Clear();actionGrid.RowDefinitions.Clear();actionGrid.ColumnDefinitions.Clear();
            for(int c=0;c<count;c++)actionGrid.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
            for(int i=0;i<rows.Count;i++){
                if(i%count==0)actionGrid.RowDefinitions.Add(new(){Height=GridLength.Auto});
                Grid.SetRow(rows[i],i/count);Grid.SetColumn(rows[i],i%count);actionGrid.Children.Add(rows[i]);
            }
        }
        LayoutActions(DesktopLayout.BodyWidth(root.ActualWidth,pageTools?440:520));
        actionGrid.SizeChanged+=(_,e)=>LayoutActions(e.NewSize.Width);
        if(pageTools&&regular&&blockAds&&Setting("javascript")=="true"&&active!=null&&Uri.TryCreate(active.Url,UriKind.Absolute,out var pickUri)&&(pickUri.Scheme is "http" or "https")&&pickUri.IdnHost.Contains('.')&&policies.TryGetValue(profile,out var pickPolicy)&&!Exempt(pickPolicy,active.Url)){
            panel.Children.Add(DialogRow("privacy",pickerTab==active&&pickerUrl==active.Url?"Save picked element":"Block an element","",Choose("Pick element")));
            if(pickerTab==active)panel.Children.Add(DialogRow("close","Cancel element picker","",Choose("Cancel picker")));
        }
        if(pageTools)d.SecondaryButtonText="Back";
        var menuResult=await d.ShowAsync();
        if(pageTools&&menuResult==ContentDialogResult.Secondary){await Menu(false);return;}
        if(chosen=="Page tools"){await Menu(true);return;}
        if(chosen.StartsWith("quick:")){await CustomAction(chosen[6..]).Action();return;}
        if(chosen=="Pick element")await PickElement();
        if(chosen=="Cancel picker")await StopPicker();
        if(chosen=="New tab")await RequestNewTab();
        if(chosen=="New private tab")await AddTab(true);
        if(chosen=="Downloads")await Downloads();
        if(chosen=="Settings")await Settings();
        if(chosen=="Lock now"&&appLockEnabled)ShowAppLock();
        if(chosen=="Toggle site blocking"&&active is {Private:false} tab&&Uri.TryCreate(tab.Url,UriKind.Absolute,out var site)&&policies.TryGetValue(profile,out var policy)){
            var host=site.IdnHost.ToLowerInvariant().TrimEnd('.');
            var exceptions=policy.Exceptions.ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(Exempt(policy,tab.Url))exceptions.RemoveWhere(x=>host.Equals(x,StringComparison.OrdinalIgnoreCase)||host.EndsWith("."+x,StringComparison.OrdinalIgnoreCase));else exceptions.Add(host);
            SetSetting("filter_exceptions",string.Join("\n",exceptions));tab.View?.Reload();
        }
        if(chosen=="Pin / group tab")await TabMeta();
        if(chosen=="History"||chosen=="Bookmarks")await Records(chosen.ToLowerInvariant());
        if(chosen=="Bookmark current page"&&active!=null&&!active.Private&&active.Url!="about:blank"){
            Core.Call("bookmark",("profile",profile),("url",active.Url),("title",active.Title));status.Text="Bookmark saved";
        }
    }
    private async Task Records(string op) {
        var panel=Panel();var d=Dialog(op=="history"?"History":"Bookmarks",Scroll(panel));string? url=null;long? remove=null;
        foreach(var row in Core.Call(op,("profile",profile)).EnumerateArray()){
            var itemUrl=row.GetProperty("url").GetString()!;var title=row.GetProperty("title").GetString();var id=row.GetProperty("id").GetInt64();
            var b=DialogRow(op=="history"?"history":"bookmarks",string.IsNullOrEmpty(title)?itemUrl:title,itemUrl,()=>{url=itemUrl;d.Hide();});panel.Children.Add(b);
            if(op=="bookmarks"){var del=new Button{Content="Remove bookmark"};del.Click+=(_,_)=>{remove=id;d.Hide();};panel.Children.Add(del);}
        }
        if(op=="history")d.PrimaryButtonText="Clear history";
        var result=await d.ShowAsync();
        if(result==ContentDialogResult.Primary)Core.Call("clear_history",("profile",profile));
        if(remove.HasValue)Core.Call("remove_bookmark",("profile",profile),("id",remove.Value));
        if(url!=null)await Navigate(url);
    }
    private void CloseExtensionSide(){
        var old=sideView;sideView=null;sideExtension=null;
        sideFrame.Child=null;sideFrame.Visibility=Visibility.Collapsed;
        old?.Close();
    }
    private async Task ExtensionSide(string id,string name,string page){
        if(active?.Private==true||environment==null)throw new InvalidOperationException("Open a regular tab first.");
        if(root.ActualWidth<560)throw new InvalidOperationException("Widen the window to open a side panel.");
        CloseExtensionSide();
        var browser=new WebView2();sideView=browser;sideExtension=id;
        var content=new Grid{Padding=new Thickness(8),RowSpacing=6};
        content.RowDefinitions.Add(new(){Height=GridLength.Auto});content.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});
        var header=new Grid{ColumnSpacing=8};header.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});header.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        header.Children.Add(new TextBlock{Text=name,FontSize=16,VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
        var close=new Button{Content="×",CornerRadius=new CornerRadius(20)};close.Click+=(_,_)=>CloseExtensionSide();Grid.SetColumn(close,1);header.Children.Add(close);
        content.Children.Add(header);Grid.SetRow(browser,1);content.Children.Add(browser);
        sideFrame.Child=content;sideFrame.Width=Math.Clamp(root.ActualWidth*.35,220,400);sideFrame.Visibility=Visibility.Visible;
        try{
            var options=environment.CreateCoreWebView2ControllerOptions();options.ProfileName="profile-"+profile;
            await browser.EnsureCoreWebView2Async(environment,options);
            if(sideView!=browser)return;
            var engine=browser.CoreWebView2;engine.Settings.AreHostObjectsAllowed=false;engine.Settings.IsWebMessageEnabled=false;
            engine.NavigationStarting+=(_,e)=>{if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var uri)||uri.Scheme!="chrome-extension"||uri.Host!=id)e.Cancel=true;};
            engine.NewWindowRequested+=(_,e)=>e.Handled=true;
            engine.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
            engine.DownloadStarting+=(_,e)=>e.Cancel=true;
            engine.Navigate(page);
        }catch{if(sideView==browser)CloseExtensionSide();throw;}
    }
    private async Task ExtensionLauncher(){
        if(active?.Private==true)throw new InvalidOperationException("Open a regular tab first.");
        var p=active?.View?.CoreWebView2?.Profile??throw new InvalidOperationException("No active profile.");
        var panel=Panel();var dialog=Dialog("Extension actions",Scroll(panel));var folders=ExtensionFolders();
        Func<Task>? next=null;
        foreach(var ext in await p.GetBrowserExtensionsAsync()){
            if(!ext.IsEnabled||!folders.TryGetValue(ext.Id,out var folder))continue;
            var popup=ExtensionPage(ext.Id,folder,true);var side=ExtensionPage(ext.Id,folder,false,true);var options=ExtensionPage(ext.Id,folder,false);
            if(popup==null&&side==null&&options==null)continue;
            panel.Children.Add(new TextBlock{Text=ext.Name,FontSize=16});
            void Action(string label,Func<Task> operation){var b=new Button{Content=label,HorizontalAlignment=HorizontalAlignment.Stretch};b.Click+=(_,_)=>{next=operation;dialog.Hide();};panel.Children.Add(b);}
            if(popup!=null)Action("Open popup",()=>ExtensionPopup(ext.Id,ext.Name,popup));
            if(side!=null)Action("Open side panel",()=>ExtensionSide(ext.Id,ext.Name,side));
            if(options!=null)Action("Options",()=>AddTab(false,options));
        }
        if(panel.Children.Count==0)panel.Children.Add(new TextBlock{Text="No enabled extensions with declared pages."});
        dialog.PrimaryButtonText="Manage extensions";
        var result=await dialog.ShowAsync();if(next!=null)await next();else if(result==ContentDialogResult.Primary)await Extensions();
    }
    private async Task ExtensionPopup(string id,string name,string page){
        if(active?.Private==true||environment==null)throw new InvalidOperationException("Open a regular tab first.");
        var browser=new WebView2{Width=400,Height=420};
        var dialog=Dialog(name,browser);
        dialog.CloseButtonText="Close";
        bool dismissed=false;string? failure=null;
        browser.Loaded+=async(_,_)=>{
            try{
                var options=environment.CreateCoreWebView2ControllerOptions();options.ProfileName="profile-"+profile;
                await browser.EnsureCoreWebView2Async(environment,options);
                if(dismissed)return;
                var engine=browser.CoreWebView2;engine.Settings.AreHostObjectsAllowed=false;engine.Settings.IsWebMessageEnabled=false;
                engine.NavigationStarting+=(_,e)=>{if(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var uri)||uri.Scheme!="chrome-extension"||uri.Host!=id)e.Cancel=true;};
                engine.NewWindowRequested+=(_,e)=>e.Handled=true;
                engine.PermissionRequested+=(_,e)=>e.State=CoreWebView2PermissionState.Deny;
                engine.DownloadStarting+=(_,e)=>e.Cancel=true;
                engine.NavigationCompleted+=(_,e)=>{if(!e.IsSuccess)status.Text="Extension popup page failed: "+e.WebErrorStatus;};
                engine.Navigate(page);
            }catch(Exception e){failure=e.Message;if(!dismissed)dialog.Hide();}
        };
        try{await dialog.ShowAsync();}finally{dismissed=true;browser.Close();}
        if(failure!=null)throw new InvalidOperationException(failure);
    }
    private async Task Extensions() {
        if(active?.Private==true)throw new InvalidOperationException("Open a regular tab first.");
        var p=active?.View?.CoreWebView2?.Profile??throw new InvalidOperationException("No active profile.");
        var panel=Panel();var dialog=Dialog("Extensions — current profile",Scroll(panel));
        var folders=ExtensionFolders();
        Func<Task>? operation=null;
        AddSection(panel,"Install extensions",
            DialogRow("extension","Chrome Web Store","Browse listings in Mooncell",()=>{operation=()=>AddTab(false,ChromeExtensionImport.StoreHome);dialog.Hide();}),
            DialogRow("extension","Install from Chrome Web Store","Guided installation using Google Chrome",()=>{operation=()=>ExtensionStoreGuide(p);dialog.Hide();}),
            DialogRow("downloads","Import from Chrome","Choose an installed extension to copy to this profile",()=>{operation=()=>ImportChrome(p);dialog.Hide();}),
            DialogRow("downloads","Install from ZIP","Unpacked extension ZIP from a trusted developer",()=>{operation=()=>InstallExtensionZip(p);dialog.Hide();}),
            DialogRow("info","How extensions work","Compatibility, permissions and updating",()=>{operation=()=>ExtensionHelp();dialog.Hide();}));
        foreach(var ext in await p.GetBrowserExtensionsAsync()){
            panel.Children.Add(new TextBlock{Text=ext.Name,FontSize=16});
            var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
            var toggle=new Button{Content=ext.IsEnabled?"Disable":"Enable"};
            toggle.Click+=(_,_)=>{operation=async()=>{if(sideExtension==ext.Id)CloseExtensionSide();await ext.EnableAsync(!ext.IsEnabled);};dialog.Hide();};
            var remove=new Button{Content="Remove"};
            remove.Click+=(_,_)=>{operation=async()=>{if(sideExtension==ext.Id)CloseExtensionSide();await ext.RemoveAsync();if(folders.TryGetValue(ext.Id,out var previous))DeleteManagedExtension(previous);RememberExtension(ext.Id,null);};dialog.Hide();};
            buttons.Children.Add(toggle);buttons.Children.Add(remove);
            if(ext.IsEnabled&&folders.TryGetValue(ext.Id,out var folder)){
                foreach(var popup in new[]{false,true})if(ExtensionPage(ext.Id,folder,popup) is string page){
                    var open=new Button{Content=popup?"Popup":"Options"};open.Click+=(_,_)=>{operation=popup?()=>ExtensionPopup(ext.Id,ext.Name,page):()=>AddTab(false,page);dialog.Hide();};buttons.Children.Add(open);
                }
            }
            panel.Children.Add(buttons);
            if(ext.IsEnabled&&folders.TryGetValue(ext.Id,out var sideFolder)&&ExtensionPage(ext.Id,sideFolder,false,true) is string sidePage){
                var sideButton=new Button{Content="Open side panel"};sideButton.Click+=(_,_)=>{operation=()=>ExtensionSide(ext.Id,ext.Name,sidePage);dialog.Hide();};panel.Children.Add(sideButton);
            }
        }
        panel.Children.Add(new TextBlock{Text="Extensions are installed only in the selected regular profile. Choose Add folder for an unpacked extension, or use the guided Chrome import above.",TextWrapping=TextWrapping.Wrap,MaxWidth=350});
        dialog.PrimaryButtonText="Add folder";
        var result=await dialog.ShowAsync();
        if(operation!=null){await operation();return;}
        if(result==ContentDialogResult.Primary){
            var picker=new FolderPicker();picker.FileTypeFilter.Add("*");
            WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var folder=await picker.PickSingleFolderAsync();
            if(folder!=null)await InstallFolder(p,folder.Path,false);
        }
    }
    private static TextBlock ExtensionText(string value)=>new(){Text=value,TextWrapping=TextWrapping.Wrap,MaxWidth=420};
    private async Task ExtensionHelp(){
        var panel=Panel();
        panel.Children.Add(ExtensionText("1. Open Install from Chrome Web Store and choose Open in Chrome. Install the extension in Chrome using its normal permission prompt."));
        panel.Children.Add(ExtensionText("2. Return to Mooncell > Extensions > Import from Chrome. Choose the extension and confirm the permissions."));
        panel.Children.Add(ExtensionText("Alternatively, select Add folder (a folder containing manifest.json) or Install from ZIP (an unpacked archive from a trusted developer). CRX files are not accepted."));
        panel.Children.Add(ExtensionText("Mooncell copies extension files into this profile's own storage. Chrome cookies, credentials and extension settings are not copied. Extensions without a stable manifest key may receive a different ID."));
        panel.Children.Add(ExtensionText("WebView2 supports many Chromium extensions, but not every Chrome API. Direct store install, automatic store updates and native browser-action context are unavailable. Popup, options and side pages are opened by Mooncell where supported. Reimport an updated version and verify the old copy before removing it."));
        panel.Children.Add(ExtensionText("Install only extensions you trust. Extensions may read or change websites and their data. Private browsing does not automatically enable extensions."));
        await Dialog("Extension installation guide",Scroll(panel)).ShowAsync();
    }
    private static void OpenStoreInChrome(string input){
        var address=ChromeExtensionImport.StoreUrl(input);
        var candidates=new[]{Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86}
            .Select(folder=>Environment.GetFolderPath(folder)).Where(path=>!string.IsNullOrWhiteSpace(path)&&Path.IsPathRooted(path))
            .Select(path=>Path.Combine(path,"Google","Chrome","Application","chrome.exe"));
        var chrome=candidates.FirstOrDefault(File.Exists)??throw new InvalidOperationException("Google Chrome was not found in its standard installation locations. Open the Chrome Web Store manually in Chrome, then return to Import from Chrome.");
        var launch=new System.Diagnostics.ProcessStartInfo{FileName=chrome,UseShellExecute=false};
        launch.ArgumentList.Add(address);
        using var process=System.Diagnostics.Process.Start(launch);
    }
    private async Task ExtensionStoreGuide(CoreWebView2Profile p){
        var panel=Panel();var dialog=Dialog("Install from Chrome Web Store",Scroll(panel));
        string initial=ChromeExtensionImport.StoreHome;
        try{initial=ChromeExtensionImport.StoreUrl(active?.Url);}catch{}
        var address=new TextBox{Header="Chrome Web Store link",Text=initial,TextWrapping=TextWrapping.Wrap};
        panel.Children.Add(ExtensionText("Chrome's Add to Chrome button cannot install directly into WebView2. Use Chrome to install the official store extension, then import its files here."));
        panel.Children.Add(address);
        var launch=new Button{Content="Open in Chrome",HorizontalAlignment=HorizontalAlignment.Stretch};
        var feedback=ExtensionText("");launch.Click+=(_,_)=>{try{OpenStoreInChrome(address.Text);feedback.Text="Install in Chrome, then return here and select Import installed extensions.";}catch(Exception error){feedback.Text=error.Message;}};
        panel.Children.Add(launch);panel.Children.Add(feedback);
        panel.Children.Add(ExtensionText("The import step does not transfer Chrome browsing data. You can choose which Mooncell profile receives the extension by opening that profile first."));
        dialog.PrimaryButtonText="Import installed extensions";
        if(await dialog.ShowAsync()==ContentDialogResult.Primary)await ImportChrome(p);
    }
    private const string ProtonPassId="ghmbeldphafepmbegfdlkpapadhbakde";
    private async Task ProtonPassSettings(){
        if(active?.Private==true)throw new InvalidOperationException("Open a regular tab first.");
        var p=active?.View?.CoreWebView2?.Profile??throw new InvalidOperationException("No active profile.");
        var panel=Panel();var dialog=Dialog("Proton Pass",Scroll(panel));string next="";
        panel.Children.Add(ExtensionText("Use the official Proton Pass extension in this profile. Sign in inside Proton Pass; Mooncell never handles your Proton account password. WebView2 may not support all extension APIs, including autofill on some pages."));
        var native=new ToggleSwitch{Header="WebView2 password saving and autofill",IsOn=Setting("passwords")=="true"};
        native.Toggled+=(_,_)=>SetSetting("passwords",native.IsOn?"true":"false");panel.Children.Add(native);
        panel.Children.Add(DialogRow("extension","Open official Chrome Web Store","Install Proton Pass in Chrome first",()=>{try{OpenStoreInChrome("https://chromewebstore.google.com/detail/proton-pass/"+ProtonPassId);}catch(Exception e){status.Text=e.Message;}}));
        panel.Children.Add(DialogRow("downloads","Import Proton Pass","Copy the installed official extension to this profile",()=>{next="import";dialog.Hide();}));
        panel.Children.Add(DialogRow("profile","Open Proton Pass web vault","Manage passwords using the official website",()=>{next="vault";dialog.Hide();}));
        panel.Children.Add(DialogRow("extension","Manage installed extensions","Open extension popup and sign in",()=>{next="extensions";dialog.Hide();}));
        await dialog.ShowAsync();
        if(next=="import")await ImportChrome(p,ProtonPassId);
        if(next=="vault")await AddTab(false,"https://pass.proton.me/");
        if(next=="extensions")await Extensions();
    }
    private async Task InstallExtensionZip(CoreWebView2Profile p){
        var picker=new FileOpenPicker();picker.FileTypeFilter.Add(".zip");
        WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
        var file=await picker.PickSingleFileAsync();if(file==null)return;
        var rootPath=ManagedExtensionRoot;
        var prepared=await Task.Run(()=>ChromeExtensionImport.ExtractZip(file.Path,rootPath));
        await InstallFolder(p,prepared,false,true,file.Name);
    }
    private string ManagedExtensionRoot=>Path.Combine(Core.Data,"managed-extensions",profile.ToString());
    private void DeleteManagedExtension(string path){
        try{
            if(string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(ManagedExtensionRoot),StringComparison.OrdinalIgnoreCase)
                && Guid.TryParseExact(Path.GetFileName(path),"N",out _))Directory.Delete(path,true);
        }catch{}
    }
    private async Task ImportChrome(CoreWebView2Profile p,string? onlyId=null){
        var rootPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Google","Chrome","User Data");
        var entries=await Task.Run(()=>ChromeExtensionImport.Discover(rootPath).Where(e=>onlyId==null||e.Id==onlyId).ToArray());
        var panel=Panel();var d=Dialog("Import from Chrome",Scroll(panel));ChromeExtensionImport.Candidate? choice=null;
        panel.Children.Add(new TextBlock{Text="Install the extension in Chrome first. Mooncell imports a local unpacked copy; it will not receive automatic Chrome store updates.",TextWrapping=TextWrapping.Wrap,MaxWidth=350});
        foreach(var entry in entries)panel.Children.Add(DialogRow("extension",entry.Name,entry.Profile+" · "+entry.Version,()=>{choice=entry;d.Hide();}));
        if(entries.Length==0)panel.Children.Add(ExtensionText("No installed Chrome extensions found. Install the extension in desktop Chrome first, then reopen Import from Chrome. For a custom Chrome data location, select Add folder and choose its version folder containing manifest.json."));
        await d.ShowAsync();if(choice!=null)await InstallFolder(p,choice.Folder,true);
    }
    private async Task InstallFolder(CoreWebView2Profile p,string folder,bool import,bool prepared=false,string? sourceLabel=null){
        // Copy first so the permission preview describes the exact bytes that will be installed.
        var managedRoot=ManagedExtensionRoot;
        string path=prepared?folder:await Task.Run(()=>ChromeExtensionImport.Copy(folder,managedRoot));
        bool installedSuccessfully=false;
        try{
            using var manifest=ChromeExtensionImport.ReadManifest(path);
            var permissions=new List<string>();
            foreach(var key in new[]{"permissions","host_permissions","optional_permissions","optional_host_permissions"})
                if(manifest.RootElement.TryGetProperty(key,out var list)&&list.ValueKind==JsonValueKind.Array)permissions.AddRange(list.EnumerateArray().Select(x=>x.ToString()));
            if(manifest.RootElement.TryGetProperty("content_scripts",out var scripts)&&scripts.ValueKind==JsonValueKind.Array)
                foreach(var script in scripts.EnumerateArray())if(script.TryGetProperty("matches",out var matches)&&matches.ValueKind==JsonValueKind.Array)permissions.AddRange(matches.EnumerateArray().Select(x=>x.ToString()));
            string name=manifest.RootElement.GetProperty("name").GetString()??"Extension";
            string version=manifest.RootElement.GetProperty("version").GetString()??"";
            var details=Panel();details.Children.Add(ExtensionText(name+" · "+version+"\n\nOnly install extensions you trust. They may read or modify browsing data. "+(import?"This is an imported unpacked copy, not a verified Chrome Store installation.":"Mooncell will keep a local managed copy.")+"\n"+(sourceLabel??folder)+"\n\nDeclared permissions and sites: "+(permissions.Count==0?"None listed":string.Join(", ",permissions.Distinct()))+"\n\nWebView2 may not support every extension API."));
            var confirm=Dialog("Install extension?",Scroll(details));
            confirm.PrimaryButtonText="Install";
            if(await confirm.ShowAsync()!=ContentDialogResult.Primary)return;
            if(appLocked||active?.Private==true)throw new InvalidOperationException("Unlock Mooncell and select a regular tab before installing.");
            var previous=ExtensionFolders();
            var installed=await p.AddBrowserExtensionAsync(path);installedSuccessfully=true;
            RememberExtension(installed.Id,path);
            if(previous.TryGetValue(installed.Id,out var old)&&old!=path)DeleteManagedExtension(old);
            status.Text="Installed "+installed.Name+" — open Extensions to manage it";
        }finally{if(!installedSuccessfully)DeleteManagedExtension(path);}
    }
    private async Task DeleteProfile(long target){
        if(DirectDownloads.ActiveFor(target))throw new InvalidOperationException("Finish or cancel this profile’s direct downloads first.");
        var rows=Core.Call("profiles").EnumerateArray().ToArray();
        long protectedId=rows.Min(x=>x.GetProperty("id").GetInt64());
        if(target==protectedId)throw new InvalidOperationException("Keep the default profile.");
        CheckProfileSwitch();
        var name=rows.First(x=>x.GetProperty("id").GetInt64()==target).GetProperty("name").GetString();
        var confirmation=Dialog("Delete "+name+"?",new TextBlock{Text="This removes its browser data and extensions. Downloaded files are kept.",TextWrapping=TextWrapping.Wrap});
        confirmation.PrimaryButtonText="Delete";
        if(await confirmation.ShowAsync()!=ContentDialogResult.Primary)return;
        if(target==profile)await SwitchProfile(protectedId);
        if(parkedProfiles.Remove(target,out var cached))foreach(var tab in cached)Dispose(tab);
        if(environment==null)throw new InvalidOperationException("WebView2 is not available.");
        var view=new WebView2{Visibility=Visibility.Collapsed};webHost.Children.Add(view);
        try{
            var options=environment.CreateCoreWebView2ControllerOptions();options.ProfileName="profile-"+target;
            await view.EnsureCoreWebView2Async(environment,options);view.CoreWebView2.Profile.Delete();
        }finally{webHost.Children.Remove(view);view.Close();}
        Core.Call("delete_profile",("profile",target));policies.Remove(target);BlockingWorker.Clear(target);RefreshTabs();
        try{Core.Call("engine_clear",("profile",target));}catch{}
        try{File.Delete(Path.Combine(Core.Data,$"extensions-{target}.json"));}catch{}
        try{Directory.Delete(Path.Combine(Core.Data,"managed-extensions",target.ToString()),true);}catch{}
        try{Directory.Delete(Path.Combine(Core.Data,"tab-previews",target.ToString()),true);}catch{}
    }
    private async Task TabMeta(){
        if(active is not { } t)return;
        var panel=Panel();var pin=new CheckBox{Content="Pin tab",IsChecked=t.Pinned};var group=new TextBox{Header="Group name",Text=t.Group,MaxLength=48};
        panel.Children.Add(pin);panel.Children.Add(group);var dialog=Dialog("Tab settings",panel);dialog.PrimaryButtonText="Save";
        if(await dialog.ShowAsync()==ContentDialogResult.Primary){t.Pinned=pin.IsChecked==true;t.Group=group.Text;if(!t.Private)Core.Call("tab_meta",("profile",profile),("id",t.Id),("group",t.Group),("pinned",t.Pinned));RefreshTabs();}
    }
    private async Task Settings(){
        while(!closed){
            var panel=Panel();var d=Dialog("Settings",Scroll(panel));string selected="";
            Action Choose(string value)=>()=>{selected=value;d.Hide();};
            bool regular=active?.Private!=true,portable=!tabs.Any(t=>t.Private);
            var profileCard=DialogRow("profile",profileButton.Content?.ToString()??"Personal","Manage browser profiles",Choose("profiles"));
            if(!palette.HighContrast)profileCard.Background=palette.SecondaryContainer;profileCard.MinHeight=72;panel.Children.Add(profileCard);
            AddSection(panel,"Browsing",
                DialogRow("search","Search engine",SearchName(),Choose("search")),
                DialogRow("settings","Appearance","Theme and homepage",Choose("appearance")),
                DialogRow("edit","Customization","Theme, layout, gestures and presets",Choose("customization")));
            AddSection(panel,"Browser tools",
                DialogRow("extension","Extensions","Manage this profile's extensions",Choose("extensions"),regular),
                DialogRow("downloads","Download settings","Storage, speed and connections",Choose("downloads")),
                DialogRow("info","Performance","Maximum live tabs",Choose("performance")));
            AddSection(panel,"Privacy & security",
                DialogRow("privacy","Privacy and security","Protection and custom rules",Choose("privacy")),
                DialogRow("privacy","App lock",appLockEnabled?"Enabled":"Disabled",Choose("appLock")),
                DialogRow("profile","Proton Pass & passwords","Password manager and autofill",Choose("proton"),regular));
            AddSection(panel,"Your data",
                DialogRow("profile","Personal data","History, bookmarks and shortcuts",Choose("data"),regular),
                DialogRow("privacy","Backup & Restore","Portable encrypted browser data",Choose("backup"),portable));
            AddSection(panel,"About",
                DialogRow("settings","Default browser","Windows system settings",Choose("default")),
                DialogRow("downloads","App updates","Check and install stable releases",Choose("updates")),
                DialogRow("info","Version "+AppUpdates.CurrentVersion,"Mooncell",()=>{},false));
            await d.ShowAsync();
            if(selected=="")return;
            if(selected=="customization"){await CustomizationSettings();return;}
            if(selected=="profiles"){await Profiles();return;}
            if(selected=="extensions"){await Extensions();return;}
            if(selected=="downloads"){var downloadPanel=Panel();downloadPanel.Children.Add(ExtensionText("Completed downloads are saved to "+DownloadFolder.Root()));downloadPanel.Children.Add(DownloadControls(profile));var dd=Dialog("Download settings",Scroll(downloadPanel));dd.PrimaryButtonText="Open download manager";if(await dd.ShowAsync()==ContentDialogResult.Primary)await Downloads();return;}
            if(selected=="default"){await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:defaultapps"));return;}
            if(selected=="data"){await DataSettings();return;}
            if(selected=="backup"){await BackupSettings();return;}
            if(selected=="appLock"){await AppLockSettings();return;}
            if(selected=="proton"){await ProtonPassSettings();return;}
            if(selected=="updates"){await UpdateSettings();return;}
            await EditSettings(selected);
        }
    }
    private async Task UpdateSettings(){
        var panel=Panel();
        var heading=new TextBlock{Text="Mooncell "+AppUpdates.CurrentVersion,FontSize=22,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
        var feedback=new TextBlock{Text="Checking GitHub Releases…",TextWrapping=TextWrapping.Wrap};
        var details=new TextBlock{TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed};
        var notes=new TextBlock{TextWrapping=TextWrapping.Wrap,Visibility=Visibility.Collapsed,MaxWidth=510};
        var bar=new ProgressBar{Minimum=0,Maximum=100,Visibility=Visibility.Collapsed,Height=5};
        var check=new Button{Content="Check for updates",CornerRadius=new CornerRadius(18),HorizontalAlignment=HorizontalAlignment.Stretch};
        var pause=new Button{Content="Pause download",CornerRadius=new CornerRadius(18),HorizontalAlignment=HorizontalAlignment.Stretch,Visibility=Visibility.Collapsed};
        var install=new Button{Content="Install update",CornerRadius=new CornerRadius(18),HorizontalAlignment=HorizontalAlignment.Stretch,IsEnabled=false};
        if(!palette.HighContrast){install.Background=palette.Primary;install.Foreground=palette.OnPrimary;}
        panel.Children.Add(heading);panel.Children.Add(feedback);panel.Children.Add(bar);panel.Children.Add(check);panel.Children.Add(details);panel.Children.Add(install);panel.Children.Add(pause);
        panel.Children.Add(new TextBlock{Text="Regular profiles and tabs are retained. Installed copies update in place and reopen; portable copies use normal setup. Interrupted downloads resume automatically.",TextWrapping=TextWrapping.Wrap,FontSize=12,Opacity=.8});
        panel.Children.Add(notes);
        var d=Dialog("App updates",Scroll(panel));d.CloseButtonText="Close";
        using var cancellation=new CancellationTokenSource();
        var token=cancellation.Token;
        AppUpdates.Release? release=null;
        CancellationTokenSource? transfer=null;
        pause.Click+=(_,_)=>transfer?.Cancel();
        bool running=false,finished=false,launch=false;
        async Task Check(){
            if(running||finished)return;
            running=true;check.IsEnabled=false;install.IsEnabled=false;
            details.Visibility=Visibility.Collapsed;notes.Visibility=Visibility.Collapsed;
            feedback.Text="Checking GitHub Releases…";bar.IsIndeterminate=true;bar.Visibility=Visibility.Visible;
            try{
                release=await AppUpdates.Check(token);
                if(finished)return;
                feedback.Text=release==null?"You are up to date.":"A new stable version is available.";
                if(release is {} available){
                    details.Text=$"Version {available.Version} · {available.Size/1048576.0:F1} MB · Windows x64";
                    details.Visibility=Visibility.Visible;
                    notes.Text=string.IsNullOrWhiteSpace(available.Notes)?"":"Release notes\n"+available.Notes;
                    notes.Visibility=notes.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
                }
            }catch(OperationCanceledException){if(!finished)feedback.Text="Update check timed out or was canceled.";}
            catch(Exception error){if(!finished)feedback.Text=error.Message;}
            finally{running=false;if(!finished){bar.Visibility=Visibility.Collapsed;check.IsEnabled=true;install.IsEnabled=release!=null;}}
        }
        check.Click+=async(_,_)=>await Check();
        d.Opened+=async(_,_)=>await Check();
        install.Click+=async(_,_)=>{
            var available=release;if(running||finished||available==null)return;
            running=true;check.IsEnabled=false;install.IsEnabled=false;bar.IsIndeterminate=false;bar.Value=0;bar.Visibility=Visibility.Visible;
            feedback.Text="Preparing verified update…";pause.Visibility=Visibility.Visible;
            using var downloadCancel=CancellationTokenSource.CreateLinkedTokenSource(token);transfer=downloadCancel;
            try{
                var reporter=new Progress<long>(bytes=>{
                    if(finished)return;
                    bar.Value=100.0*bytes/available.Size;
                    feedback.Text=bytes==available.Size?"Verifying installer…":$"Downloading {bytes/1048576.0:F1} / {available.Size/1048576.0:F1} MB · {100*bytes/available.Size}%";
                });
                var path=await AppUpdates.Download(available,reporter,downloadCancel.Token);
                if(finished||closed||appLocked||downloadCancel.IsCancellationRequested)return;
                feedback.Text="Verified. Starting Windows Setup…";
                // The installer is the official versioned release asset, never a
                // browser-supplied URL. Setup remains interactive.
                using var process=System.Diagnostics.Process.Start(AppUpdates.InstallerStart(path));
                if(process==null)throw new InvalidOperationException("Windows Setup did not start.");
                await Task.Delay(250);
                if(process.HasExited&&process.ExitCode!=0)throw new InvalidOperationException("Windows Setup exited before installation. Try again.");
                launch=true;d.Hide();
            }catch(OperationCanceledException){if(!finished)feedback.Text="Download paused. Tap Install update to resume.";}
            catch(Exception error){if(!finished)feedback.Text=error.Message;}
            finally{transfer=null;running=false;if(!finished&&!launch){bar.Visibility=Visibility.Collapsed;pause.Visibility=Visibility.Collapsed;check.IsEnabled=true;install.IsEnabled=true;install.Content="Resume / install update";}}
        };
        try{await d.ShowAsync();}
        finally{finished=true;cancellation.Cancel();}
        if(launch&&!closed)Close();
    }
    private async Task BackupSettings(){
        var panel=Panel();var d=Dialog("Backup & Restore",Scroll(panel));string selected="";
        Action Choose(string value)=>()=>{selected=value;d.Hide();};
        AddSection(panel,"Backup",
            DialogRow("privacy","Complete browser backup","All regular profiles",Choose("workspace")),
            DialogRow("privacy","Legacy profile backup","",Choose("local")),
            DialogRow("sync","Remote backup","",Choose("remote")));
        await d.ShowAsync();
        if(selected=="workspace")await WorkspaceBackup();if(selected=="local")await Backup();if(selected=="remote")await RemoteBackup();
    }
    private async Task DataSettings(){
        var panel=Panel();var d=Dialog("Personal data",Scroll(panel));string selected="";
        Action Choose(string value)=>()=>{selected=value;d.Hide();};
        AddSection(panel,"Library",
            DialogRow("history","History","",Choose("history")),
            DialogRow("bookmarks","Bookmarks","",Choose("bookmarks")),
            DialogRow("home","Start page shortcuts","",Choose("shortcuts")));
        AddSection(panel,"Privacy",
            DialogRow("delete","Clear browsing data","Cookies, history and cache",Choose("clear"),!tabs.Any(t=>t.Private)));
        await d.ShowAsync();
        if(selected=="history"||selected=="bookmarks")await Records(selected);
        if(selected=="shortcuts")await ManageShortcuts();
        if(selected=="clear"){
            var verify=Dialog("Clear profile browsing data?",new TextBlock{Text="Cookies, cache, permissions, passwords and browsing history may be removed.",TextWrapping=TextWrapping.Wrap});verify.PrimaryButtonText="Clear";
            if(await verify.ShowAsync()==ContentDialogResult.Primary){
                var p=active?.View?.CoreWebView2?.Profile??throw new InvalidOperationException("No active profile");
                previewGeneration++;await p.ClearBrowsingDataAsync();try{Directory.Delete(Path.Combine(Core.Data,"tab-previews",profile.ToString()),true);}catch{}Core.Call("clear_history",("profile",profile));status.Text="Browsing data cleared";
            }
        }
    }
    private sealed record SearchProvider(string Id,string Name);
    private SearchProvider[] SearchProviders()=>Core.Call("search_engines").EnumerateArray().Select(r=>new SearchProvider(r.GetProperty("id").GetString()!,r.GetProperty("name").GetString()!)).ToArray();
    private string SearchName()=>SearchProviders().FirstOrDefault(r=>r.Id==Setting("search","duckduckgo"))?.Name??"DuckDuckGo";
    private async Task EditSettings(string section){
        var panel=Panel();var setters=new List<Action>();
        var title=section switch{"search"=>"Search engine","appearance"=>"Appearance","privacy"=>"Privacy and security","performance"=>"Performance",_=>"Settings"};
        var d=Dialog(title,Scroll(panel));d.PrimaryButtonText="Save";d.CloseButtonText="Back";
        ComboBox Choice(string header,string key,string[] choices){
            var box=new ComboBox{Header=header,ItemsSource=choices,SelectedItem=Setting(key),HorizontalAlignment=HorizontalAlignment.Stretch};
            panel.Children.Add(box);setters.Add(()=>SetSetting(key,box.SelectedItem?.ToString()??Setting(key)));return box;
        }
        void Toggle(string label,string key,string subtitle=""){
            var row=new Grid{ColumnSpacing=10,Padding=new Thickness(10,8,10,8)};row.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
            var text=new StackPanel{Spacing=3,VerticalAlignment=VerticalAlignment.Center};text.Children.Add(new TextBlock{Text=label,FontSize=15,TextWrapping=TextWrapping.Wrap});
            if(subtitle.Length>0)text.Children.Add(new TextBlock{Text=subtitle,FontSize=12*UiScale,Opacity=.75,TextWrapping=TextWrapping.Wrap});
            row.Children.Add(text);var toggle=new ToggleSwitch{IsOn=Setting(key)=="true",OnContent="",OffContent="",MinWidth=0};Grid.SetColumn(toggle,1);row.Children.Add(toggle);
            var card=new Border{Child=row,CornerRadius=new CornerRadius(16)};if(!palette.HighContrast)card.Background=palette.Container;panel.Children.Add(card);
            setters.Add(()=>SetSetting(key,toggle.IsOn?"true":"false"));
        }
        bool subscriptions=false;
        if(section=="search"){
            var providers=SearchProviders();
            var box=new ComboBox{Header="Search provider",ItemsSource=providers,DisplayMemberPath="Name",SelectedIndex=Math.Max(0,Array.FindIndex(providers,r=>r.Id==Setting("search","duckduckgo"))),HorizontalAlignment=HorizontalAlignment.Stretch};
            panel.Children.Add(box);setters.Add(()=>SetSetting("search",(box.SelectedItem as SearchProvider)?.Id??"duckduckgo"));
            var custom=new TextBox{Header="Custom HTTPS template with {query}",Text=Setting("custom_search"),TextWrapping=TextWrapping.Wrap};panel.Children.Add(custom);setters.Add(()=>{if(custom.Text.Length>0)SetSetting("custom_search",custom.Text);});
        }
        if(section=="appearance"){
            Choice("App theme","theme",["system","dark","light"]);
            var home=new TextBox{Header="Homepage URL",PlaceholderText="Leave blank for start page",Text=Setting("homepage")};panel.Children.Add(home);setters.Add(()=>SetSetting("homepage",home.Text));
        }
        if(section=="performance"){
            var limit=new Slider{Header="Maximum live tabs",Minimum=1,Maximum=12,StepFrequency=1,Value=int.TryParse(Setting("tab_limit"),out int n)?n:3};
            panel.Children.Add(limit);panel.Children.Add(new TextBlock{Text="Inactive tabs reload when needed; saved tab records remain available.",TextWrapping=TextWrapping.Wrap,Opacity=.8});setters.Add(()=>SetSetting("tab_limit",((int)limit.Value).ToString()));
        }
        if(section=="privacy"){
            Toggle("Tracking protection","tracking");Toggle("Content blocking","ad_block");Toggle("Advanced Rust blocker","advanced_block","Required for uBlock and EasyList subscriptions");Toggle("uBlock & EasyList protection","builtin_filters","Automatically refresh upstream lists");Toggle("JavaScript","javascript");Toggle("HTTPS-only navigation","https_only");
            var exceptions=new TextBox{Header="Sites with blocking paused (one lowercase domain per line)",Text=Setting("filter_exceptions"),AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=80};panel.Children.Add(exceptions);setters.Add(()=>SetSetting("filter_exceptions",string.Join("\n",exceptions.Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim().ToLowerInvariant()).Where(x=>x.Length>0).Distinct())));
            var originalRules=Core.Call("filter_source",("profile",profile)).GetString()??"";
            var filterText=new TextBox{Header="Custom network and cosmetic filters",Text=originalRules,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,Height=130};panel.Children.Add(filterText);
            panel.Children.Add(new TextBlock{Text="Hosts, domain rules, paths, supported resource types and CSS selectors. Reload pages after saving.",TextWrapping=TextWrapping.Wrap,Opacity=.75});
            var importRules=new Button{Content="Import filter file…",CornerRadius=new CornerRadius(16)};
            importRules.Click+=async(_,_)=>{
                try{
                    var picker=new FileOpenPicker();picker.FileTypeFilter.Add("*");WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
                    var file=await picker.PickSingleFileAsync();if(file==null)return;
                    using var input=File.OpenRead(file.Path);if(input.Length>1024*1024)throw new InvalidOperationException("Filter file exceeds 1 MiB.");
                    using var reader=new StreamReader(input);var imported=await reader.ReadToEndAsync();if(System.Text.Encoding.UTF8.GetByteCount(imported)>1024*1024)throw new InvalidOperationException("Filter file exceeds 1 MiB.");
                    filterText.Text=imported;
                }catch(Exception e){status.Text=e.Message;}
            };panel.Children.Add(importRules);
            panel.Children.Add(DialogRow("sync","Filter subscriptions","",()=>{subscriptions=true;d.Hide();}));
            setters.Add(()=>{if(filterText.Text==originalRules)return;var result=Core.Call("filter_set",("profile",profile),("rules",filterText.Text));ReadFilters();status.Text="Filter rules saved; skipped "+result.GetProperty("skipped").GetInt32()+" unsupported rules";});
        }
        var result=await d.ShowAsync();
        if(subscriptions){await SubscriptionSettings();return;}
        if(result==ContentDialogResult.Primary)foreach(var setter in setters)setter();
    }
    private static readonly (string Key,string Label)[] BackupSections=[
        ("tabs","Tabs, order, groups & saved sessions"),("bookmarks","Bookmarks"),("history","History"),
        ("shortcuts","Start page shortcuts"),("settings","Settings & appearance"),("filters","Blocking rules & subscriptions"),
        ("downloads","Download history"),("files","Downloaded files (up to 12 MiB)"),("cookies","Website cookies (Windows)")];
    private static TextBlock BackupText(string message)=>new(){Text=message,TextWrapping=TextWrapping.Wrap,MaxWidth=420};
    private Dictionary<string,CheckBox> BackupChoices(StackPanel panel,HashSet<string>? available=null){
        var boxes=new Dictionary<string,CheckBox>();
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var all=new Button{Content="Select all",CornerRadius=new CornerRadius(18)};
        var none=new Button{Content="Clear",CornerRadius=new CornerRadius(18)};
        all.Click+=(_,_)=>{foreach(var b in boxes.Values)if(b.IsEnabled)b.IsChecked=true;};
        none.Click+=(_,_)=>{foreach(var b in boxes.Values)b.IsChecked=false;};
        actions.Children.Add(all);actions.Children.Add(none);panel.Children.Add(actions);
        foreach(var (key,label) in BackupSections){
            var enabled=available==null||available.Contains(key);
            var check=new CheckBox{Content=label,IsEnabled=enabled,IsChecked=enabled&&(available!=null||key!="files")};
            panel.Children.Add(check);boxes[key]=check;
        }
        boxes["files"].Checked+=(_,_)=>boxes["downloads"].IsChecked=true;
        boxes["downloads"].Unchecked+=(_,_)=>boxes["files"].IsChecked=false;
        return boxes;
    }
    private async Task<T> WithCookieManager<T>(long owner,Func<CoreWebView2CookieManager,Task<T>> work){
        if(environment==null)throw new InvalidOperationException("WebView2 is not available.");
        // A temporary non-private controller never navigates to a website.
        var view=new WebView2{Visibility=Visibility.Collapsed};
        webHost.Children.Add(view);
        try{
            var options=environment.CreateCoreWebView2ControllerOptions();
            options.ProfileName="profile-"+owner;options.IsInPrivateModeEnabled=false;
            await view.EnsureCoreWebView2Async(environment,options);
            return await work(view.CoreWebView2.CookieManager);
        }finally{webHost.Children.Remove(view);view.Close();}
    }
    private async Task<List<object>> ExportCookies(){
        var output=new List<object>();
        foreach(var row in Core.Call("profiles").EnumerateArray()){
            var id=row.GetProperty("id").GetInt64();
            var cookies=await WithCookieManager(id,async manager=>{
                var records=new List<object>();
                foreach(var c in await manager.GetCookiesAsync("")){
                    // WinUI 3 uses the WinRT projection (Expires is Unix seconds).
                    records.Add(new {name=c.Name,value=c.Value,domain=c.Domain,path=c.Path,
                        secure=c.IsSecure,httpOnly=c.IsHttpOnly,session=c.IsSession,
                        expires=c.IsSession?0d:c.Expires,sameSite=(int)c.SameSite});
                }
                return records;
            });
            output.Add(new object[]{id,cookies});
        }
        return output;
    }
    private async Task<(int Restored,int Failed)> RestoreCookies(JsonElement rows){
        int restored=0,failed=0;
        foreach(var row in rows.EnumerateArray()){
            var owner=row[0].GetInt64();var cookies=row[1];
            try{
                await WithCookieManager(owner,manager=>{
                    foreach(var item in cookies.EnumerateArray())try{
                        string Get(string key)=>item.GetProperty(key).GetString()!;
                        var cookie=manager.CreateCookie(Get("name"),Get("value"),Get("domain"),Get("path"));
                        cookie.IsSecure=item.GetProperty("secure").GetBoolean();
                        cookie.IsHttpOnly=item.GetProperty("httpOnly").GetBoolean();
                        cookie.SameSite=(CoreWebView2CookieSameSiteKind)item.GetProperty("sameSite").GetInt32();
                        if(!item.GetProperty("session").GetBoolean()){
                            var expiry=item.GetProperty("expires").GetDouble();
                            if(expiry<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()){failed++;continue;}
                            cookie.Expires=expiry;
                        }
                        manager.AddOrUpdateCookie(cookie);restored++;
                    }catch{failed++;}
                    return Task.FromResult(true);
                });
            }catch{failed+=cookies.GetArrayLength();}
        }
        return (restored,failed);
    }
    private async Task WorkspaceBackup(){
        if(DirectDownloads.Active)throw new InvalidOperationException("Wait for or pause direct downloads before backing up.");
        CheckProfileSwitch();
        var panel=Panel();
        panel.Children.Add(BackupText("Export all regular profiles into one encrypted file. Private browsing is never included."));
        var choices=BackupChoices(panel);
        var pass=new PasswordBox{Header="Backup password (8+ characters)"};panel.Children.Add(pass);
        panel.Children.Add(BackupText("Cookies can restore eligible Windows website logins, but server expiry, device binding and partitioned cookies may prevent recovery. Web storage, saved passwords, autofill, engine permissions and Android cookies are not portable. Optional files: 12 MiB. Maximum backup: 64 MiB."));
        var dialog=Dialog("Backup & Restore",Scroll(panel));dialog.PrimaryButtonText="Export";dialog.SecondaryButtonText="Open backup";
        var result=await dialog.ShowAsync();if(result==ContentDialogResult.None)return;
        var password=pass.Password;pass.Password="";if(password.Length<8)throw new InvalidOperationException("Use at least eight characters.");
        var sections=choices.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();
        progress.Visibility=Visibility.Visible;
        try{
            if(result==ContentDialogResult.Primary){
                var picker=new FileSavePicker{SuggestedFileName="Mooncell-workspace"};picker.FileTypeChoices.Add("Mooncell encrypted workspace",new List<string>{".mcb"});
                WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
                var file=await picker.PickSaveFileAsync();if(file==null)return;
                status.Text="Encrypting workspace…";
                var cookies=sections.Contains("cookies")?await ExportCookies():new List<object>();
                var data=await Task.Run(()=>Core.Call("export_workspace",("password",password),("sections",sections),("cookies",cookies)).GetString()!);
                await File.WriteAllTextAsync(file.Path,data);status.Text="Encrypted workspace exported";
            }else{
                var picker=new FileOpenPicker();picker.FileTypeFilter.Add(".mcb");WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
                var file=await picker.PickSingleFileAsync();if(file==null)return;
                if(new FileInfo(file.Path).Length>64*1024*1024)throw new InvalidOperationException("Backup exceeds size limit.");
                status.Text="Validating encrypted backup…";var data=await File.ReadAllTextAsync(file.Path);
                var preview=await Task.Run(()=>Core.Call("preview_workspace",("password",password),("backup",data)));
                var details=Panel();var profiles=preview.GetProperty("profiles").EnumerateArray().Select(x=>x.GetString());
                details.Children.Add(BackupText("Profiles: "+string.Join(", ",profiles)));
                var counts=preview.GetProperty("counts");
                int Count(string key)=>counts.TryGetProperty(key,out var value)?value.GetInt32():0;
                details.Children.Add(BackupText($"Tabs: {Count("tabs")} · Bookmarks: {Count("bookmarks")} · Visits: {Count("history")} · Downloads: {Count("downloads")}"));
                details.Children.Add(BackupText($"Files: {preview.GetProperty("files").GetInt32()} · Missing files: {preview.GetProperty("missing_files").GetInt32()} · Cookies: {preview.GetProperty("cookies").GetInt32()}"));
                var available=preview.GetProperty("sections").EnumerateArray().Select(x=>x.GetString()!).ToHashSet();
                var restoredChoices=BackupChoices(details,available);
                var replace=new CheckBox{Content="Replace empty factory profile",IsChecked=freshInstallation};details.Children.Add(replace);
                if(preview.GetProperty("logins").GetInt32()>0||preview.GetProperty("site_preferences").GetInt32()>0)details.Children.Add(BackupText("Android vault logins and app-specific site preferences cannot be imported into Windows WebView2."));
                details.Children.Add(BackupText("Restored data gets new isolated profile identities. Only replace the default profile if it has no valuable site data. Existing profiles with database data are retained. Database restoration is atomic; unavailable cookies are reported separately."));
                var verify=Dialog("Review restore",Scroll(details));verify.PrimaryButtonText="Restore selected";verify.CloseButtonText="Cancel";
                if(await verify.ShowAsync()!=ContentDialogResult.Primary)return;
                sections=restoredChoices.Where(x=>x.Value.IsChecked==true).Select(x=>x.Key).ToArray();bool replaceEmpty=replace.IsChecked==true;
                status.Text="Restoring workspace…";
                var restored=await Task.Run(()=>Core.Call("restore_workspace",("password",password),("backup",data),("sections",sections),("replace_empty",replaceEmpty),("download_root",Path.Combine(Core.Data,"restored-downloads"))));
                var report=await RestoreCookies(restored.GetProperty("cookies"));
                await SwitchProfile(restored.GetProperty("active_profile").GetInt64());
                status.Text=$"Restored {restored.GetProperty("profiles").GetInt32()} profiles · {report.Restored} cookies restored · {report.Failed} unavailable";
            }
        }finally{progress.Visibility=Visibility.Collapsed;}
    }
    private async Task Backup(){
        if(DirectDownloads.Active||tabs.Any(t=>t.Private)||liveDownloads.Values.Any(d=>d.State==CoreWebView2DownloadState.InProgress))throw new InvalidOperationException("Close private tabs and wait for downloads before transferring a profile.");
        var panel=Panel();panel.Children.Add(new TextBlock{Text="Encrypted backup contains bookmarks, page URLs and settings. It does not contain passwords, cookies, extensions or browsing history.",TextWrapping=TextWrapping.Wrap,MaxWidth=350});
        var pass=new PasswordBox{Header="Password (minimum 8 characters)"};panel.Children.Add(pass);
        var dialog=Dialog("Portable backup",panel);dialog.PrimaryButtonText="Export";dialog.SecondaryButtonText="Import / merge";
        var res=await dialog.ShowAsync();if(res==ContentDialogResult.None)return;
        var password=pass.Password;pass.Password="";if(password.Length<8)throw new InvalidOperationException("Use at least 8 characters.");
        var p=profile;
        if(res==ContentDialogResult.Primary){
            var picker=new FileSavePicker{SuggestedFileName="Mooncell-profile"};picker.FileTypeChoices.Add("Encrypted browser backup",new List<string>{".nbb"});WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file=await picker.PickSaveFileAsync();if(file==null)return;
            var data=await Task.Run(()=>Core.Call("export_backup",("profile",p),("password",password)).GetString()!);
            await File.WriteAllTextAsync(file.Path,data);status.Text="Encrypted backup exported";
        }else{
            var picker=new FileOpenPicker();picker.FileTypeFilter.Add(".nbb");WinRT.Interop.InitializeWithWindow.Initialize(picker,WinRT.Interop.WindowNative.GetWindowHandle(this));
            var file=await picker.PickSingleFileAsync();if(file==null)return;
            if(new FileInfo(file.Path).Length>32*1024*1024)throw new InvalidOperationException("Backup too large.");
            var data=await File.ReadAllTextAsync(file.Path);
            await Task.Run(()=>Core.Call("import_backup",("profile",p),("backup",data),("password",password)));await SwitchProfile(p);status.Text="Backup imported";
        }
    }
    private async Task RemoteBackup(){
        if(DirectDownloads.Active||tabs.Any(t=>t.Private)||liveDownloads.Values.Any(d=>d.State==CoreWebView2DownloadState.InProgress))throw new InvalidOperationException("Close private tabs and wait for downloads before transferring a profile.");
        var panel=Panel();panel.Children.Add(new TextBlock{Text="Use your own HTTPS endpoint. Upload replaces its snapshot; download merges bookmarks, tabs and settings.",TextWrapping=TextWrapping.Wrap,MaxWidth=350});
        var endpoint=new TextBox{Header="HTTPS snapshot endpoint"};var token=new PasswordBox{Header="Worker token"};var pass=new PasswordBox{Header="Backup password"};
        panel.Children.Add(endpoint);panel.Children.Add(token);panel.Children.Add(pass);
        var d=Dialog("Encrypted remote backup",panel);d.PrimaryButtonText="Upload";d.SecondaryButtonText="Download / merge";
        var choice=await d.ShowAsync();if(choice==ContentDialogResult.None)return;
        var secret=token.Password;var password=pass.Password;token.Password="";pass.Password="";
        if(!Uri.TryCreate(endpoint.Text.Trim(),UriKind.Absolute,out var uri)||uri.Scheme!="https"||!string.IsNullOrEmpty(uri.UserInfo)||!string.IsNullOrEmpty(uri.Fragment))throw new InvalidOperationException("Enter a trusted HTTPS endpoint.");
        if(secret.Length<32||secret.Length>=4096||password.Length<8)throw new InvalidOperationException("Enter the Worker token and backup password.");
        var p=profile;
        using var client=new System.Net.Http.HttpClient(new System.Net.Http.HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(45)};
        using var req=new System.Net.Http.HttpRequestMessage(choice==ContentDialogResult.Primary?System.Net.Http.HttpMethod.Put:System.Net.Http.HttpMethod.Get,uri);
        req.Headers.Authorization=new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer",secret);
        if(choice==ContentDialogResult.Primary){
            var snapshot=await Task.Run(()=>Core.Call("export_backup",("profile",p),("password",password)).GetString()!);
            req.Content=new System.Net.Http.StringContent(snapshot,System.Text.Encoding.UTF8,"application/json");
            if(req.Content.Headers.ContentLength>24*1024*1024)throw new InvalidOperationException("Snapshot too large.");
        }
        using var response=await client.SendAsync(req,System.Net.Http.HttpCompletionOption.ResponseHeadersRead);
        response.EnsureSuccessStatusCode();
        if(choice==ContentDialogResult.Primary){status.Text="Remote snapshot uploaded";return;}
        using var stream=await response.Content.ReadAsStreamAsync();using var result=new MemoryStream();
        var buffer=new byte[65536];int n;using var cancellation=new CancellationTokenSource(TimeSpan.FromSeconds(45));
        while((n=await stream.ReadAsync(buffer.AsMemory(),cancellation.Token))>0){if(result.Length+n>24*1024*1024)throw new InvalidOperationException("Remote backup too large.");result.Write(buffer,0,n);}
        var data=System.Text.Encoding.UTF8.GetString(result.ToArray());
        await Task.Run(()=>Core.Call("import_backup",("profile",p),("password",password),("backup",data)));
        await SwitchProfile(p);status.Text="Remote snapshot merged";
    }
    private async Task Permission(Tab t,CoreWebView2PermissionRequestedEventArgs e){
        e.State=CoreWebView2PermissionState.Deny;e.SavesInProfile=false;
        if(active!=t||busy||prompting||closed||appLocked)return;
        var deferral=e.GetDeferral();prompting=true;
        try{var d=Dialog("Website permission",new TextBlock{Text=e.Uri+" requests "+e.PermissionKind+".",TextWrapping=TextWrapping.Wrap,MaxWidth=350});d.PrimaryButtonText="Allow once";d.CloseButtonText="Deny";
            if(await d.ShowAsync()==ContentDialogResult.Primary)e.State=CoreWebView2PermissionState.Allow;
        }catch(Exception ex){status.Text=ex.Message;}
        finally{prompting=false;deferral.Complete();}
    }
    private static void CopyDownloadLink(string link){
        if(string.IsNullOrWhiteSpace(link))return;
        var data=new Windows.ApplicationModel.DataTransfer.DataPackage();
        data.SetText(link);Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
    }
    private static async Task<string> PasteDownloadLink(){
        var view=Windows.ApplicationModel.DataTransfer.Clipboard.GetContent();
        return view.Contains(Windows.ApplicationModel.DataTransfer.StandardDataFormats.Text)?await view.GetTextAsync():"";
    }
    private StackPanel DownloadControls(long owner){
        var box=Panel();var current=Core.Call("settings",("profile",owner));
        var connections=new ComboBox{Header="Maximum connections per managed download",HorizontalAlignment=HorizontalAlignment.Stretch};
        for(int i=1;i<=4;i++)connections.Items.Add(i.ToString());
        connections.SelectedIndex=Math.Clamp(int.Parse(current.GetProperty("download_connections").GetString()!),1,4)-1;
        var cap=new TextBox{Header="Speed limit (KiB/s; 0 = unlimited)",Text=current.GetProperty("download_limit_kib").GetString()??"0"};
        var apply=new Button{Content="Apply to future transfers"};var note=ExtensionText("Capped public transfers use one connection. Original WebView2 website downloads use the engine's own settings.");
        apply.Click+=(_,_)=>{
            try{
                if(!long.TryParse(cap.Text,out var value)||value<0||value>102400)throw new InvalidOperationException("Enter a speed between 0 and 102400 KiB/s.");
                Core.Call("set_setting",("profile",owner),("key","download_connections"),("value",(connections.SelectedIndex+1).ToString()));
                Core.Call("set_setting",("profile",owner),("key","download_limit_kib"),("value",value.ToString()));
                if(owner==profile)settings=Core.Call("settings",("profile",owner));
                note.Text="Saved. Applies to new/resumed managed downloads.";
            }catch(Exception error){note.Text=error.Message;}
        };
        box.Children.Add(connections);box.Children.Add(cap);box.Children.Add(apply);box.Children.Add(note);return box;
    }
    private sealed record DownloadChoice(string Url,string Name,long Size);
    private async Task<DownloadChoice?> DownloadPrompt(long owner,string original,string originalName,long size,string mime,bool browser,bool privateMode){
        var panel=Panel();var dialog=Dialog("Download file",Scroll(panel));
        var link=new TextBox{Header="Direct download link",Text=original,TextWrapping=TextWrapping.Wrap,AcceptsReturn=false,IsReadOnly=privateMode&&browser};
        var name=new TextBox{Header="File name",Text=originalName};var info=ExtensionText("");var note=ExtensionText("");
        var copy=new Button{Content="Copy link"};var paste=new Button{Content="Paste",IsEnabled=!link.IsReadOnly};var check=new Button{Content="Check size"};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};actions.Children.Add(copy);actions.Children.Add(paste);actions.Children.Add(check);
        panel.Children.Add(link);panel.Children.Add(actions);panel.Children.Add(name);panel.Children.Add(new Border{Background=palette.Container,CornerRadius=new CornerRadius(20),Padding=new Thickness(12),Child=info});panel.Children.Add(note);
        if(!privateMode)panel.Children.Add(new Expander{Header="Transfer settings",Content=DownloadControls(owner),HorizontalAlignment=HorizontalAlignment.Stretch});
        bool checking=false,changedName=false,updatingName=false,dismissed=false;long hint=size;string checkedUrl="";DirectDownloads.ProbeResult? result=null;
        void Render(){
            bool same=link.Text==original||link.Text.Trim()==original;var p=checkedUrl==link.Text.Trim()?result:null;hint=p?.Size??(same?size:0);
            info.Text="Size: "+(hint>0?DownloadSize(hint):"Unknown until server responds")+"\nServer: "+DirectDownloads.Host(p?.Url??link.Text)+"\nType: "+(p?.Mime??(same?mime:"Unknown"))+(string.IsNullOrEmpty(p?.Server)?"":"\nServer software: "+p.Server);
            dialog.IsPrimaryButtonEnabled=(browser&&same||DirectDownloads.ValidLink(link.Text))&&!string.IsNullOrWhiteSpace(name.Text);
            copy.IsEnabled=!string.IsNullOrWhiteSpace(link.Text);check.IsEnabled=DirectDownloads.ValidLink(link.Text)&&!checking;
            if(!checking)note.Text=privateMode&&browser?"Private website downloads preserve the original engine request.":browser&&!same?"Edited links start a new public transfer without browser cookies, saved automatically in Downloads.":"";
        }
        name.TextChanged+=(_,_)=>{if(!updatingName)changedName=true;Render();};
        link.TextChanged+=(_,_)=>{result=null;if(!changedName){updatingName=true;name.Text=link.Text.Trim()==original?originalName:DirectDownloads.SuggestedName(link.Text);updatingName=false;}Render();};
        copy.Click+=(_,_)=>{try{CopyDownloadLink(link.Text);note.Text="Copied.";}catch(Exception error){note.Text=error.Message;}};
        paste.Click+=async(_,_)=>{try{var value=await PasteDownloadLink();if(!dismissed)link.Text=value.Trim();}catch(Exception error){if(!dismissed)note.Text=error.Message;}};
        using var cancel=new CancellationTokenSource();
        check.Click+=async(_,_)=>{
            string input=link.Text.Trim();checking=true;Render();note.Text="Checking size without website cookies…";
            try{
                if(Setting("https_only")=="true"&&!input.StartsWith("https://",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("HTTPS-only navigation is enabled.");
                var p=await DirectDownloads.Probe(input,cancel.Token);
                if(!dismissed&&input==link.Text.Trim()){result=p;checkedUrl=input;if(!changedName&&input!=original){updatingName=true;name.Text=p.Name;updatingName=false;}}
            }catch(Exception error){if(!dismissed&&input==link.Text.Trim()){checking=false;Render();note.Text=error.Message;return;}}
            if(!dismissed){checking=false;Render();}
        };
        dialog.PrimaryButtonText="Download";Render();
        try{return await dialog.ShowAsync()==ContentDialogResult.Primary?new DownloadChoice(link.Text.Trim(),DirectDownloads.SafeName(name.Text),hint):null;}
        finally{dismissed=true;cancel.Cancel();}
    }
    private async Task Download(Tab t,long owner,CoreWebView2DownloadStartingEventArgs e){
        e.Handled=true;
        if(active!=t||prompting||closed||appLocked){e.Cancel=true;return;}
        var deferral=e.GetDeferral();prompting=true;
        try{
            var op=e.DownloadOperation;var original=op.Uri;var originalName=Path.GetFileName(e.ResultFilePath);
            long Total()=>Math.Max(op.State==CoreWebView2DownloadState.Completed?op.BytesReceived:0,Convert.ToInt64(op.TotalBytesToReceive));
            var choice=await DownloadPrompt(owner,original,string.IsNullOrWhiteSpace(originalName)?"download.bin":originalName,Total(),op.MimeType,true,t.Private);
            if(choice==null||closed||appLocked){e.Cancel=true;return;}
            if(choice.Url!=original){
                e.Cancel=true;
                if(t.Private)throw new InvalidOperationException("Private website downloads keep their original request.");
                if(Setting("https_only")=="true"&&!choice.Url.StartsWith("https://",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("HTTPS-only navigation is enabled.");
                DirectDownloads.Start(owner,choice.Url,choice.Name,choice.Size);status.Text="Added edited link to queue";return;
            }
            var name=choice.Name;
            var root=Path.Combine(Core.Data,"downloads",t.Private?"private-staging":"profile-"+owner);Directory.CreateDirectory(root);
            var staged=Path.Combine(root,Guid.NewGuid().ToString("N")+"-"+DirectDownloads.SafeName(name));
            e.ResultFilePath=staged;
            long id=t.Private?nextPrivate--:Core.Call("download_add",("profile",owner),("name",name),("path",staged),("total",Total()),("source",original),("mime",op.MimeType)).GetInt64();
            liveDownloads[id]=op;
            if(t.Private)privateDownloads[id]=(name,staged,op);
            bool finalized=false;var lastUpdate=System.Diagnostics.Stopwatch.StartNew();
            async void Update(bool force){
                if(!force&&lastUpdate.ElapsedMilliseconds<750)return;lastUpdate.Restart();
                if(finalized)return;
                if(op.State==CoreWebView2DownloadState.Completed){
                    finalized=true;publishingDownloads.Add(id);
                    try{
                        var published=await Task.Run(()=>DownloadFolder.Publish(staged,name));
                        if(t.Private){if(privateDownloads.ContainsKey(id))privateDownloads[id]=(Path.GetFileName(published),published,op);}
                        else Core.Call("download_metadata",("profile",owner),("id",id),("name",Path.GetFileName(published)),("path",published));
                    }catch(Exception error){
                        if(!t.Private)Core.Call("download_update",("profile",owner),("id",id),("status","Completed"),("received",op.BytesReceived),("total",Total()));
                        liveDownloads.Remove(id);status.Text="File kept in Mooncell; could not move to Downloads: "+error.Message;return;
                    }finally{publishingDownloads.Remove(id);}
                }
                try{if(!t.Private)Core.Call("download_update",("profile",owner),("id",id),("status",op.State==CoreWebView2DownloadState.InProgress?"In progress":op.State.ToString()),("received",op.BytesReceived),("total",Total()));}
                catch(Exception ex){status.Text=ex.Message;}
                if(force){status.Text="Download: "+op.State;if(op.State!=CoreWebView2DownloadState.InProgress&&!op.CanResume){
                    if(!t.Private)liveDownloads.Remove(id);
                    else if(op.State!=CoreWebView2DownloadState.Completed)try{File.Delete(staged);}catch{}
                }}
            }
            op.BytesReceivedChanged+=(_,_)=>Update(false);op.StateChanged+=(_,_)=>Update(true);
            status.Text="Downloading "+name;
        }catch(Exception ex){e.Cancel=true;status.Text=ex.Message;}
        finally{prompting=false;deferral.Complete();}
    }
    private sealed record DownloadRow(long Id,string Name,string Path,string State,long Got,long Total,bool Resume,string Source,string FinalUrl,string Mime,string Server,int Connections,long LimitKiB);
    private static string DownloadSize(long bytes){
        double size=Math.Max(0,bytes);string[] units=["B","KB","MB","GB","TB"];int unit=0;
        while(size>=1024&&unit<units.Length-1){size/=1024;unit++;}
        return size.ToString(unit==0?"0":"0.0")+" "+units[unit];
    }
    private async Task Downloads(){
        long owner=profile;bool privateMode=active?.Private==true;
        var panel=Panel();panel.MaxWidth=680;
        var dialog=Dialog(privateMode?"Private downloads":"Downloads — "+profileButton.Content,Scroll(panel));
        var headline=new TextBlock{FontSize=26,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold};
        var counts=new TextBlock{Opacity=.8};var feedback=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8};
        var summary=new StackPanel{Spacing=6};summary.Children.Add(headline);summary.Children.Add(counts);
        panel.Children.Add(new Border{Background=palette.Container,CornerRadius=new CornerRadius(24),Padding=new Thickness(14),Child=summary});
        var link=new TextBox{Header="Direct file link"};
        var filename=new TextBox{Header="File name (optional)"};
        var add=new Button{Content="Add to queue"};var paste=new Button{Content="Paste"};var copy=new Button{Content="Copy"};var check=new Button{Content="Check size"};
        var linkInfo=ExtensionText("");Expander? taskEditor=null;long hint=0;bool managerClosed=false;using var previewCancellation=new CancellationTokenSource();
        if(!privateMode){
            var newTask=new StackPanel{Spacing=6};newTask.Children.Add(link);newTask.Children.Add(filename);
            var linkButtons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};linkButtons.Children.Add(copy);linkButtons.Children.Add(paste);linkButtons.Children.Add(check);newTask.Children.Add(linkButtons);
            newTask.Children.Add(linkInfo);newTask.Children.Add(add);taskEditor=new Expander{Header="Add / edit direct download",Content=newTask,HorizontalAlignment=HorizontalAlignment.Stretch};panel.Children.Add(taskEditor);
            panel.Children.Add(new Expander{Header="Transfer settings",Content=DownloadControls(owner),HorizontalAlignment=HorizontalAlignment.Stretch});
        }
        var toolbar=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
        var pauseAll=new Button{Content="Pause resumable"};var resumeAll=new Button{Content="Resume all"};
        toolbar.Children.Add(pauseAll);toolbar.Children.Add(resumeAll);panel.Children.Add(toolbar);
        var search=new TextBox{PlaceholderText="Find downloads"};panel.Children.Add(search);
        var filters=new ComboBox{HorizontalAlignment=HorizontalAlignment.Stretch};
        foreach(var f in new[]{"All","Active","Paused","Completed","Failed"})filters.Items.Add(f);filters.SelectedIndex=0;panel.Children.Add(filters);
        var sort=new ComboBox{Header="Sort by",HorizontalAlignment=HorizontalAlignment.Stretch};foreach(var value in new[]{"Newest","Name","Size","Status"})sort.Items.Add(value);sort.SelectedIndex=0;panel.Children.Add(sort);
        panel.Children.Add(feedback);var list=new StackPanel{Spacing=8};panel.Children.Add(list);
        var previous=new Dictionary<long,long>();var smoothed=new Dictionary<long,double>();var tracked=new Dictionary<long,(TextBlock Detail,ProgressBar Bar)>();
        var timestamp=System.Diagnostics.Stopwatch.StartNew();var signature="";
        var rows=new List<DownloadRow>();
        bool ActiveRow(DownloadRow r)=>r.State is "In progress" or "Queued";
        bool Pausable(DownloadRow r)=>r.State=="In progress"&&(liveDownloads.TryGetValue(r.Id,out var native)&&native.State==CoreWebView2DownloadState.InProgress||DirectDownloads.Contains(r.Id)&&r.Resume);
        bool Resumable(DownloadRow r)=>!ActiveRow(r)&&(liveDownloads.TryGetValue(r.Id,out var native)&&native.CanResume||r.Resume&&!DirectDownloads.Contains(r.Id));
        void Resume(DownloadRow r){if(liveDownloads.TryGetValue(r.Id,out var native)&&native.CanResume)native.Resume();else DirectDownloads.Resume(owner,r.Id);}
        void Pause(DownloadRow r){if(liveDownloads.TryGetValue(r.Id,out var native))native.Pause();else DirectDownloads.Stop(r.Id,false);}
        void Cancel(DownloadRow r){if(liveDownloads.TryGetValue(r.Id,out var native))native.Cancel();else DirectDownloads.Stop(r.Id,true);}
        void DeleteCompleted(DownloadRow selected){
            var current=Read().FirstOrDefault(r=>r.Id==selected.Id);
            if(current==null||current.State!="Completed"||current.Path!=selected.Path||publishingDownloads.Contains(selected.Id)||DirectDownloads.Contains(selected.Id))
                throw new InvalidOperationException("Download changed or is still active. Try again.");
            if(privateMode){
                DownloadFolder.DeleteCompletedFile(current.Path);
                privateDownloads.Remove(current.Id);
            }else{
                Core.Call("download_delete_file",("profile",owner),("id",current.Id),("path",current.Path));
            }
            liveDownloads.Remove(current.Id);
        }
        void Safe(Action action){try{action();feedback.Text="";}catch(Exception error){feedback.Text=error.Message;}}
        List<DownloadRow> Read(){
            if(privateMode)return privateDownloads.Select(kv=>new DownloadRow(kv.Key,kv.Value.Name,kv.Value.Path,publishingDownloads.Contains(kv.Key)||kv.Value.Operation.State==CoreWebView2DownloadState.InProgress?"In progress":kv.Value.Operation.State.ToString(),kv.Value.Operation.BytesReceived,Math.Max(kv.Value.Operation.State==CoreWebView2DownloadState.Completed?kv.Value.Operation.BytesReceived:0,Convert.ToInt64(kv.Value.Operation.TotalBytesToReceive)),kv.Value.Operation.CanResume,kv.Value.Operation.Uri,"",kv.Value.Operation.MimeType,"",0,0)).ToList();
            return Core.Call("downloads",("profile",owner)).EnumerateArray().Select(r=>{
                long id=r.GetProperty("id").GetInt64();string state=r.GetProperty("status").GetString()!;
                long got=r.GetProperty("received").GetInt64(),total=r.GetProperty("total").GetInt64();bool resumable=r.GetProperty("can_resume").GetBoolean();
                if(liveDownloads.TryGetValue(id,out var op)){state=publishingDownloads.Contains(id)||op.State==CoreWebView2DownloadState.InProgress?"In progress":op.State.ToString();got=op.BytesReceived;total=Math.Max(op.State==CoreWebView2DownloadState.Completed?op.BytesReceived:0,Convert.ToInt64(op.TotalBytesToReceive));resumable=op.CanResume;}
                return new DownloadRow(id,r.GetProperty("name").GetString()!,r.GetProperty("path").GetString()!,state,got,total,resumable,r.GetProperty("source").GetString()??"",r.GetProperty("final_url").GetString()??"",r.GetProperty("mime").GetString()??"",r.GetProperty("server").GetString()??"",r.GetProperty("connections").GetInt32(),r.GetProperty("limit_kib").GetInt64());
            }).ToList();
        }
        void Refresh(){
            rows=Read();
            var elapsed=Math.Max(.01,timestamp.Elapsed.TotalSeconds);timestamp.Restart();long aggregate=0;
            var rates=new Dictionary<long,long>();
            foreach(var r in rows){double instant=r.State=="In progress"&&previous.TryGetValue(r.Id,out var old)?Math.Max(0,r.Got-old)/elapsed:0;
                var speed=r.State=="In progress"?(long)(smoothed.GetValueOrDefault(r.Id)+(instant-smoothed.GetValueOrDefault(r.Id))*(1-Math.Exp(-elapsed/3.2))):0L;smoothed[r.Id]=speed;rates[r.Id]=speed;aggregate+=speed;previous[r.Id]=r.Got;}
            foreach(var id in previous.Keys.Where(id=>!rows.Any(r=>r.Id==id)).ToArray()){previous.Remove(id);smoothed.Remove(id);}
            headline.Text=DownloadSize(aggregate)+"/s";counts.Text=$"{rows.Count(r=>r.State=="In progress")} active · {rows.Count(r=>r.State=="Queued")} queued · {rows.Count(r=>r.State=="Completed")} completed";
            pauseAll.IsEnabled=rows.Any(Pausable);resumeAll.IsEnabled=rows.Any(Resumable);
            string category=filters.SelectedItem?.ToString()??"All";
            var shown=rows.Where(r=>(r.Name.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||r.Source.Contains(search.Text,StringComparison.OrdinalIgnoreCase)||r.FinalUrl.Contains(search.Text,StringComparison.OrdinalIgnoreCase))&&(category switch{
                "Active"=>ActiveRow(r),"Paused"=>r.State is "Paused" or "Interrupted","Completed"=>r.State.StartsWith("Completed",StringComparison.Ordinal),
                "Failed"=>r.State is "Failed" or "Cancelled",_=>true})).ToList();
            shown=sort.SelectedIndex switch{1=>shown.OrderBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToList(),2=>shown.OrderByDescending(r=>r.Total).ToList(),3=>shown.OrderBy(r=>r.State).ToList(),_=>shown.OrderByDescending(r=>privateMode?-r.Id:r.Id).ToList()};
            var next=string.Join("|",shown.Select(r=>$"{r.Id}:{r.State}:{r.Name}:{r.Path}:{r.Resume}:{r.Source}:{r.FinalUrl}:{r.Total}:{r.Mime}:{r.Server}:{r.Connections}:{r.LimitKiB}:{Pausable(r)}:{Resumable(r)}"));
            if(next!=signature||list.Children.Count==0){
                signature=next;list.Children.Clear();tracked.Clear();
                if(shown.Count==0)list.Children.Add(new TextBlock{Text="No matching downloads"});
                foreach(var r in shown){
                    var content=new StackPanel{Spacing=6};
                    content.Children.Add(new TextBlock{Text=r.Name,FontSize=16,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});
                    var detail=new TextBlock{TextWrapping=TextWrapping.Wrap,Opacity=.8};content.Children.Add(detail);
                    var bar=new ProgressBar{Maximum=100,Height=5};content.Children.Add(bar);tracked[r.Id]=(detail,bar);
                    var buttons=new StackPanel{Orientation=Orientation.Horizontal,Spacing=6};
                    void ButtonFor(string label,Action action){
                        var b=new Button{Content=label};b.Click+=(_,_)=>{Safe(action);Safe(Refresh);};buttons.Children.Add(b);
                    }
                    if(Pausable(r))ButtonFor("Pause",()=>Pause(r));
                    if(ActiveRow(r))ButtonFor("Cancel",()=>Cancel(r));
                    if(Resumable(r))ButtonFor("Resume",()=>Resume(r));
                    if(r.State=="Completed"&&File.Exists(r.Path)){
                        ButtonFor("Open",()=>System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(r.Path){UseShellExecute=true}));
                        ButtonFor("Folder",()=>{var start=new System.Diagnostics.ProcessStartInfo("explorer.exe"){UseShellExecute=false};start.ArgumentList.Add("/select,"+r.Path);System.Diagnostics.Process.Start(start);});
                    }
                    if(r.State=="Completed"&&!publishingDownloads.Contains(r.Id)){
                        var confirmation=new StackPanel{Spacing=6,Visibility=Visibility.Collapsed};
                        var delete=new Button{Content="Delete"};delete.Click+=(_,_)=>confirmation.Visibility=Visibility.Visible;buttons.Children.Add(delete);
                        confirmation.Children.Add(ExtensionText("Permanently delete "+r.Name+" from this device and remove its record? This cannot be undone.\n"+r.Path));
                        var controls=new StackPanel{Orientation=Orientation.Horizontal,Spacing=8};
                        var yes=new Button{Content="Delete permanently"};var no=new Button{Content="Cancel"};
                        no.Click+=(_,_)=>confirmation.Visibility=Visibility.Collapsed;
                        yes.Click+=(_,_)=>Safe(()=>{DeleteCompleted(r);Refresh();});
                        controls.Children.Add(yes);controls.Children.Add(no);confirmation.Children.Add(controls);
                        content.Children.Add(buttons);content.Children.Add(confirmation);
                    }else content.Children.Add(buttons);
                    if(!privateMode&&!ActiveRow(r)){
                        var removeRecord=new Button{Content=r.State=="Completed"?"Remove record only":"Remove record"};removeRecord.Click+=(_,_)=>Safe(()=>{
                            if(DirectDownloads.Contains(r.Id)||publishingDownloads.Contains(r.Id))return;
                            liveDownloads.Remove(r.Id);DirectDownloads.Remove(owner,r.Id);Refresh();
                        });content.Children.Add(removeRecord);
                    }
                    var details=new StackPanel{Spacing=5};var host=DirectDownloads.Host(string.IsNullOrEmpty(r.FinalUrl)?r.Source:r.FinalUrl);
                    details.Children.Add(ExtensionText("Location: "+r.Path+"\nServer: "+host+"\nSize: "+(r.Total>0?DownloadSize(r.Total):"Unknown")+"\nType: "+(string.IsNullOrWhiteSpace(r.Mime)?"Unknown":r.Mime)));
                    if(!string.IsNullOrWhiteSpace(r.Server))details.Children.Add(ExtensionText("Server software: "+r.Server));
                    if(!string.IsNullOrWhiteSpace(r.Source)){
                        details.Children.Add(new TextBox{Header="Direct link",Text=r.Source,IsReadOnly=true,TextWrapping=TextWrapping.Wrap});
                        var copySource=new Button{Content="Copy link"};copySource.Click+=(_,_)=>Safe(()=>CopyDownloadLink(r.Source));details.Children.Add(copySource);
                    }else details.Children.Add(ExtensionText("Link not recorded for this older download."));
                    if(!string.IsNullOrWhiteSpace(r.FinalUrl)&&r.FinalUrl!=r.Source){
                        details.Children.Add(new TextBox{Header="Final redirected link",Text=r.FinalUrl,IsReadOnly=true,TextWrapping=TextWrapping.Wrap});
                        var copyFinal=new Button{Content="Copy final link"};copyFinal.Click+=(_,_)=>Safe(()=>CopyDownloadLink(r.FinalUrl));details.Children.Add(copyFinal);
                    }
                    if(r.Connections>0)details.Children.Add(ExtensionText("Connection limit: "+r.Connections+" · Speed limit: "+(r.LimitKiB==0?"Unlimited":r.LimitKiB+" KiB/s")));
                    if(!privateMode){
                        var edit=new Button{Content="Edit / retry as new download"};edit.Click+=(_,_)=>{if(taskEditor!=null)taskEditor.IsExpanded=true;link.Text=r.Source;filename.Text=r.Name;hint=r.Total;link.Focus(FocusState.Programmatic);linkInfo.Text="Edit the link above, then Add to queue. The original record and any partial data are kept.";};details.Children.Add(edit);
                    }
                    content.Children.Add(new Expander{Header="Details · "+host,Content=details,HorizontalAlignment=HorizontalAlignment.Stretch});
                    list.Children.Add(new Border{Background=palette.Container,CornerRadius=new CornerRadius(20),Padding=new Thickness(12),Child=content});
                }
            }
            foreach(var r in shown){
                if(!tracked.TryGetValue(r.Id,out var controls))continue;
                var rate=rates[r.Id];double progress=r.Total>0?Math.Clamp(100d*r.Got/r.Total,0,100):0;
                string eta=rate>0&&r.Total>r.Got?$" · {(r.Total-r.Got)/rate/60}m {(r.Total-r.Got)/rate%60}s left":"";
                controls.Detail.Text=r.State+" · "+DownloadSize(r.Got)+(r.Total>0?" / "+DownloadSize(r.Total)+$" · {progress:F0}%":"")+(r.State=="In progress"?" · "+DownloadSize(rate)+"/s"+eta:"");
                controls.Bar.Visibility=r.Total>0||r.State=="In progress"?Visibility.Visible:Visibility.Collapsed;
                controls.Bar.IsIndeterminate=r.Total<=0&&r.State=="In progress";controls.Bar.Value=progress;
            }
        }
        link.TextChanged+=(_,_)=>{hint=0;linkInfo.Text="Server: "+DirectDownloads.Host(link.Text)+" · Size unknown";};
        copy.Click+=(_,_)=>Safe(()=>CopyDownloadLink(link.Text));
        paste.Click+=async(_,_)=>{try{var value=await PasteDownloadLink();if(!managerClosed)link.Text=value.Trim();}catch(Exception error){if(!managerClosed)feedback.Text=error.Message;}};
        check.Click+=async(_,_)=>{
            string source=link.Text.Trim();check.IsEnabled=false;linkInfo.Text="Checking size without cookies…";
            try{
                if(Setting("https_only")=="true"&&!source.StartsWith("https://",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("HTTPS-only navigation is enabled.");
                var response=await DirectDownloads.Probe(source,previewCancellation.Token);if(!managerClosed&&link.Text.Trim()==source){hint=response.Size;linkInfo.Text="Server: "+DirectDownloads.Host(response.Url)+" · Size: "+(hint>0?DownloadSize(hint):"Unknown")+" · "+response.Mime;if(string.IsNullOrWhiteSpace(filename.Text))filename.Text=response.Name;}
            }catch(Exception error){if(!managerClosed&&link.Text.Trim()==source)linkInfo.Text=error.Message;}
            finally{if(!managerClosed)check.IsEnabled=true;}
        };
        add.Click+=(_,_)=>{Safe(()=>{if(Setting("https_only")=="true"&&!link.Text.Trim().StartsWith("https://",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("HTTPS-only navigation is enabled.");DirectDownloads.Start(owner,link.Text,filename.Text,hint);link.Text="";filename.Text="";linkInfo.Text="Added to queue.";});Safe(Refresh);};
        pauseAll.Click+=(_,_)=>{Safe(()=>{foreach(var r in rows.Where(Pausable))Pause(r);});Safe(Refresh);};
        resumeAll.Click+=(_,_)=>{Safe(()=>{foreach(var r in rows.Where(Resumable))Resume(r);});Safe(Refresh);};
        search.TextChanged+=(_,_)=>Safe(Refresh);filters.SelectionChanged+=(_,_)=>Safe(Refresh);sort.SelectionChanged+=(_,_)=>Safe(Refresh);
        var timer=new Microsoft.UI.Xaml.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(900)};
        timer.Tick+=(_,_)=>{try{Refresh();}catch(Exception error){feedback.Text=error.Message;}};
        Safe(Refresh);timer.Start();try{await dialog.ShowAsync();}finally{managerClosed=true;previewCancellation.Cancel();timer.Stop();}
    }
}
