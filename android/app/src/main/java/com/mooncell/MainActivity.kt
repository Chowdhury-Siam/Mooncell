package com.mooncell

import android.os.Bundle
import android.content.Intent
import android.net.Uri
import android.content.pm.PackageManager
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.isSystemInDarkTheme
import androidx.compose.ui.text.input.PasswordVisualTransformation
import androidx.compose.ui.text.input.TextFieldValue
import androidx.compose.ui.text.TextRange
import java.io.File
import kotlin.concurrent.thread
import android.widget.Toast
import androidx.activity.ComponentActivity
import androidx.activity.enableEdgeToEdge
import androidx.core.view.WindowCompat
import androidx.core.view.doOnPreDraw
import androidx.compose.ui.input.pointer.pointerInput
import androidx.activity.compose.setContent
import androidx.activity.compose.BackHandler
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.animateContentSize
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.Spring
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.foundation.ScrollState
import androidx.compose.ui.layout.LayoutCoordinates
import androidx.compose.ui.layout.onGloballyPositioned
import androidx.compose.ui.layout.boundsInWindow
import androidx.compose.ui.layout.positionInWindow
import androidx.compose.foundation.Image
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.ui.focus.onFocusChanged
import androidx.compose.ui.focus.FocusRequester
import androidx.compose.ui.focus.focusRequester
import androidx.compose.foundation.selection.selectable
import androidx.compose.foundation.selection.selectableGroup
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.semantics.contentDescription
import androidx.compose.ui.semantics.semantics
import androidx.compose.ui.platform.LocalDensity
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.platform.LocalFocusManager
import androidx.compose.ui.platform.LocalSoftwareKeyboardController
import androidx.compose.ui.draw.clip
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.ui.draw.blur
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.rememberLazyListState
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.lazy.grid.GridCells
import androidx.compose.foundation.lazy.grid.LazyVerticalGrid
import androidx.compose.foundation.lazy.grid.items
import androidx.compose.foundation.lazy.grid.rememberLazyGridState
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.gestures.detectHorizontalDragGestures
import androidx.compose.ui.layout.onSizeChanged
import androidx.compose.foundation.gestures.scrollBy
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.unit.IntOffset
import androidx.compose.ui.unit.IntSize
import androidx.compose.ui.draw.clipToBounds
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.zIndex
import androidx.compose.ui.platform.LocalHapticFeedback
import androidx.compose.ui.hapticfeedback.HapticFeedbackType
import androidx.compose.ui.semantics.clearAndSetSemantics
import androidx.compose.ui.semantics.CustomAccessibilityAction
import androidx.compose.ui.semantics.customActions
import kotlin.math.roundToInt
import kotlinx.coroutines.delay
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext
import kotlinx.coroutines.launch
import org.json.JSONArray
import androidx.compose.ui.graphics.asImageBitmap
import androidx.compose.ui.layout.ContentScale
import androidx.compose.ui.text.style.TextOverflow
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Modifier
import androidx.compose.ui.Alignment
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import androidx.compose.ui.viewinterop.AndroidView
import android.webkit.*
import android.widget.FrameLayout
import android.view.ViewGroup
import androidx.webkit.ProfileStore
import androidx.webkit.WebViewCompat
import androidx.webkit.WebViewFeature
import java.util.UUID
import org.json.JSONObject

private class Tab(val id: Long, initialUrl: String, initialTitle: String, val privateMode:Boolean=false, initialGroup:String="", initialPinned:Boolean=false) {
    var url by mutableStateOf(initialUrl)
    var title by mutableStateOf(initialTitle)
    var session by mutableStateOf<WebView?>(null)
    var owner=1L
    var settings=JSONObject()
    @Volatile var sourceUrl=initialUrl
    val blockedRequests=java.util.concurrent.atomic.AtomicLong()
    var back by mutableStateOf(false)
    var group by mutableStateOf(initialGroup)
    var pinned by mutableStateOf(initialPinned)
    var security by mutableStateOf("")
    var lastActive=0L
    var snapshot:Bundle?=null
    var pendingUrl by mutableStateOf<String?>(null)
    var hasPaint by mutableStateOf(false)
    var cacheJob:Runnable?=null
    var loading by mutableStateOf(false)
}
private data class Profile(val id: Long, val name: String)

class MainActivity : ComponentActivity() {
    private val parked=mutableStateMapOf<Long,List<Tab>>()
    private val privateNames=mutableMapOf<Long,String>()
    private var checkedProvider=false
    private var providerError by mutableStateOf("")
    private fun engineName(id:Long)=getSharedPreferences("webview_profiles",MODE_PRIVATE).getString("name-$id",null)?:"mooncell-profile-$id"
    private fun rotateEngineProfile(id:Long){
        getSharedPreferences("webview_profiles",MODE_PRIVATE).edit().putString("name-$id","mooncell-profile-$id-"+UUID.randomUUID()).commit()
    }
    private fun allLive()=tabs.toList()+parked.values.flatten()
    private val tabs = mutableStateListOf<Tab>()
    private val profiles = mutableStateListOf<Profile>()
    private var profile by mutableLongStateOf(1L)
    private var customization by mutableStateOf(JSONObject())
    private var chromeOptions by mutableStateOf(JSONObject())
    private var toolbarHidden by mutableStateOf(false)
    private fun applyCustomization(data:JSONObject){customization=data;chromeOptions=data.getJSONObject("effective");toolbarHidden=false}
    private fun reloadCustomization(){applyCustomization(NativeCore.call("customization_get","profile" to profile) as JSONObject)}
    private fun toolbarPosition()=chromeOptions.ui("toolbar_position","legacy").let{if(it=="legacy")settings.optString("toolbar","bottom") else it}
    private fun toolbarAction(action:String){safe{
        when(action){
            "home"->navigate("about:blank");"back"->selected?.session?.takeIf{it.canGoBack()}?.goBack()
            "forward"->selected?.session?.takeIf{it.canGoForward()}?.goForward();"reload"->refreshSelectedPage()
            "bookmarks","history","downloads"->if(selected?.privateMode!=true||action=="downloads")openRecords(action)
            "profiles"->{refreshProfiles();panel="profiles"}
            "tabs"->{panel="";showOverview()};"menu"->panel="menu"
            "next_tab"->swipeTab(1);"previous_tab"->swipeTab(-1)
        }
    }}

    private var selected by mutableStateOf<Tab?>(null)
    private var address by mutableStateOf("")
    private var panel by mutableStateOf("")
    private var entry by mutableStateOf("")
    private var overview by mutableStateOf(false)
    private var overviewKind by mutableIntStateOf(0)
    private var globalTabRows by mutableStateOf<List<JSONObject>>(emptyList())
    private var appLockEnabled by mutableStateOf(false)
    private var appLocked by mutableStateOf(true)
    private var workspaceInitialized=false
    private var lockGeneration=0L
    private var lockError by mutableStateOf("")
    private val liveByKey by derivedStateOf{allLive().associateBy{it.owner to it.id}}
    private val retainedViews by derivedStateOf{allLive().mapNotNull{it.session}.distinct()}
    private var shortcuts by mutableStateOf<List<JSONObject>>(emptyList())
    private var shortcutTitle by mutableStateOf("")
    private var shortcutUrl by mutableStateOf("")
    private var settingsContext by mutableStateOf(false)
    private val profileName:String get()=profiles.firstOrNull{it.id==profile}?.name?:"Personal"
    private fun reloadShortcuts(){shortcuts=NativeCore.list("shortcuts","profile" to profile)}
    private fun refreshGlobalTabs(){
        val old=globalTabRows.associateBy{it.getLong("id")}
        globalTabRows=NativeCore.list("all_tabs").map{row->
            old[row.getLong("id")]?.takeIf{it.toString()==row.toString()}?:row
        }
    }
    private fun openSettings(){settingsContext=true;panel="settings"}
    private fun dismissPanel(){
        if(backupBusy)return
        clearWorkspacePreview();entry="";backupPassword="";remoteToken="";shortcutTitle="";shortcutUrl=""
        if(panel=="pageTools"){panel="menu";return}
        if(settingsContext&&panel!="settings"){
            panel=when(panel){"filters","subscriptions","appLock"->"settingsPrivacy";"logins"->"settingsPasswords";"homepage"->"settingsAppearance";"history","bookmarks","shortcuts"->"settingsData";"remote","backup","workspaceBackup"->"settingsBackup";"downloads"->"settingsDownloads";"settingsUpdates"->"settings";else->"settings"}
        }else{panel="";settingsContext=false}
    }
    private fun openShortcuts(){reloadShortcuts();shortcutTitle="";shortcutUrl="";panel="shortcuts"}
    private fun bookmarkCurrent(){safe{
        val tab=selected?:return@safe
        if(!tab.privateMode&&tab.url!="about:blank"){NativeCore.call("bookmark","profile" to profile,"url" to tab.url,"title" to tab.title.ifBlank{tab.url});panel="";notifyUser("Bookmark saved")}
    }}
    private var overviewRows by mutableStateOf<List<JSONObject>>(emptyList())
    private var overviewQuery by mutableStateOf("")
    private var overviewFilter by mutableLongStateOf(0L)
    private val previewRevisions=mutableStateMapOf<Pair<Long,Long>,Int>()
    private var pendingTabUrl:String?=null
    private fun previewFile(p:Long,id:Long)=ProfilePreview.file(this,p,id)
    private fun dispose(t:Tab,remember:Boolean=false){
        val w=t.session?:return
        if(remember&&!t.privateMode)runCatching{t.snapshot=Bundle().also{w.saveState(it)}}
        t.session=null
        (w.parent as? ViewGroup)?.removeView(w)
        w.stopLoading();w.destroy();t.hasPaint=false
    }
    private var lastPreviewKey=""
    private var lastPreviewTime=0L
    private fun capturePreview(){
        val t=selected?:return
        val w=t.session?:return
        if(t.privateMode||t.url=="about:blank"||!t.hasPaint||t.pendingUrl!=null||!w.isAttachedToWindow||w.width<=0||w.height<=0)return
        val captureKey="${t.owner}:${t.id}:${t.url}"
        val now=android.os.SystemClock.elapsedRealtime()
        if(captureKey==lastPreviewKey&&now-lastPreviewTime<1400)return
        lastPreviewKey=captureKey;lastPreviewTime=now
        runCatching{
            val ratio=minOf(1f,360f/w.width,640f/w.height)
            val width=maxOf(1,(w.width*ratio).toInt());val height=maxOf(1,(w.height*ratio).toInt())
            val bmp=Bitmap.createBitmap(width,height,Bitmap.Config.ARGB_8888)
            try{val canvas=android.graphics.Canvas(bmp);canvas.scale(width.toFloat()/w.width,height.toFloat()/w.height);w.draw(canvas)}catch(e:Exception){bmp.recycle();throw e}
            ProfilePreview.schedule(this,t.owner,t.id,t.url,bmp){runOnUiThread{if(!isDestroyed){val key=t.owner to t.id;previewRevisions[key]=(previewRevisions[key]?:0)+1}}}
        }
    }
    private fun refreshOverview(){
        refreshGlobalTabs();val regular=globalTabRows
        overviewRows=regular+tabs.filter{it.privateMode}.map{
            JSONObject().put("id",it.id).put("profile",profile).put("profile_name",profiles.firstOrNull{p->p.id==profile}?.name?:"Profile").put("url",it.url).put("title",it.title).put("private",true)
        }
    }
    private fun showOverview(){capturePreview();refreshProfiles();refreshOverview();overviewQuery="";overviewFilter=0;overviewKind=0;overview=true}
    private fun requestNewTab(url:String?=null){
        refreshProfiles()
        if(profiles.size>1){pendingTabUrl=url;panel="chooseProfile"}
        else createTabFor(profile,url)
    }
    private fun createTabFor(id:Long,url:String?){
        if(id!=profile&&!canSwitchProfile())return
        val initial=url?:(NativeCore.call("settings","profile" to id) as JSONObject).optString("homepage").ifBlank{"about:blank"}
        if(id==profile){newTab(false,initial);overview=false}
        else {
            val tabId=(NativeCore.call("new_tab","profile" to id,"url" to initial) as Number).toLong()
            switchProfile(id,tabId)
        }
    }
    private fun selectOverview(row:JSONObject){
        val p=row.getLong("profile");val id=row.getLong("id")
        if(p==profile){tabs.firstOrNull{it.id==id}?.let{select(it);overview=false}}
        else switchProfile(p,id)
    }
    private fun closeOverview(row:JSONObject){
        val p=row.getLong("profile");val id=row.getLong("id")
        if(p==profile)tabs.firstOrNull{it.id==id}?.let{closeTab(it)}
        else {parked[p]?.firstOrNull{it.id==id}?.let{dispose(it)};parked[p]=parked[p].orEmpty().filterNot{it.id==id};NativeCore.call("close_tab","profile" to p,"id" to id);ProfilePreview.remove(this,p,id)}
        refreshOverview();overview=true
    }
    private val configuredBlockers=mutableSetOf<Long>()
    private fun updateBlocker(owner:Long=profile){
        configuredBlockers.add(owner)
        val prefs=if(owner==profile)settings else NativeCore.call("settings","profile" to owner) as JSONObject
        val configured=prefs.optString("ad_block")=="true"
        val rules=if(configured)NativeCore.call("filter_get","profile" to owner) as JSONObject else JSONObject()
        val advanced=if(configured&&prefs.optString("advanced_block")=="true")NativeCore.call("filter_bundle","profile" to owner) as String else null
        WebBlocking.configure(owner,configured,rules,advanced,prefs.optString("filter_exceptions"))
    }
    private var subscriptionUrl by mutableStateOf("")
    private var subscriptionBusy by mutableStateOf(false)
    private var builtinRows by mutableStateOf<List<JSONObject>>(emptyList())
    private var subscriptionRows by mutableStateOf<List<JSONObject>>(emptyList())
    private var subscriptionCheck=0L
    private fun subscriptions(){subscriptionRows=NativeCore.list("filter_subscriptions","profile" to profile);builtinRows=NativeCore.list("builtin_filter_status","profile" to profile);panel="subscriptions"}
    private fun updateSubscriptions(address:String?=null,manual:Boolean=false){
        if(subscriptionBusy||switching||appLocked||allLive().any{it.privateMode})return
        val now=System.currentTimeMillis()/1000
        if(!manual&&(!foreground||settings.optString("ad_block")!="true"||now-subscriptionCheck<900))return
        subscriptionCheck=now
        val p=profile
        val custom=if(address!=null)listOf(address.trim())else NativeCore.list("filter_subscriptions","profile" to p).filter{manual||now-it.optLong("updated")>=86400}.map{it.getString("url")}
        val builtin=if(address==null&&settings.optString("builtin_filters")=="true"&&settings.optString("advanced_block")=="true")NativeCore.list("builtin_filter_status","profile" to p).filter{manual||now-it.optLong("updated")>=86400}.map{it.getString("url")}else emptyList()
        val rows=(builtin+custom).distinct()
        if(rows.isEmpty())return
        subscriptionBusy=true
        thread{
            var count=0;var error:String?=null
            for(url in rows){try{val body=FilterSubscriptions.download(url);NativeCore.call(if(url in builtin)"builtin_filter_set" else "filter_subscription_set","profile" to p,"url" to url,"body" to body);count++}catch(e:Exception){error=e.message}}
            runOnUiThread{
                subscriptionBusy=false
                if(count>0){configuredBlockers.clear();safe{(parked.keys+profile).forEach{updateBlocker(it)}}}
                if(profile==p){safe{if(panel=="subscriptions")subscriptions()};if(manual)notifyUser(error?:("Updated "+count+" filter list(s)"))}
            }
        }
    }
    private var records by mutableStateOf<List<JSONObject>>(emptyList())
    private var settings by mutableStateOf(JSONObject())
    private var nextPrivate=-1L
    private lateinit var loginVault:LoginVault
    private var clock=0L
    private var switching by mutableStateOf(false)
    private data class BrowserPrompt(val title:String,val message:String,val positive:String,val negative:String,val accept:()->Unit,val deny:()->Unit)
    private var browserPrompt by mutableStateOf<BrowserPrompt?>(null)
    private data class DownloadPrompt(val url:String,val name:String,val size:Long,val mime:String,val authenticated:Boolean,val accept:(String,String?,Long)->Unit)
    private var downloadPrompt by mutableStateOf<DownloadPrompt?>(null)
    private fun copyDownloadLink(value:String){
        if(value.isBlank())return
        val clip=android.content.ClipData.newPlainText("Download link",value)
        clip.description.extras=android.os.PersistableBundle().apply{putBoolean("android.content.extra.IS_SENSITIVE",true)}
        getSystemService(android.content.ClipboardManager::class.java).setPrimaryClip(clip)
        notifyUser("Link copied")
    }
    private fun pastedLink():String=getSystemService(android.content.ClipboardManager::class.java).primaryClip?.getItemAt(0)?.coerceToText(this)?.toString().orEmpty()
    private fun manualDownloadPrompt(owner:Long,privateMode:Boolean,url:String="",name:String="",total:Long=0){
        if(browserPrompt!=null||downloadPrompt!=null||backupBusy)return
        downloadPrompt=DownloadPrompt(url,name,total,"",false){chosen,filename,hint->
            if(profile==owner&&(selected?.privateMode==true)==privateMode)safe{
                require(settings.optString("https_only")!="true"||chosen.startsWith("https://")){"HTTPS-only navigation is enabled"}
                Downloads.startUrl(this,owner,privateMode,chosen,null,null,null,{null},filename,hint){}
            }
        }
    }
    private fun showBrowserPrompt(title:String,message:String,positive:String,negative:String="Cancel",deny:()->Unit={},accept:()->Unit){
        if(browserPrompt!=null||downloadPrompt!=null||backupBusy){deny();return}
        browserPrompt=BrowserPrompt(title,message,positive,negative,accept,deny)
    }
    private var backupPassword by mutableStateOf("")
    private var backupBusy by mutableStateOf(false)
    private val backupSections=linkedMapOf("tabs" to "Tabs, groups & sessions","bookmarks" to "Bookmarks", "history" to "Browsing history","shortcuts" to "Start page shortcuts","settings" to "Profile settings & appearance","filters" to "Blocking rules & subscriptions","downloads" to "Download history","files" to "Downloaded files (up to 12 MiB)","logins" to "Mooncell saved logins","site_preferences" to "Remembered site preferences")
    private val backupChoices=mutableStateMapOf<String,Boolean>().apply{backupSections.keys.forEach{put(it,it!="files")}}
    private var workspacePreview by mutableStateOf<JSONObject?>(null)
    private var workspaceFile:String?=null
    private var replaceEmpty by mutableStateOf(false)
    private fun clearWorkspacePreview(){workspacePreview=null;workspaceFile=null}
    private fun workspaceSections()=JSONArray(backupChoices.filterValues{it}.keys.toList())
    private fun backupReady()= !backupBusy&&browserPrompt==null&&downloadPrompt==null&&pendingPermission==null&&pendingFile==null&&!Downloads.active()&&!subscriptionBusy&&tabs.none{it.privateMode}&&backupPassword.length>=8
    private val workspaceExport=registerForActivityResult(ActivityResultContracts.CreateDocument("application/octet-stream")){uri->
        if(uri!=null&&backupReady()){
            val password=backupPassword;backupPassword="";val sections=workspaceSections();backupBusy=true
            thread { val result=runCatching{
                val logins=JSONArray();val sitePreferences=JSONArray()
                val selectedKeys=(0 until sections.length()).map{sections.getString(it)}
                for(p in NativeCore.list("profiles")){
                    val id=p.getLong("id")
                    if("logins" in selectedKeys)logins.put(JSONArray().put(id).put(LoginVault(this,id).exportPortable()))
                    if("site_preferences" in selectedKeys)sitePreferences.put(JSONArray().put(id).put(AutoplayChoices.exportPortable(this,id)))
                }
                val contentFiles=JSONArray()
                if("files" in selectedKeys){
                    var used=0
                    for(row in NativeCore.list("download_content_records")){
                        val path=row.getString("path");val id=row.getLong("id")
                        val input=runCatching{DownloadDestination.input(this,path)}.getOrNull()?:continue
                        val bytes=input.use{stream->
                            val out=java.io.ByteArrayOutputStream();val buffer=ByteArray(65536)
                            while(true){val n=stream.read(buffer);if(n<0)break;require(used+out.size()+n<=12*1024*1024){"Downloaded files exceed the 12 MiB backup limit"};out.write(buffer,0,n)}
                            out.toByteArray()
                        }
                        used+=bytes.size;contentFiles.put(JSONArray().put(id).put(android.util.Base64.encodeToString(bytes,android.util.Base64.NO_WRAP)))
                    }
                }
                val data=NativeCore.call("export_workspace","password" to password,"sections" to sections,"logins" to logins,"site_preferences" to sitePreferences,"download_content_files" to contentFiles) as String
                contentResolver.openOutputStream(uri,"wt")?.use{it.write(data.toByteArray(Charsets.UTF_8))}?:error("Cannot open backup file")
            };runOnUiThread{backupBusy=false;notifyUser(result.exceptionOrNull()?.message?:"Encrypted workspace exported")}}
        }
    }
    private val workspaceImport=registerForActivityResult(ActivityResultContracts.OpenDocument()){uri->
        if(uri!=null&&backupReady()){
            val password=backupPassword;backupBusy=true;clearWorkspacePreview()
            thread{val result=runCatching{
                val data=contentResolver.openInputStream(uri)?.use{input->
                    val out=java.io.ByteArrayOutputStream();val buf=ByteArray(65536)
                    while(true){val n=input.read(buf);if(n<0)break;require(out.size()+n<=64*1024*1024){"Backup exceeds size limit"};out.write(buf,0,n)}
                    out.toString("UTF-8")
                }?:error("Cannot open backup")
                data to (NativeCore.call("preview_workspace","password" to password,"backup" to data) as JSONObject)
            };runOnUiThread{backupBusy=false;result.onSuccess{(data,preview)->
                workspaceFile=data;workspacePreview=preview
                val available=preview.getJSONArray("sections")
                backupChoices.keys.toList().forEach{key->backupChoices[key]=(0 until available.length()).any{available.getString(it)==key}}
            }.onFailure{notifyUser(it.message?:"Invalid backup");backupPassword=""}}}
        }
    }
    private fun restoreWorkspace(){
        val data=workspaceFile?:return
        if(!backupReady())return
        val password=backupPassword;val sections=workspaceSections();val replace=replaceEmpty;backupPassword="";backupBusy=true
        thread{val result=runCatching{
            val restored=NativeCore.call("restore_workspace","password" to password,"backup" to data,"sections" to sections,"replace_empty" to replace,"download_root" to File(filesDir,"downloads").absolutePath) as JSONObject
            var unavailable=0
            for(key in listOf("logins","site_preferences")){
                val rows=restored.getJSONArray(key)
                for(i in 0 until rows.length()){
                    val row=rows.getJSONArray(i);val id=row.getLong(0);val records=row.getJSONArray(1)
                    if(runCatching{if(key=="logins")LoginVault(this,id).restorePortable(records) else AutoplayChoices.restorePortable(this,id,records)}.isFailure)unavailable+=records.length()
                }
                restored.remove(key)
            }
            restored.put("unavailable",unavailable)
        };runOnUiThread{backupBusy=false;clearWorkspacePreview()
            result.onSuccess{restored->safe{
                refreshProfiles()
                val next=restored.getLong("active_profile")
                if(profiles.any{it.id==profile})switchProfile(next) else {loadProfile(next);clearEngineProfile(engineName(1L))}
                refreshGlobalTabs();notifyUser("Restored "+restored.getInt("profiles")+" profiles"+if(restored.optInt("unavailable")>0)" · "+restored.optInt("unavailable")+" local records unavailable" else "")
            }}.onFailure{notifyUser(it.message?:"Restore rolled back")}
        }}
    }
    private var searchEngines:List<JSONObject> = emptyList()
    private fun searchLabel()=searchEngines.firstOrNull{it.optString("id")==settings.optString("search")}?.optString("name")?:"DuckDuckGo"
    private fun openSearchSettings(){entry=settings.optString("custom_search");panel="settingsSearch"}
    private fun cleanupRetiredSync(){
        runCatching{filesDir.listFiles()?.filter{it.name.matches(Regex("sync-config-[0-9]+\\.enc(\\.(bak|new))?"))}?.forEach{it.delete()}}
        runCatching{val store=java.security.KeyStore.getInstance("AndroidKeyStore").apply{load(null)};val aliases=java.util.Collections.list(store.aliases());aliases.filter{it.startsWith("NativeBrowser.Sync.")}.forEach{store.deleteEntry(it)}}
        runCatching{getSharedPreferences("sync_device",MODE_PRIVATE).edit().clear().apply()}
    }
    private val maintenanceHandler=android.os.Handler(android.os.Looper.getMainLooper())
    private var foreground=false
    private val maintenanceTick=object:Runnable{override fun run(){if(foreground&&!switching){safe{updateSubscriptions()};maintenanceHandler.postDelayed(this,15*60_000L)}}}
    override fun onResume(){super.onResume();foreground=true;allLive().forEach{it.session?.onResume()};maintenanceHandler.removeCallbacks(maintenanceTick);maintenanceHandler.post(maintenanceTick)}
    override fun onPause(){if(appLockEnabled)lockNow();foreground=false;maintenanceHandler.removeCallbacks(maintenanceTick);allLive().forEach{it.session?.onPause()};super.onPause()}
    private var remoteUrl by mutableStateOf("")
    private var remoteToken by mutableStateOf("")
    private fun remoteTransfer(upload:Boolean){
        if(backupBusy||Downloads.active()||tabs.any{it.privateMode}){notifyUser("Close private tabs and wait for downloads before transferring a profile");return}
        val p=profile;val url=remoteUrl.trim();val token=remoteToken;val password=backupPassword
        backupPassword="";remoteToken="";backupBusy=true
        thread {
            val result=runCatching{RemoteBackup.transfer(p,url,token,password,upload)}
            runOnUiThread{backupBusy=false
                if(result.isSuccess){if(!upload&&profile==p)safe{loadProfile(p);updateBlocker()};notifyUser(if(upload)"Remote snapshot uploaded" else "Remote snapshot merged")}
                else notifyUser(result.exceptionOrNull()?.message?:"Remote backup failed")
            }
        }
    }
    private var pendingFile: ValueCallback<Array<Uri>>?=null
    private val filterPicker=registerForActivityResult(ActivityResultContracts.OpenDocument()){uri->
        if(uri!=null){
            val p=profile
            thread{
                val result=runCatching{
                    val input=contentResolver.openInputStream(uri)?:error("Cannot open filter file")
                    input.use{stream->val buffer=ByteArray(8192);val output=java.io.ByteArrayOutputStream()
                        while(true){val n=stream.read(buffer);if(n<0)break;require(output.size()+n<=1024*1024){"Filter file exceeds 1 MiB"};output.write(buffer,0,n)}
                        output.toString("UTF-8")
                    }
                }
                runOnUiThread{if(profile==p&&panel=="filters")result.onSuccess{entry=it}.onFailure{notifyUser(it.message?:"Filter import failed")}}
            }
        }
    }
    private val filePicker=registerForActivityResult(ActivityResultContracts.StartActivityForResult()){ result ->
        pendingFile?.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(result.resultCode,result.data));pendingFile=null
    }
    private var pendingPermission: ((Boolean)->Unit)?=null
    private val permissionPicker=registerForActivityResult(ActivityResultContracts.RequestMultiplePermissions()){ result->
        pendingPermission?.invoke(result.isNotEmpty()&&result.values.all{it});pendingPermission=null
    }
    private var pendingPublicDownload:(()->Unit)?=null
    private val publicDownloadPermission=registerForActivityResult(ActivityResultContracts.RequestPermission()){granted->
        val action=pendingPublicDownload;pendingPublicDownload=null
        if(granted&&!appLocked)action?.invoke() else notifyUser("Allow storage access to save to Downloads.")
    }
    internal fun ensureDownloadFolder(action:()->Unit):Boolean{
        if(android.os.Build.VERSION.SDK_INT>=29||checkSelfPermission(android.Manifest.permission.WRITE_EXTERNAL_STORAGE)==PackageManager.PERMISSION_GRANTED)return true
        if(pendingPublicDownload==null){pendingPublicDownload=action;publicDownloadPermission.launch(android.Manifest.permission.WRITE_EXTERNAL_STORAGE)}
        return false
    }
    private val downloadNotificationPicker=registerForActivityResult(ActivityResultContracts.RequestPermission()){ granted->
        if(!granted)notifyUser("Downloads will continue; progress is available in Downloads")
    }
    // Ask only on a user-initiated download, once per installation. Do not
    // request permission while a website permission prompt or background task is active.
    internal fun requestDownloadNotifications(){
        if(android.os.Build.VERSION.SDK_INT<33||
            checkSelfPermission(android.Manifest.permission.POST_NOTIFICATIONS)==PackageManager.PERMISSION_GRANTED||
            !lifecycle.currentState.isAtLeast(androidx.lifecycle.Lifecycle.State.RESUMED)||
            pendingPermission!=null||pendingFile!=null)return
        val prefs=getPreferences(MODE_PRIVATE)
        val key="download_notifications_requested"
        if(prefs.getBoolean(key,false))return
        runCatching{downloadNotificationPicker.launch(android.Manifest.permission.POST_NOTIFICATIONS)}
            .onSuccess{prefs.edit().putBoolean(key,true).apply()}
    }
    private val exportPicker=registerForActivityResult(ActivityResultContracts.CreateDocument("application/json")){ uri ->
        val password=backupPassword;backupPassword=""
        if(uri!=null){val p=profile;backupBusy=true
            thread { val result=runCatching{val data=NativeCore.call("export_backup","profile" to p,"password" to password) as String
                    contentResolver.openOutputStream(uri,"wt")?.use{it.write(data.toByteArray(Charsets.UTF_8))}?:error("Cannot open file")}
                runOnUiThread{backupBusy=false;notifyUser(result.exceptionOrNull()?.message?:"Backup exported")}
            }
        }
    }
    private val importPicker=registerForActivityResult(ActivityResultContracts.OpenDocument()){ uri ->
        val password=backupPassword;backupPassword=""
        if(uri!=null){val p=profile;backupBusy=true
            thread {val result=runCatching{
                val data=contentResolver.openInputStream(uri)?.use{input->
                    val out=java.io.ByteArrayOutputStream();val buf=ByteArray(65536);while(true){val n=input.read(buf);if(n<0)break;require(out.size()+n<=32*1024*1024){"Backup too large"};out.write(buf,0,n)};out.toString("UTF-8")
                }?:error("Cannot open file")
                NativeCore.call("import_backup","profile" to p,"password" to password,"backup" to data)
            };runOnUiThread{backupBusy=false;if(result.isSuccess&&profile==p){safe{loadProfile(p);updateBlocker()};notifyUser("Backup imported")}else notifyUser(result.exceptionOrNull()?.message?:"Backup imported")}}
        }
    }
    internal fun toast(message:String)=notifyUser(message)
    private fun setting(key:String, value:String){NativeCore.call("set_setting","profile" to profile,"key" to key,"value" to value);settings=NativeCore.call("settings","profile" to profile) as JSONObject
        tabs.forEach{t->t.settings=settings;t.session?.let{configureView(it,t)}};evict();if(key in setOf("ad_block","advanced_block","builtin_filters","filter_exceptions")){updateBlocker();subscriptionCheck=0;if(key!="filter_exceptions")safe{updateSubscriptions()}}
    }
    private fun notifyUser(message: String) { Toast.makeText(this, message, Toast.LENGTH_LONG).show() }
    private inline fun safe(block: () -> Unit) { try { block() } catch (e: Exception) { notifyUser(e.message ?: "Operation failed") } }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        // Compose is the sole owner of system-bar and IME insets. In
        // particular, do not let Android pan the entire browser window.
        enableEdgeToEdge()
        replaceEmpty=!filesDir.resolve("browser.sqlite").exists()
        NativeCore.path = filesDir.resolve("browser.sqlite").absolutePath
        Downloads.cleanupPrivateStartup(this)
        // Fail closed if the local lock database cannot be read.
        try{appLockEnabled=NativeCore.call("app_lock_status")==true;appLocked=appLockEnabled}
        catch(e:Exception){lockError=e.message?:"Cannot read app lock";appLocked=true}
        if(!appLocked)initializeWorkspace()
        else window.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
        setContent { BrowserTheme { if(appLocked)AppUnlockScreen() else Browser() } }
    }

    private fun initializeWorkspace(){
        if(workspaceInitialized)return
        safe{
            refreshProfiles();searchEngines=NativeCore.list("search_engines");cleanupRetiredSync()
            if(getSharedPreferences("webview_profiles",MODE_PRIVATE).getBoolean("private_cleanup_pending",false))ensureRuntime()
            val saved=getPreferences(MODE_PRIVATE).getLong("profile",1)
            val workspace=NativeCore.call("workspace_selection") as JSONObject
            val preferred=workspace.optLong("profile").takeIf{it>0}?:saved
            profile=if(profiles.any{it.id==preferred})preferred else profiles.first().id
            loadProfile(profile)
            if(!Downloads.active())profiles.forEach{NativeCore.call("downloads_recover","profile" to it.id)}
            workspaceInitialized=true
            handleIntent(intent)
        }
    }

    private fun lockNow(){
        if(!appLockEnabled)return
        stopPicker();lockGeneration++;appLocked=true;panel="";overview=false
        browserPrompt?.deny?.invoke();browserPrompt=null;downloadPrompt=null
        window.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
    }

    @Composable private fun AppUnlockScreen(){
        val scope=rememberCoroutineScope()
        var password by remember{mutableStateOf("")}
        var working by remember{mutableStateOf(false)}
        var retry by remember{mutableLongStateOf(0L)}
        var remaining by remember{mutableIntStateOf(0)}
        suspend fun readPolicy(){val status=withContext(Dispatchers.IO){NativeCore.call("app_lock_details") as JSONObject};retry=status.optLong("remaining_seconds");remaining=status.optInt("attempts_left")}
        LaunchedEffect(Unit){while(true){runCatching{readPolicy()};delay(if(retry>0)1000 else 5000)}}
        BackHandler{finish()}
        Surface(Modifier.fillMaxSize(),color=MaterialTheme.colorScheme.surface){
            Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing).padding(28.dp).verticalScroll(rememberScrollState()).mooncellEnter(Unit),verticalArrangement=Arrangement.Center,horizontalAlignment=Alignment.CenterHorizontally){
                Icon(chromeIcon("privacy"),null,Modifier.size(56.dp),tint=MaterialTheme.colorScheme.primary)
                Text("Mooncell is locked",style=MaterialTheme.typography.headlineSmall,modifier=Modifier.padding(vertical=16.dp))
                OutlinedTextField(password,{password=it},singleLine=true,label={Text("PIN or password")},visualTransformation=PasswordVisualTransformation(),enabled=!working&&retry==0L,modifier=Modifier.fillMaxWidth())
                Text(if(retry>0)"Try again in %02d:%02d:%02d".format(retry/3600,(retry/60)%60,retry%60) else "$remaining attempts remaining")
                if(lockError.isNotBlank())Text(lockError,color=MaterialTheme.colorScheme.error,modifier=Modifier.padding(top=8.dp))
                Button(onClick={
                    val secret=password;password="";working=true;lockError="";val generation=lockGeneration
                    scope.launch{
                        try{
                            val accepted=withContext(Dispatchers.IO){NativeCore.call("app_lock_verify","password" to secret)==true}
                            if(accepted&&generation==lockGeneration){
                                appLocked=false
                                if(!workspaceInitialized)initializeWorkspace() else safe{handleIntent(intent)}
                                safe{updateSubscriptions()}
                                if(selected?.privateMode!=true)window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
                            }else if(!accepted)lockError="Incorrect PIN or password"
                        }catch(e:Exception){lockError=e.message?:"Unlock failed"}finally{if(appLocked)runCatching{readPolicy()};working=false}
                    }
                },enabled=!working&&retry==0L&&password.isNotEmpty(),modifier=Modifier.fillMaxWidth().padding(top=12.dp)){Text(if(working)"Unlocking…" else "Unlock")}
            }
        }
    }

    @Composable private fun AppLockSettings(){
        val initial=remember{NativeCore.call("app_lock_details") as JSONObject}
        var current by remember{mutableStateOf("")}
        var password by remember{mutableStateOf("")}
        var confirmation by remember{mutableStateOf("")}
        var attempts by remember{mutableStateOf(initial.optInt("max_attempts",5).toString())}
        var minutes by remember{mutableStateOf(initial.optInt("minutes",10).toString())}
        var progressive by remember{mutableStateOf(initial.optBoolean("progressive",true))}
        var working by remember{mutableStateOf(false)}
        var message by remember{mutableStateOf("")}
        val valid=(attempts.toIntOrNull()?:0) in 1..20 && (minutes.toIntOrNull()?:0) in 1..1440
        fun submit(disable:Boolean,policyOnly:Boolean=false){
            val old=current;val new=password;val max=attempts.toIntOrNull()?:5;val duration=minutes.toIntOrNull()?:10;val escalation=progressive
            current="";password="";confirmation="";working=true
            thread(name="Mooncell-app-lock"){
                val outcome=runCatching{when {
                    disable->NativeCore.call("app_lock_disable","current" to old)
                    policyOnly->NativeCore.call("app_lock_configure","current" to old,"max_attempts" to max,"minutes" to duration,"progressive" to escalation)
                    else->NativeCore.call("app_lock_set","current" to old,"password" to new,"max_attempts" to max,"minutes" to duration,"progressive" to escalation)
                }==true}
                val details=runCatching{NativeCore.call("app_lock_details") as JSONObject}.getOrNull()
                runOnUiThread{
                    if(!isDestroyed){
                        outcome.onSuccess{ok->if(ok){appLockEnabled=!disable;message=if(disable)"App lock disabled" else "App lock settings saved";if(appLockEnabled&&!foreground)lockNow()}else message="Incorrect current PIN or password · "+(details?.optInt("attempts_left")?:0)+" attempts left"}
                            .onFailure{message=it.message?:"Unable to change app lock"}
                        if(appLockEnabled&&(details?.optLong("remaining_seconds")?:0L)>0)lockNow()
                    }
                    working=false
                }
            }
        }
        Text("Device-local protection. Credentials and lockouts are never exported.",style=MaterialTheme.typography.bodyMedium)
        if(appLockEnabled)OutlinedTextField(current,{current=it},label={Text("Current PIN or password")},visualTransformation=PasswordVisualTransformation(),singleLine=true,enabled=!working,modifier=Modifier.fillMaxWidth())
        OutlinedTextField(attempts,{attempts=it.filter(Char::isDigit).take(2)},label={Text("Incorrect attempts (1–20)")},singleLine=true,enabled=!working,modifier=Modifier.fillMaxWidth())
        OutlinedTextField(minutes,{minutes=it.filter(Char::isDigit).take(4)},label={Text("Lockout minutes (1–1440)")},singleLine=true,enabled=!working,modifier=Modifier.fillMaxWidth())
        Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(8.dp)){listOf(5,10,30,60).forEach{n->FilterChip(selected=minutes==n.toString(),onClick={minutes=n.toString()},label={Text("$n min")},enabled=!working)}}
        ChromeToggle("Progressive lockout","Double each consecutive lockout, up to 24 hours",progressive){if(!working)progressive=it}
        if(appLockEnabled)FilledTonalButton(onClick={submit(false,true)},enabled=!working&&valid&&current.isNotEmpty()){Text("Save lockout settings")}
        OutlinedTextField(password,{password=it},label={Text("New PIN or password (6+ characters)")},visualTransformation=PasswordVisualTransformation(),singleLine=true,enabled=!working,modifier=Modifier.fillMaxWidth())
        OutlinedTextField(confirmation,{confirmation=it},label={Text("Confirm new PIN or password")},visualTransformation=PasswordVisualTransformation(),singleLine=true,enabled=!working,modifier=Modifier.fillMaxWidth())
        Button(onClick={submit(false)},enabled=!working&&valid&&password.length>=6&&password==confirmation&&(!appLockEnabled||current.isNotEmpty())){Text(if(appLockEnabled)"Change app lock" else "Enable app lock")}
        if(appLockEnabled){TextButton(onClick={submit(true)},enabled=!working&&current.isNotEmpty()){Text("Disable app lock")};TextButton(onClick={lockNow()},enabled=!working){Text("Lock now")}}
        if(message.isNotBlank())Text(message)
    }

    private fun ensureRuntime():Boolean {
        if(!checkedProvider){
            checkedProvider=true
            if(!WebViewFeature.isFeatureSupported(WebViewFeature.MULTI_PROFILE)){
                providerError="Update Android System WebView and enable its multiprocess mode to use isolated profiles."
            }else{
                // Delete stale private profiles before any WebView has used them.
                val store=ProfileStore.getInstance()
                val known=profiles.map{engineName(it.id)}.toSet()
                store.allProfileNames.filter{it.startsWith("mooncell-private-")||(it.startsWith("mooncell-profile-")&&it !in known)}.forEach{runCatching{store.deleteProfile(it)}}
                if(store.allProfileNames.none{it.startsWith("mooncell-private-")})getSharedPreferences("webview_profiles",MODE_PRIVATE).edit().remove("private_cleanup_pending").apply()
            }
        }
        return providerError.isEmpty()
    }
    private fun refreshProfiles() {
        val updated=NativeCore.list("profiles").map { Profile(it.getLong("id"),it.getString("name")) }
        if(profiles.toList()!=updated){profiles.clear();profiles.addAll(updated)}
    }
    override fun onNewIntent(intent:Intent) {super.onNewIntent(intent);if(switching||backupBusy)return;setIntent(intent);if(!appLocked)safe{handleIntent(intent)}}
    private fun handleIntent(intent:Intent){if(intent.action==Intent.ACTION_VIEW){val url=intent.dataString.orEmpty();if(url.startsWith("http://")||url.startsWith("https://")){requestNewTab(url);setIntent(Intent(this,MainActivity::class.java))}}}
    private fun canSwitchProfile():Boolean {
        if(backupBusy||browserPrompt!=null||downloadPrompt!=null||pendingFile!=null||pendingPermission!=null){notifyUser("Finish the active prompt or backup first");return false}
        if(tabs.any{it.privateMode}){notifyUser("Close private tabs before switching profiles");return false}
        return true
    }
    private fun switchProfile(id:Long,target:Long?=null){
        if(id==profile){panel="";target?.let{key->tabs.firstOrNull{it.id==key}?.let{select(it)}};overview=false;return}
        if(!canSwitchProfile())return
        val targetId=target?:((NativeCore.call("active_tab","profile" to id) as Number).toLong().takeIf{it>0}
            ?:NativeCore.list("tabs","profile" to id).firstOrNull()?.getLong("id")
            ?:(NativeCore.call("new_tab","profile" to id,"url" to (NativeCore.call("settings","profile" to id) as JSONObject).optString("homepage").ifBlank{"about:blank"}) as Number).toLong())
        check(NativeCore.call("select_tab","profile" to id,"id" to targetId)==true){"Tab no longer exists"}
        capturePreview();parked[profile]=tabs.toList()
        tabs.clear();selected=null
        loadProfile(id,true)
        overview=false;settingsContext=false;entry="";backupPassword="";remoteToken="";records=emptyList();overviewRows=emptyList();subscriptionCheck=0
    }
    private fun loadProfile(id:Long,reuse:Boolean=false){
        if(!reuse){tabs.forEach{dispose(it)};parked.remove(id)?.forEach{dispose(it)}}
        val previous=parked.remove(id).orEmpty()
        tabs.clear();selected=null;profile=id
        loginVault=LoginVault(this,id)
        settings=NativeCore.call("settings","profile" to id) as JSONObject
        reloadCustomization()
        val rows=NativeCore.list("tabs","profile" to id)
        val previousById=previous.associateBy{it.id}
        val savedById=rows.associateBy{it.getLong("id")}
        previous.filter{t->savedById[t.id]?.getString("url")?.let{it==t.url||it==t.pendingUrl}!=true}.forEach{dispose(it)}
        tabs.addAll(rows.map{r->previousById[r.getLong("id")]?.takeIf{it.url==r.getString("url")||it.pendingUrl==r.getString("url")}?:Tab(r.getLong("id"),r.getString("url"),r.getString("title"),false,r.optString("group"),r.optBoolean("pinned"))})
        tabs.forEach{it.owner=id;it.settings=settings}
        if(!reuse||id !in configuredBlockers)updateBlocker()
        if(tabs.isEmpty())newTab() else {val chosen=(NativeCore.call("active_tab","profile" to id) as Number).toLong();select(tabs.firstOrNull{it.id==chosen}?:tabs.first())}
        getPreferences(MODE_PRIVATE).edit().putLong("profile",id).apply()
        reloadShortcuts();refreshGlobalTabs();panel=""
    }
    private fun save(tab: Tab, p: Long, visit: Boolean = false) {
        if(tab.privateMode||tab.pendingUrl!=null)return
        safe { NativeCore.call("update_tab","profile" to p,"id" to tab.id,"url" to tab.url,"title" to tab.title,"visit" to visit) }
    }
    private fun configureView(w:WebView,t:Tab){
        w.settings.apply{
            javaScriptEnabled=t.settings.optString("javascript","true")=="true"
            domStorageEnabled=true;allowFileAccess=false;allowContentAccess=false
            mixedContentMode=WebSettings.MIXED_CONTENT_NEVER_ALLOW
            mediaPlaybackRequiresUserGesture=true
            setSupportMultipleWindows(true);javaScriptCanOpenWindowsAutomatically=false
            safeBrowsingEnabled=true
            builtInZoomControls=true;displayZoomControls=false
        }
        WebViewCompat.getProfile(w).cookieManager.setAcceptThirdPartyCookies(w,t.settings.optString("tracking","true")!="true")
        w.importantForAutofill=if(t.privateMode)android.view.View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS else android.view.View.IMPORTANT_FOR_AUTOFILL_AUTO
    }
    private fun allowed(url:String)=url=="about:blank"||Uri.parse(url).scheme in listOf("http","https")
    private fun secureUrl(url:String,t:Tab)=if(t.settings.optString("https_only")=="true"&&url.startsWith("http://"))"https://"+url.substring(7) else url
    private fun makeSession(tab:Tab,initialUri:String=tab.url,load:Boolean=true):WebView?{
        if(!ensureRuntime())return null
        val p=tab.owner
        val name=if(tab.privateMode)privateNames.getOrPut(p){getSharedPreferences("webview_profiles",MODE_PRIVATE).edit().putBoolean("private_cleanup_pending",true).commit();"mooncell-private-$p-"+UUID.randomUUID()}else engineName(p)
        val w=WebView(this)
        w.setOnScrollChangeListener{_,_,y,_,oldY->if(selected?.session===w){
            val mode=chromeOptions.ui("scroll_hide","off")
            if(y<=0||mode=="off")toolbarHidden=false else if(kotlin.math.abs(y-oldY)>12)toolbarHidden=mode=="always"||y>oldY
        }}
        try{WebViewCompat.setProfile(w,name)}catch(e:Exception){w.destroy();providerError="Cannot open isolated WebView profile: "+(e.message?:"unsupported provider");return null}
        tab.session=w;configureView(w,tab);w.setBackgroundColor(engineCoverColor())
        // Do not tell Android to waive renderer importance merely because another tab is visible.
        w.setRendererPriorityPolicy(WebView.RENDERER_PRIORITY_IMPORTANT,false)
        fun owns()=tab.session===w
        fun location(url:String?){
            if(!owns()||url==null||!allowed(url))return
            if(url=="about:blank"&&tab.pendingUrl?.let{it!="about:blank"}==true)return
            val changed=tab.url!=url
            tab.pendingUrl=null
            if(changed){tab.title="";tab.snapshot=null;if(!tab.privateMode)ProfilePreview.remove(this,p,tab.id)}
            tab.url=url;tab.sourceUrl=url;tab.back=w.canGoBack()
            if(selected===tab)address=if(url=="about:blank")"" else url
            save(tab,p,changed)
        }
        w.webViewClient=object:WebViewClient(){
            override fun shouldOverrideUrlLoading(view:WebView,request:WebResourceRequest):Boolean{
                val url=request.url.toString()
                if(!allowed(url))return true
                val upgraded=secureUrl(url,tab)
                if(upgraded!=url){if(request.isForMainFrame)view.loadUrl(upgraded);return true}
                return false
            }
            override fun shouldInterceptRequest(view:WebView,request:WebResourceRequest):WebResourceResponse?{
                if(WebBlocking.blocked(p,tab.sourceUrl,request)){
                    tab.blockedRequests.incrementAndGet()
                    val body=if(request.isForMainFrame)"Blocked by Mooncell content protection. You can pause blocking for this site in the browser menu." else ""
                    return WebResourceResponse("text/plain","UTF-8",403,"Blocked by Mooncell",emptyMap(),java.io.ByteArrayInputStream(body.toByteArray()))
                }
                return null
            }
            override fun onPageStarted(view:WebView,url:String?,favicon:Bitmap?){if(owns()){tab.blockedRequests.set(0);tab.loading=true;tab.hasPaint=false;location(url);tab.security=""}}
            override fun doUpdateVisitedHistory(view:WebView,url:String?,isReload:Boolean){location(url)}
            override fun onPageCommitVisible(view:WebView,url:String?){if(owns()){location(url);tab.hasPaint=true}}
            override fun onPageFinished(view:WebView,url:String?){if(owns()&&url==view.url){
                location(url);tab.loading=false;tab.hasPaint=true;tab.back=w.canGoBack();WebBlocking.cosmetic(p,w,url.orEmpty()){owns()&&w.url==url}
                if(tab.pendingUrl==null&&tab.url!="about:blank"){tab.title=w.title.orEmpty();save(tab,p)}
                if(selected===tab)w.postDelayed({if(selected===tab&&owns())capturePreview()},250)
            }}
            override fun onReceivedSslError(view:WebView,handler:SslErrorHandler,error:android.net.http.SslError){handler.cancel();if(owns()){tab.loading=false;tab.hasPaint=true;tab.security="Certificate error"}}
            override fun onReceivedError(view:WebView,request:WebResourceRequest,error:WebResourceError){if(owns()&&request.isForMainFrame){tab.loading=false;tab.hasPaint=true}}
            override fun onRenderProcessGone(view:WebView,detail:RenderProcessGoneDetail):Boolean{
                if(owns()){dispose(tab);tab.loading=false;tab.hasPaint=true;if(selected===tab)notifyUser("Page renderer stopped. Reload the tab.")}
                return true
            }
        }
        w.webChromeClient=object:WebChromeClient(){
            override fun onReceivedTitle(view:WebView,title:String?){if(owns()&&tab.pendingUrl==null){tab.title=title.orEmpty();save(tab,p)}}
            override fun onProgressChanged(view:WebView,progress:Int){if(owns())tab.loading=progress<100}
            override fun onShowFileChooser(view:WebView,callback:ValueCallback<Array<Uri>>,params:FileChooserParams):Boolean{
                if(selected!==tab||pendingFile!=null){callback.onReceiveValue(null);return true}
                pendingFile=callback;runCatching{filePicker.launch(params.createIntent())}.onFailure{pendingFile=null;callback.onReceiveValue(null)};return true
            }
            override fun onPermissionRequest(request:PermissionRequest){
                if(selected!==tab||pendingPermission!=null||request.origin.scheme!="https"){request.deny();return}
                val resources=request.resources
                val perms=resources.mapNotNull{when(it){PermissionRequest.RESOURCE_VIDEO_CAPTURE->android.Manifest.permission.CAMERA;PermissionRequest.RESOURCE_AUDIO_CAPTURE->android.Manifest.permission.RECORD_AUDIO;else->null}}
                if(perms.size!=resources.size){request.deny();return}
                showBrowserPrompt("Allow camera or microphone?",request.origin.toString(),"Allow","Deny",deny={request.deny()}){
                    val missing=perms.filter{checkSelfPermission(it)!=PackageManager.PERMISSION_GRANTED}
                    if(missing.isEmpty())request.grant(resources)else{pendingPermission={ok->if(ok&&selected===tab)request.grant(resources)else request.deny()};permissionPicker.launch(missing.toTypedArray())}
                }
            }
            override fun onGeolocationPermissionsShowPrompt(origin:String,callback:GeolocationPermissions.Callback){
                if(selected!==tab||!origin.startsWith("https://")||pendingPermission!=null){callback.invoke(origin,false,false);return}
                showBrowserPrompt("Allow location?",origin,"Allow","Deny",deny={callback.invoke(origin,false,false)}){
                    val perms=arrayOf(android.Manifest.permission.ACCESS_FINE_LOCATION,android.Manifest.permission.ACCESS_COARSE_LOCATION)
                    if(perms.any{checkSelfPermission(it)==PackageManager.PERMISSION_GRANTED})callback.invoke(origin,true,false)
                    else{pendingPermission={ok->callback.invoke(origin,ok&&selected===tab,false)};permissionPicker.launch(perms)}
                }
            }
            override fun onCreateWindow(view:WebView,isDialog:Boolean,isUserGesture:Boolean,resultMsg:android.os.Message):Boolean{
                if(selected!==tab||!isUserGesture)return false
                val child=allocateTab(tab.privateMode,"about:blank")
                val next=makeSession(child,load=false)?:return false
                (resultMsg.obj as WebView.WebViewTransport).webView=next;resultMsg.sendToTarget();select(child);return true
            }
        }
        w.setDownloadListener{url,agent,disposition,mime,length->
            if(selected===tab&&Downloads.validLink(url)&&!appLocked){
                if(browserPrompt!=null||downloadPrompt!=null||backupBusy)return@setDownloadListener
                val originalName=Downloads.fileName(url,disposition,mime)
                downloadPrompt=DownloadPrompt(url,originalName,length.coerceAtLeast(0),mime.orEmpty(),true){chosen,filename,hint->
                    if(selected===tab&&profile==p)safe{
                        val unchanged=chosen==url
                        require(tab.settings.optString("https_only")!="true"||chosen.startsWith("https://")){"HTTPS-only navigation is enabled"}
                        val cookies=WebViewCompat.getProfile(w).cookieManager
                        Downloads.startUrl(this,p,tab.privateMode,chosen,if(unchanged)agent else null,if(unchanged)disposition else null,if(unchanged)mime else null,{target->if(unchanged)cookies.getCookie(target) else null},filename,hint){
                            if(!isDestroyed&&profile==p&&panel=="downloads"&&selected?.privateMode==tab.privateMode)records=Downloads.list(p,tab.privateMode)
                        }
                        notifyUser("Download added to queue")
                    }
                }
            }else if(selected===tab)notifyUser("This download type is not supported")
        }
        if(load){
            val url=secureUrl(initialUri,tab);tab.pendingUrl=url;tab.sourceUrl=url;tab.loading=true
            val restored=tab.snapshot?.let{runCatching{w.restoreState(it)}.getOrNull()}!=null
            if(!restored)w.loadUrl(url);tab.snapshot=null
        }
        return w
    }
    private fun select(tab:Tab){
        if(selected!==tab)capturePreview()
        selected=tab;tab.lastActive=++clock
        if(!tab.privateMode)safe{NativeCore.call("select_tab","profile" to tab.owner,"id" to tab.id)}
        if(tab.privateMode||appLocked)window.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)else window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
        address=tab.url.takeUnless{it=="about:blank"}.orEmpty()
        if(tab.session!=null||tab.url!="about:blank"||tab.snapshot!=null)(tab.session?:makeSession(tab))?.onResume()
        evict()
    }
    // Keep the most recently selected regular page per profile before filling the
    // bounded pool with other recent pages; no timer-driven discards.
    private fun protectedLiveTabs():Set<Tab>{
        val recent=allLive().filter{it.session!=null&&!it.privateMode}.groupBy{it.owner}
            .values.mapNotNull{group->group.maxByOrNull{it.lastActive}}.sortedByDescending{it.lastActive}
        return ((listOfNotNull(selected?.takeIf{it.session!=null})+recent).distinct()).take(12).toSet()
    }
    private fun evict(){
        val limit=(settings.optString("tab_limit","3").toIntOrNull()?:3).coerceIn(1,12)
        val protected=protectedLiveTabs()
        val local=tabs.filter{it.session!=null}
        local.filter{it !in protected}.sortedByDescending{it.lastActive}
            .drop((limit-local.count{it in protected}).coerceAtLeast(0)).forEach{dispose(it,true)}
        val live=allLive().filter{it.session!=null}
        live.filter{it !in protected}.sortedByDescending{it.lastActive}
            .drop((12-live.count{it in protected}).coerceAtLeast(0)).forEach{dispose(it,true)}
        allLive().filter{it.session==null&&it.snapshot!=null}.sortedByDescending{it.lastActive}.drop(12).forEach{it.snapshot=null}
    }
    private fun allocateTab(privateMode:Boolean,url:String,activate:Boolean=false):Tab{
        val id=if(privateMode)nextPrivate-- else (NativeCore.call("new_tab","profile" to profile,"url" to url,"activate" to activate) as Number).toLong()
        val tab=Tab(id,url,"",privateMode).also{it.owner=profile;it.settings=settings};tabs.add(tab);if(!privateMode)refreshGlobalTabs();return tab
    }
    private fun newTab(privateMode:Boolean=false,url:String=if(privateMode)"about:blank" else settings.optString("homepage").ifBlank{"about:blank"}){
        val tab=allocateTab(privateMode,url,true);select(tab);panel="";settingsContext=false;overview=false
    }
    private fun clearEngineProfile(name:String){
        if(!ensureRuntime())return
        val store=ProfileStore.getInstance()
        val data=store.getProfile(name)?:return
        data.cookieManager.removeAllCookies(null);data.webStorage.deleteAllData();data.geolocationPermissions.clearAll()
        if(WebViewFeature.isFeatureSupported(WebViewFeature.DELETE_BROWSING_DATA))runCatching{androidx.webkit.WebStorageCompat.deleteBrowsingData(data.webStorage,Runnable{})}
        runCatching{store.deleteProfile(name)}
    }
    private fun closeTab(tab:Tab){
        if(selected===tab)selected=null
        dispose(tab);tabs.remove(tab)
        if(!tab.privateMode){NativeCore.call("close_tab","profile" to profile,"id" to tab.id);ProfilePreview.remove(this,profile,tab.id)}
        if(tab.privateMode&&tabs.none{it.privateMode}){privateNames.remove(profile)?.let{clearEngineProfile(it)};Downloads.clearPrivate(this)}
        refreshGlobalTabs();if(tabs.isEmpty())newTab()else if(selected==null)select(tabs.last())
    }
    private fun navigate(raw:String){
        safe{
            val url=NativeCore.call("resolve","input" to raw,"profile" to profile) as String
            val t=selected?:return@safe
            require(allowed(url)){"Unsupported URL"}
            if(!t.privateMode){NativeCore.call("tab_url_intent","profile" to profile,"id" to t.id,"url" to url);ProfilePreview.remove(this,profile,t.id)}
            t.url=url;t.sourceUrl=url;t.pendingUrl=url;t.snapshot=null;t.hasPaint=false;t.loading=url!="about:blank";t.security="";t.title=""
            address=if(url=="about:blank")"" else url
            if(url=="about:blank"){dispose(t);t.pendingUrl=null;save(t,profile)}
            else if(t.session!=null)t.session!!.loadUrl(url)else makeSession(t)?.onResume()
            evict();panel="";settingsContext=false
        }
    }
    private var exportDownloadPath:String?=null
    private val saveDownloadPicker=registerForActivityResult(ActivityResultContracts.CreateDocument("application/octet-stream")){uri->
        val path=exportDownloadPath;exportDownloadPath=null
        if(uri!=null&&path!=null){
            thread{val result=runCatching{
                contentResolver.openOutputStream(uri,"wt")?.use{out->DownloadDestination.input(this,path).use{it.copyTo(out)}}?:error("Cannot open destination")
            };runOnUiThread{notifyUser(result.exceptionOrNull()?.message?:"Download saved")}}
        }
    }
    private fun saveDownload(item:JSONObject){
        val path=item.getString("path")
        exportDownloadPath=path;saveDownloadPicker.launch(item.getString("name"))
    }
    private fun openRecords(op: String) { records = if(op=="downloads") Downloads.list(profile,selected?.privateMode==true) else NativeCore.list(op,"profile" to profile); panel=op }
    private fun tabMeta(tab:Tab){if(!tab.privateMode){NativeCore.call("tab_meta","profile" to profile,"id" to tab.id,"group" to tab.group,"pinned" to tab.pinned);refreshGlobalTabs()}}
    private fun removeProfile(id:Long){
        val target=profiles.firstOrNull{it.id==id}?:return
        if(id==profiles.minOfOrNull{it.id}){notifyUser("Keep the default profile");return}
        if(Downloads.active()||subscriptionBusy||backupBusy){notifyUser("Finish active downloads or background work first");return}
        if(id==profile&&!canSwitchProfile())return
        showBrowserPrompt("Delete ${target.name}?","Its tabs, browsing data and website sessions will be removed. Downloaded files are kept.","Delete"){safe{
            if(id==profile){
                val fromSettings=settingsContext
                val fallback=profiles.minByOrNull{it.id}!!.id
                switchProfile(fallback)
                if(profile==id)return@safe
                panel="profiles";settingsContext=fromSettings
            }
            parked.remove(id)?.forEach{dispose(it)};clearEngineProfile(engineName(id))
            File(filesDir,"gecko-profiles/profile-$id").deleteRecursively()
            ProfilePreview.removeProfile(this,id);AutoplayChoices.clear(this,id);LoginVault(this,id).clear()
            configuredBlockers.remove(id);WebBlocking.remove(id)
            NativeCore.call("delete_profile","profile" to id);refreshProfiles();refreshGlobalTabs();if(overview)refreshOverview()
        }}
    }
    private fun persistProfileOrder(){
        try{NativeCore.call("reorder_profiles","ids" to JSONArray(profiles.map{it.id}))}
        finally{refreshProfiles()}
    }
    private fun moveProfile(id:Long,delta:Int):Boolean{
        val from=profiles.indexOfFirst{it.id==id}
        val to=from+delta
        if(from<0||to !in profiles.indices)return false
        profiles.add(to,profiles.removeAt(from));return true
    }
    private fun refreshSelectedPage(){
        val tab=selected?:return
        if(tab.url=="about:blank"&&tab.pendingUrl==null)reloadShortcuts()
        else if(tab.session==null)select(tab) else tab.session?.reload()
    }
    private fun swipeTab(direction:Int){
        val tab=selected?:return
        if(switching||backupBusy||browserPrompt!=null||downloadPrompt!=null||pendingFile!=null||pendingPermission!=null)return
        if(tab.privateMode){
            val local=tabs.filter{it.privateMode}.sortedByDescending{it.pinned}
            local.getOrNull(local.indexOf(tab)+direction)?.let{select(it)}
        }else{
            // Same order as the all-tabs overview, including other profiles.
            val ordered=globalTabRows
            val from=ordered.indexOfFirst{it.getLong("id")==tab.id}
            if(from>=0)ordered.getOrNull(from+direction)?.let{selectOverview(it)}
        }
    }
    override fun onTrimMemory(level:Int){
        super.onTrimMemory(level)
        // UI_HIDDEN is not a memory-pressure signal. Keep the protected profile
        // pages when possible, even if Android trims ordinary inactive tabs.
        if(level>=android.content.ComponentCallbacks2.TRIM_MEMORY_RUNNING_LOW&&level!=android.content.ComponentCallbacks2.TRIM_MEMORY_UI_HIDDEN){
            val protected=protectedLiveTabs()
            val extras=allLive().filter{it !in protected&&it.session!=null}.sortedByDescending{it.lastActive}
            val keep=if(level==android.content.ComponentCallbacks2.TRIM_MEMORY_RUNNING_LOW)2 else 0
            extras.drop(keep).forEach{dispose(it,true)}
        }
    }
    override fun onDestroy(){
        browserPrompt?.deny?.invoke();browserPrompt=null;downloadPrompt=null
        foreground=false;maintenanceHandler.removeCallbacks(maintenanceTick)
        pendingPermission?.invoke(false);pendingFile?.onReceiveValue(null)
        allLive().forEach{dispose(it)}
        privateNames.values.forEach{clearEngineProfile(it)}
        Downloads.clearPrivate(this)
        super.onDestroy()
    }
    private fun engineCoverColor():Int {
        val dark=when(settings.optString("theme","system")){"light"->false;"dark"->true;else->(resources.configuration.uiMode and android.content.res.Configuration.UI_MODE_NIGHT_MASK)==android.content.res.Configuration.UI_MODE_NIGHT_YES}
        return if(dark)android.graphics.Color.rgb(20,18,20)else android.graphics.Color.rgb(250,249,250)
    }
    @Composable private fun BrowserTheme(content: @Composable () -> Unit) {
        val ui=chromeOptions
        val mode=ui.ui("theme","legacy").let{if(it=="legacy")settings.optString("theme","system") else it}
        val dark=when(mode){"light"->false;"dark","amoled"->true;else->isSystemInDarkTheme()}
        SideEffect {WindowCompat.getInsetsController(window,window.decorView).apply{isAppearanceLightStatusBars=!dark;isAppearanceLightNavigationBars=!dark}}
        val base=if(ui.ui("color_mode","dynamic")=="dynamic"&&android.os.Build.VERSION.SDK_INT>=31){if(dark)dynamicDarkColorScheme(this)else dynamicLightColorScheme(this)}else if(dark)darkColorScheme(primary=Color(0xFF91D79B),secondaryContainer=Color(0xFF294A32),background=Color(0xFF111713),surface=Color(0xFF151B17))else lightColorScheme(primary=Color(0xFF256A39))
        val accent=if(ui.ui("color_mode")=="custom")uiColor(ui.ui("accent"))?:base.primary else base.primary
        val bg=uiColor(ui.ui("background"))?:if(mode=="amoled")Color.Black else base.background
        val surface=uiColor(ui.ui("surface"))?:if(mode=="amoled")Color.Black else base.surface
        val colors=base.copy(primary=accent,onPrimary=uiContrast(accent),background=bg,onBackground=uiContrast(bg),surface=surface,onSurface=uiContrast(surface),surfaceContainer=uiColor(ui.ui("surface"))?:if(mode=="amoled")Color(0xFF101010)else base.surfaceContainer,surfaceContainerHigh=uiColor(ui.ui("surface"))?:if(mode=="amoled")Color(0xFF181818)else base.surfaceContainerHigh)
        val factor=ui.num("font",100)/100f
        val t=remember(factor){Typography().let{v->v.copy(
            headlineLarge=v.headlineLarge.copy(fontSize=v.headlineLarge.fontSize*factor),headlineSmall=v.headlineSmall.copy(fontSize=v.headlineSmall.fontSize*factor),
            titleLarge=v.titleLarge.copy(fontSize=v.titleLarge.fontSize*factor),titleMedium=v.titleMedium.copy(fontSize=v.titleMedium.fontSize*factor),titleSmall=v.titleSmall.copy(fontSize=v.titleSmall.fontSize*factor),
            bodyLarge=v.bodyLarge.copy(fontSize=v.bodyLarge.fontSize*factor),bodyMedium=v.bodyMedium.copy(fontSize=v.bodyMedium.fontSize*factor),bodySmall=v.bodySmall.copy(fontSize=v.bodySmall.fontSize*factor),
            labelLarge=v.labelLarge.copy(fontSize=v.labelLarge.fontSize*factor),labelMedium=v.labelMedium.copy(fontSize=v.labelMedium.fontSize*factor),labelSmall=v.labelSmall.copy(fontSize=v.labelSmall.fontSize*factor))}}
        CompositionLocalProvider(LocalChromeOptions provides ui){
            MaterialTheme(colorScheme=colors,typography=t,shapes=Shapes(small=RoundedCornerShape(uiRadius(ui)*.5f),medium=RoundedCornerShape(uiRadius(ui)*.7f),large=RoundedCornerShape(uiRadius(ui)),extraLarge=RoundedCornerShape(uiRadius(ui)*1.3f)),content=content)
        }
    }
    /** One persistent compact toolbar, with optional search and a profile picker. */
    @Composable private fun TabOverviewToolbar(){
        var searching by remember{mutableStateOf(overviewQuery.isNotEmpty())}
        var profilesExpanded by remember{mutableStateOf(false)}
        val focusRequester=remember{FocusRequester()}
        val keyboard=LocalSoftwareKeyboardController.current
        val focusManager=LocalFocusManager.current
        val profileLabel=profiles.firstOrNull{it.id==overviewFilter}?.name?:"All profiles"
        Column(Modifier.fillMaxWidth().padding(bottom=6.dp)){
            BoxWithConstraints(Modifier.fillMaxWidth()){
                val compactIcons=maxWidth<332.dp||LocalDensity.current.fontScale>1.15f
                Row(Modifier.fillMaxWidth().heightIn(min=48.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(4.dp)){
                    ChromeButton(if(searching)"close" else "search",if(searching)"Close tab search" else "Find tabs or profiles",{
                        if(searching){overviewQuery="";focusManager.clearFocus();keyboard?.hide();searching=false}else searching=true
                    },modifier=Modifier.size(48.dp))
                    Surface(shape=RoundedCornerShape(20.dp),color=MaterialTheme.colorScheme.surfaceContainerHigh,modifier=Modifier.weight(1f)){
                        Row(Modifier.fillMaxWidth().selectableGroup().padding(3.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(2.dp)){
                            listOf(0 to "All tabs",1 to "Regular",2 to "Private").forEach{(id,label)->
                                val active=overviewKind==id
                                val tone by animateColorAsState(if(active)MaterialTheme.colorScheme.primaryContainer else Color.Transparent,tween(160),label="filter selection")
                                val foreground=if(active)MaterialTheme.colorScheme.onPrimaryContainer else MaterialTheme.colorScheme.onSurfaceVariant
                                Box(Modifier.weight(if(id==0)1.1f else 1f).heightIn(min=42.dp).clip(RoundedCornerShape(16.dp)).background(tone)
                                    .selectable(selected=active,onClick={overviewKind=id},role=Role.Tab)
                                    .semantics{contentDescription=if(id==0)"All tabs, ${overviewRows.size}" else label},contentAlignment=Alignment.Center){
                                    if(id==0)Text(overviewRows.size.toString(),style=MaterialTheme.typography.labelLarge,fontWeight=FontWeight.SemiBold,color=foreground,maxLines=1)
                                    else if(compactIcons)Icon(chromeIcon(if(id==1)"tabs" else "privacy"),null,tint=foreground,modifier=Modifier.size(20.dp))
                                    else Text(label,style=MaterialTheme.typography.labelMedium,color=foreground,maxLines=1,overflow=TextOverflow.Ellipsis)
                                }
                            }
                        }
                    }
                    if(profiles.size>1){
                        Box{
                            Surface(shape=RoundedCornerShape(18.dp),color=if(overviewFilter!=0L)MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.surfaceContainerHigh){
                                IconButton(onClick={profilesExpanded=true},modifier=Modifier.size(48.dp)){
                                    Icon(chromeIcon("profile"),contentDescription="Filter profiles: "+profileLabel,tint=if(overviewFilter!=0L)MaterialTheme.colorScheme.onPrimaryContainer else MaterialTheme.colorScheme.onSurfaceVariant,modifier=Modifier.size(22.dp))
                                }
                            }
                            DropdownMenu(expanded=profilesExpanded,onDismissRequest={profilesExpanded=false}){
                                DropdownMenuItem(text={Text("All profiles")},onClick={overviewFilter=0L;profilesExpanded=false},trailingIcon={if(overviewFilter==0L)Icon(chromeIcon("check"),null)})
                                profiles.forEach{p->
                                    DropdownMenuItem(text={Text(p.name,maxLines=1,overflow=TextOverflow.Ellipsis)},onClick={overviewFilter=p.id;profilesExpanded=false},trailingIcon={if(overviewFilter==p.id)Icon(chromeIcon("check"),null)})
                                }
                            }
                        }
                    }
                    ChromeButton("close","Return to page",{focusManager.clearFocus();keyboard?.hide();overview=false},modifier=Modifier.size(48.dp))
                }
            }
            androidx.compose.animation.AnimatedVisibility(visible=searching){
                Surface(shape=RoundedCornerShape(20.dp),color=MaterialTheme.colorScheme.surfaceContainerHigh,modifier=Modifier.fillMaxWidth().padding(top=4.dp)){
                    Row(Modifier.fillMaxWidth().heightIn(min=48.dp).padding(start=12.dp,end=4.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(8.dp)){
                        Icon(chromeIcon("search"),null,Modifier.size(19.dp))
                        BasicTextField(value=overviewQuery,onValueChange={overviewQuery=it},singleLine=true,modifier=Modifier.weight(1f).focusRequester(focusRequester),textStyle=MaterialTheme.typography.bodyMedium.copy(color=MaterialTheme.colorScheme.onSurface),cursorBrush=SolidColor(MaterialTheme.colorScheme.primary),keyboardOptions=KeyboardOptions(imeAction=ImeAction.Search),keyboardActions=KeyboardActions(onSearch={focusManager.clearFocus();keyboard?.hide()}),decorationBox={inner->Box{if(overviewQuery.isBlank())Text("Find tabs or profiles",style=MaterialTheme.typography.bodyMedium,color=MaterialTheme.colorScheme.onSurfaceVariant);inner()}})
                        if(overviewQuery.isNotBlank())ChromeButton("close","Clear search",{overviewQuery=""},modifier=Modifier.size(48.dp))
                    }
                }
                LaunchedEffect(Unit){focusRequester.requestFocus();keyboard?.show()}
            }
        }
    }

    private fun sameOrderGroup(a:JSONObject,b:JSONObject)=a.optBoolean("private")==b.optBoolean("private")&&a.optBoolean("pinned")==b.optBoolean("pinned")
    private fun moveOverviewTab(from:Long,to:Long,visibleIds:Set<Long>){
        if(from==to)return
        val source=overviewRows.firstOrNull{it.getLong("id")==from}?:return
        val target=overviewRows.firstOrNull{it.getLong("id")==to}?:return
        if(!sameOrderGroup(source,target))return
        val slots=overviewRows.indices.filter{index->val row=overviewRows[index];row.getLong("id") in visibleIds&&sameOrderGroup(source,row)}
        val reordered=slots.map{overviewRows[it]}.toMutableList()
        val old=reordered.indexOfFirst{it.getLong("id")==from};val next=reordered.indexOfFirst{it.getLong("id")==to}
        if(old<0||next<0)return
        reordered.add(next,reordered.removeAt(old))
        val result=overviewRows.toMutableList()
        slots.forEachIndexed{index,slot->result[slot]=reordered[index]}
        safe{
            if(source.optBoolean("private")){
                val positions=tabs.indices.filter{tabs[it].privateMode}
                val order=result.filter{it.optBoolean("private")}.mapNotNull{row->tabs.firstOrNull{it.id==row.getLong("id")}}
                if(positions.size==order.size)positions.forEachIndexed{index,slot->tabs[slot]=order[index]}
            }else{
                val order=result.filterNot{it.optBoolean("private")}.map{it.getLong("id")}
                NativeCore.call("reorder_tabs","ids" to JSONArray(order))
                val positions=tabs.indices.filterNot{tabs[it].privateMode}
                val byId=tabs.associateBy{it.id}
                val own=order.mapNotNull{byId[it]}
                if(positions.size==own.size)positions.forEachIndexed{index,slot->tabs[slot]=own[index]}
            }
            refreshOverview()
        }
    }

    @Composable private fun rememberPreview(owner:Long,id:Long,url:String,privateMode:Boolean):Bitmap?{
        val revision=previewRevisions[owner to id]?:0
        var bitmap by remember(owner,id,url,privateMode){mutableStateOf<Bitmap?>(null)}
        LaunchedEffect(owner,id,url,privateMode,revision){
            bitmap=if(privateMode)null else withContext(Dispatchers.IO){ProfilePreview.read(this@MainActivity,owner,id,url)}
        }
        return bitmap
    }

    @Composable private fun OverviewCard(row:JSONObject,modifier:Modifier=Modifier,interactive:Boolean=true,target:Boolean=false){
                    val id=row.getLong("id");val owner=row.getLong("profile");val privateMode=row.optBoolean("private")
                    val current=owner==profile&&selected?.id==id
                    val name=row.optString("title").ifBlank{if(row.optString("url")=="about:blank")"Start page" else row.optString("url")}
                    val domain=runCatching{Uri.parse(row.optString("url")).host}.getOrNull().orEmpty()
                    val bitmap=rememberPreview(owner,id,row.optString("url"),privateMode)
                    val shape=RoundedCornerShape(uiRadius(chromeOptions))
                    val identity=customization.optJSONObject("identities")?.optJSONObject(owner.toString());val mark=identity?.optString("icon").orEmpty();val badge=uiColor(identity?.optString("accent").orEmpty())
                    val cardColor by animateColorAsState(if(current)MaterialTheme.colorScheme.surfaceContainerHigh else MaterialTheme.colorScheme.surfaceContainer,tween(uiDuration(160,chromeOptions)),label="tab color")
                    Surface(shape=shape,border=if(current||target)androidx.compose.foundation.BorderStroke(2.dp,MaterialTheme.colorScheme.primary)else null,color=cardColor,modifier=modifier.fillMaxWidth().then(if(interactive)Modifier.clickable{safe{selectOverview(row)}}else Modifier.clearAndSetSemantics{})){
                        Column{
                            Row(Modifier.fillMaxWidth().padding(start=10.dp,end=2.dp,top=5.dp),verticalAlignment=Alignment.CenterVertically){
                                if(chromeOptions.on("profile_labels")||privateMode)Surface(shape=RoundedCornerShape(11.dp),color=badge?:if(current)MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.secondaryContainer,modifier=Modifier.weight(1f,fill=false)){
                                    Text((if(privateMode)"Private · " else "")+(if(mark.isNotBlank())"$mark " else "")+row.optString("profile_name"),style=MaterialTheme.typography.labelSmall,color=if(badge!=null)uiContrast(badge) else if(current)MaterialTheme.colorScheme.onPrimary else MaterialTheme.colorScheme.onSecondaryContainer,maxLines=1,overflow=TextOverflow.Ellipsis,modifier=Modifier.padding(horizontal=7.dp,vertical=5.dp))
                                }
                                Spacer(Modifier.weight(1f))
                                ChromeButton("close","Close tab",{safe{closeOverview(row)}},enabled=interactive,modifier=Modifier.size(36.dp))
                            }
                            if(chromeOptions.on("tab_titles")||privateMode)Text((if(row.optBoolean("pinned"))"★ " else "")+name,style=MaterialTheme.typography.titleSmall,maxLines=1,overflow=TextOverflow.Ellipsis,modifier=Modifier.padding(start=12.dp,end=10.dp,bottom=9.dp))
                            Box(Modifier.fillMaxWidth().aspectRatio(when(chromeOptions.ui("preview_size")){"small"->1.6f;"large"->.65f;else->if(chromeOptions.ui("overview")=="list")2.3f else .88f}).padding(start=6.dp,end=6.dp,bottom=6.dp).clip(RoundedCornerShape(16.dp)).background(MaterialTheme.colorScheme.surfaceContainerHigh),contentAlignment=Alignment.Center){
                                if(bitmap!=null)Image(bitmap.asImageBitmap(),"Page preview",Modifier.fillMaxSize(),contentScale=ContentScale.Crop)
                                else Column(horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(10.dp)){
                                    if(row.optString("url")=="about:blank"&&!privateMode)BrowserMark(Modifier.size(54.dp))
                                    else Icon(chromeIcon(if(privateMode)"privacy" else "search"),null,Modifier.size(30.dp),tint=MaterialTheme.colorScheme.primary)
                                    Text(domain.ifBlank{if(privateMode)"Private tab" else "Start page"},style=MaterialTheme.typography.labelMedium,maxLines=2,overflow=TextOverflow.Ellipsis,modifier=Modifier.padding(horizontal=10.dp))
                                }
                            }
                        }
                    }
    }

    @Composable private fun TabOverview(){
        val rows=overviewRows.filter{row->
            (overviewFilter==0L||row.optLong("profile")==overviewFilter)&&
                (overviewKind==0||if(overviewKind==1)!row.optBoolean("private") else row.optBoolean("private"))&&
                (overviewQuery.isBlank()||listOf("title","url","profile_name").any{row.optString(it).contains(overviewQuery,true)})
        }
        val latestRows by rememberUpdatedState(rows)
        val grid=rememberLazyGridState()
        val density=LocalDensity.current
        val haptic=LocalHapticFeedback.current
        var dragging by remember{mutableStateOf<JSONObject?>(null)}
        var dragPoint by remember{mutableStateOf(Offset.Zero)}
        var grabOffset by remember{mutableStateOf(Offset.Zero)}
        var dragSize by remember{mutableStateOf(IntSize.Zero)}
        val dragId=dragging?.getLong("id")
        fun hit(point:Offset):Long?=grid.layoutInfo.visibleItemsInfo.firstOrNull{
            point.x>=it.offset.x&&point.x<it.offset.x+it.size.width&&point.y>=it.offset.y&&point.y<it.offset.y+it.size.height
        }?.key as? Long
        fun targetId():Long?{
            val source=dragging?:return null
            val id=hit(dragPoint)?:return null
            val target=latestRows.firstOrNull{it.getLong("id")==id}?:return null
            return id.takeIf{it!=source.getLong("id")&&sameOrderGroup(source,target)}
        }
        val hovering=if(dragging!=null)targetId()else null
        LaunchedEffect(dragId){
            if(dragId!=null)while(dragging!=null){
                val edge=with(density){56.dp.toPx()}
                val speed=with(density){16.dp.toPx()}
                val y=dragPoint.y
                val top=grid.layoutInfo.viewportStartOffset.toFloat()
                val bottom=grid.layoutInfo.viewportEndOffset.toFloat()
                val step=when{y<top+edge->-speed*((top+edge-y)/edge).coerceIn(0f,1f);y>bottom-edge->speed*((y-bottom+edge)/edge).coerceIn(0f,1f);else->0f}
                if(step!=0f)grid.scrollBy(step)
                delay(16)
            }
        }
        Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing).padding(horizontal=10.dp).mooncellEnter("overview")){
            TabOverviewToolbar()
            if(rows.isEmpty())Box(Modifier.weight(1f).fillMaxWidth(),contentAlignment=Alignment.Center){Text("No matching tabs",color=MaterialTheme.colorScheme.onSurfaceVariant)}
            else Box(Modifier.weight(1f).fillMaxWidth().clipToBounds()){
                LazyVerticalGrid(columns=if(chromeOptions.ui("overview")=="list")GridCells.Fixed(1)else chromeOptions.num("grid_columns",0).takeIf{it>0}?.let{GridCells.Fixed(it)}?:GridCells.Adaptive(148.dp),state=grid,modifier=Modifier.fillMaxSize().pointerInput(grid){
                    detectDragGesturesAfterLongPress(
                        onDragStart={point->
                            val id=hit(point)
                            val item=grid.layoutInfo.visibleItemsInfo.firstOrNull{it.key==id}
                            val row=latestRows.firstOrNull{it.getLong("id")==id}
                            if(item!=null&&row!=null){
                                dragPoint=point;grabOffset=point-Offset(item.offset.x.toFloat(),item.offset.y.toFloat())
                                dragSize=item.size;dragging=row;if(chromeOptions.on("haptics"))haptic.performHapticFeedback(HapticFeedbackType.LongPress)
                            }
                        },
                        onDrag={change,delta->if(dragging!=null){change.consume();dragPoint+=delta}},
                        onDragEnd={
                            val from=dragging?.getLong("id");val to=targetId()
                            dragging=null
                            if(from!=null&&to!=null)moveOverviewTab(from,to,latestRows.map{it.getLong("id")}.toSet())
                        },
                        onDragCancel={dragging=null}
                    )
                },verticalArrangement=Arrangement.spacedBy(12.dp),horizontalArrangement=Arrangement.spacedBy(12.dp),contentPadding=PaddingValues(bottom=12.dp)){
                    items(rows,key={it.getLong("id")}){row->
                        val id=row.getLong("id")
                        val eligible=rows.filter{sameOrderGroup(it,row)}
                        val index=eligible.indexOfFirst{it.getLong("id")==id}
                        val reorderActions=buildList{
                            if(index>0)add(CustomAccessibilityAction("Move tab earlier"){moveOverviewTab(id,eligible[index-1].getLong("id"),rows.map{it.getLong("id")}.toSet());true})
                            if(index>=0&&index<eligible.lastIndex)add(CustomAccessibilityAction("Move tab later"){moveOverviewTab(id,eligible[index+1].getLong("id"),rows.map{it.getLong("id")}.toSet());true})
                        }
                        OverviewCard(row,Modifier.animateItem().graphicsLayer{alpha=if(dragId==id)0.3f else 1f}.semantics{customActions=reorderActions},interactive=dragId==null,target=hovering==id)
                    }
                }
                dragging?.let{row->
                    val width=with(density){dragSize.width.toDp()}
                    val height=with(density){dragSize.height.toDp()}
                    OverviewCard(row,Modifier.zIndex(2f).offset{IntOffset((dragPoint.x-grabOffset.x).roundToInt(),(dragPoint.y-grabOffset.y).roundToInt())}.size(width,height).graphicsLayer{scaleX=1.025f;scaleY=1.025f;shadowElevation=8.dp.toPx()},interactive=false,target=true)
                }
            }
            Row(Modifier.fillMaxWidth().padding(vertical=10.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(10.dp)){
                FilledTonalButton(onClick={safe{newTab(true)}},modifier=Modifier.weight(1f)){Icon(chromeIcon("privacy"),null,Modifier.size(18.dp));Spacer(Modifier.width(6.dp));Text("Private")}
                Button(onClick={safe{requestNewTab()}},modifier=Modifier.weight(1.35f).height(54.dp),shape=RoundedCornerShape(22.dp)){Icon(chromeIcon("add"),null);Spacer(Modifier.width(6.dp));Text("New tab")}
                FilledTonalIconButton(onClick={overview=false}){Icon(chromeIcon("check"),"Done")}
            }
        }
    }
    @Composable private fun SettingsHome(){
        Surface(shape=RoundedCornerShape(28.dp),color=MaterialTheme.colorScheme.primaryContainer,modifier=Modifier.fillMaxWidth().clickable{refreshProfiles();panel="profiles"}){
            Row(Modifier.padding(18.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(14.dp)){
                Surface(shape=RoundedCornerShape(22.dp),color=MaterialTheme.colorScheme.primary){Box(Modifier.size(54.dp),contentAlignment=Alignment.Center){Text(profileName.take(2).uppercase(),color=MaterialTheme.colorScheme.onPrimary,style=MaterialTheme.typography.titleLarge,fontWeight=FontWeight.Bold)}}
                Column(Modifier.weight(1f)){Text(profileName,style=MaterialTheme.typography.titleLarge,maxLines=1,overflow=TextOverflow.Ellipsis);Text("Manage profiles",style=MaterialTheme.typography.bodyMedium)}
                Icon(chromeIcon("arrow"),null)
            }
        }
        ChromeSection("Browsing"){
            ChromeRow("Search engine",searchLabel(),"search"){openSearchSettings()}
            ChromeRow("Appearance","Theme, homepage and toolbar","settings"){panel="settingsAppearance"}
            ChromeRow("Customization","Theme, toolbar, tabs, start page and presets","edit"){panel="customization"}
        }
        ChromeSection("Browser tools"){
            ChromeRow("Extensions","Compatibility and extension setup","extensions"){panel="extensions"}
            ChromeRow("Download settings","Connections, speed and storage","downloads"){panel="settingsDownloads"}
            ChromeRow("Performance","Live tab memory limit","info"){panel="settingsPerformance"}
        }
        ChromeSection("Privacy & security"){
            ChromeRow("Privacy and security","Tracking, blocking and site rules","privacy"){panel="settingsPrivacy"}
            ChromeRow("Password manager","Proton Pass and saved logins","profile"){panel="settingsPasswords"}
        }
        ChromeSection("Your data"){
            ChromeRow("Personal data","History, bookmarks and shortcuts","profile"){panel="settingsData"}
            ChromeRow("Backup & Restore","Portable encrypted browser data","privacy"){panel="settingsBackup"}
        }
        ChromeSection("About"){
            ChromeRow("App updates","Check and install stable releases","downloads"){panel="settingsUpdates"}
            ChromeRow("Browser information",icon="info"){panel="settingsAbout"}
        }
    }
    private fun panelTitle()=when(panel){
        "chooseProfile"->"Open tab in";"profiles"->"Profiles";"extensions"->"Extensions";"history"->"History";"bookmarks"->"Bookmarks";"settings"->"Settings";"settingsSearch"->"Search engine";"settingsAppearance"->"Appearance";"settingsPrivacy"->"Privacy and security";"appLock"->"App lock";"settingsPerformance"->"Performance";"settingsData"->"Personal data";"settingsBackup"->"Backup & Restore";"workspaceBackup"->"Backup & Restore";"settingsAbout"->"About";"settingsUpdates"->"App updates";"settingsDownloads"->"Download settings";"settingsPasswords"->"Password manager";"customization"->"Customization";"shortcuts"->"Start page shortcuts";"homepage"->"Homepage";"downloads"->"Downloads";"filters"->"Custom blocking rules";"subscriptions"->"Filter subscriptions";"backup"->"Encrypted backup";"remote"->"Remote backup";"logins"->"Saved logins";"tabmeta"->"Tab settings";"pageTools"->"Page tools";else->"Browser menu"
    }

    @Composable private fun UpdateSettings(){
        val scope=rememberCoroutineScope()
        val current=remember{AppUpdates.currentVersion(this@MainActivity)}
        var release by remember{mutableStateOf<AppUpdates.Release?>(null)}
        var checking by remember{mutableStateOf(false)}
        var downloading by remember{mutableStateOf(false)}
        var message by remember{mutableStateOf("Check for a new stable Mooncell release.")}
        var transferred by remember{mutableLongStateOf(0L)}
        var operation by remember{mutableStateOf<kotlinx.coroutines.Job?>(null)}
        var verifiedFile by remember{mutableStateOf<File?>(null)}
        val permission=rememberLauncherForActivityResult(ActivityResultContracts.StartActivityForResult()){
            val file=verifiedFile
            if(!appLocked&&file!=null&&packageManager.canRequestPackageInstalls()){
                try{AppUpdates.install(this@MainActivity,file);message="Verified. Confirm installation."}
                catch(e:Exception){message=e.message?:"Installer could not start"}
            }else message="Installation permission not granted. Tap Install update to try again."
        }
        suspend fun check(){
            checking=true;message="Checking for stable updates…"
            try{
                val found=kotlinx.coroutines.withTimeout(95000){AppUpdates.check(this@MainActivity)}
                release=found;verifiedFile=null;transferred=0
                message=if(found==null)"You are up to date." else "A new stable version is available."
            }catch(e:kotlinx.coroutines.TimeoutCancellationException){message="Update check timed out. Try again."}
            catch(e:kotlinx.coroutines.CancellationException){throw e}
            catch(e:Exception){message=e.message?:"Update check failed"}
            finally{checking=false}
        }
        fun install(available:AppUpdates.Release){
            if(downloading||checking)return
            operation=scope.launch{
                downloading=true;message="Preparing verified update…"
                try{
                    val file=kotlinx.coroutines.withTimeout(45*60*1000L){
                        AppUpdates.download(this@MainActivity,available){transferred=it}
                    }
                    verifiedFile=file
                    if(appLocked)return@launch
                    if(packageManager.canRequestPackageInstalls()){
                        message="Verified. Confirm installation."
                        AppUpdates.install(this@MainActivity,file)
                    }else{
                        message="Download verified. Allow app installation to continue."
                        permission.launch(Intent(android.provider.Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,Uri.parse("package:$packageName")))
                    }
                }catch(e:kotlinx.coroutines.TimeoutCancellationException){message="Download paused. Tap Install update to resume."}
                catch(e:kotlinx.coroutines.CancellationException){message="Download paused. Your progress is saved.";throw e}
                catch(e:Exception){message=e.message?:"Update failed. Try again."}
                finally{downloading=false}
            }
        }
        LaunchedEffect(Unit){check()}
        ChromeSection("Stable channel"){
            Column(Modifier.fillMaxWidth().padding(16.dp),verticalArrangement=Arrangement.spacedBy(12.dp)){
                Text("Mooncell $current",style=MaterialTheme.typography.titleLarge,fontWeight=FontWeight.SemiBold)
                Text(message,style=MaterialTheme.typography.bodyMedium)
                if(checking)LinearProgressIndicator(Modifier.fillMaxWidth())
                OutlinedButton(enabled=!checking&&!downloading,onClick={scope.launch{check()}},modifier=Modifier.fillMaxWidth()){Text("Check for updates")}
            }
        }
        release?.let{available->
            ChromeSection("Available update"){
                Column(Modifier.fillMaxWidth().padding(16.dp),verticalArrangement=Arrangement.spacedBy(10.dp)){
                    Text("Version ${available.version}",style=MaterialTheme.typography.titleLarge)
                    Text(String.format(java.util.Locale.getDefault(),"%.1f MB · Android ARM64",available.size/1048576.0),style=MaterialTheme.typography.bodyMedium)
                    if(downloading||transferred>0){
                        LinearProgressIndicator(progress={ (transferred.toDouble()/available.size).toFloat().coerceIn(0f,1f) },modifier=Modifier.fillMaxWidth())
                        Text(String.format(java.util.Locale.getDefault(),"%.1f / %.1f MB · %d%%",transferred/1048576.0,available.size/1048576.0,(100L*transferred/available.size).toInt()),style=MaterialTheme.typography.labelMedium)
                        if(downloading&&transferred==available.size)Text("Verifying installer…",style=MaterialTheme.typography.labelSmall)
                    }
                    Button(enabled=!checking&&!downloading,onClick={install(available)},modifier=Modifier.fillMaxWidth()){
                        Text(if(downloading)"Downloading…" else if(verifiedFile!=null)"Install downloaded update" else if(transferred>0)"Resume & install" else "Install update")
                    }
                    if(downloading)OutlinedButton(onClick={operation?.cancel()},modifier=Modifier.fillMaxWidth()){Text("Pause download")}
                    Text("Regular profiles and tabs stay intact. Android confirms installation. If the connection drops or you leave this page, the next download resumes automatically.",style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant)
                }
            }
            if(available.notes.isNotBlank())ChromeSection("Release notes"){
                Text(available.notes,modifier=Modifier.padding(16.dp),style=MaterialTheme.typography.bodyMedium)
            }
        }
    }

    @Composable private fun StartPage(){
        val ui=chromeOptions;val privateMode=selected?.privateMode==true
        val wallpaper by produceState<Bitmap?>(null,ui.ui("wallpaper"),privateMode){value=if(privateMode)null else withContext(Dispatchers.IO){decodeWallpaper(ui.ui("wallpaper"))}}
        val pageColor=if(privateMode)MaterialTheme.colorScheme.surface else uiColor(ui.ui("wall_color"))?:MaterialTheme.colorScheme.surface
        var search by remember(selected?.id){mutableStateOf("")}
        val recent by produceState<List<JSONObject>>(emptyList(),profile,ui.on("recent",false),privateMode){
            value=if(!privateMode&&ui.on("recent",false))withContext(Dispatchers.IO){runCatching{NativeCore.list("history","profile" to profile).take(5)}.getOrDefault(emptyList())}else emptyList()
        }
        var time by remember{mutableLongStateOf(System.currentTimeMillis())}
        LaunchedEffect(ui.on("clock",false),ui.on("date",false)){if(!privateMode&&(ui.on("clock",false)||ui.on("date",false)))while(true){time=System.currentTimeMillis();delay(60000)}}
        @Composable fun SearchBox(){
            OutlinedTextField(search,{search=it},label={Text("Search or type URL")},singleLine=true,shape=RoundedCornerShape(uiRadius(ui)),modifier=Modifier.fillMaxWidth(),keyboardOptions=KeyboardOptions(imeAction=ImeAction.Go),keyboardActions=KeyboardActions(onGo={if(search.isNotBlank())navigate(search)}),trailingIcon={ChromeButton("search","Search",{if(search.isNotBlank())navigate(search)})},colors=OutlinedTextFieldDefaults.colors(unfocusedContainerColor=MaterialTheme.colorScheme.surface,focusedContainerColor=MaterialTheme.colorScheme.surface))
        }
        Surface(Modifier.fillMaxSize(),color=pageColor){
            BoxWithConstraints(Modifier.fillMaxSize()){
                wallpaper?.let{image->Image(image.asImageBitmap(),null,Modifier.fillMaxSize().blur(ui.num("blur",0).dp),contentScale=ContentScale.Crop);Box(Modifier.fillMaxSize().background(Color.Black.copy(alpha=(1-ui.num("brightness",100)/100f).coerceIn(0f,1f))))}
                val compact=maxHeight<340.dp
                if(privateMode||ui.ui("start_mode")!="blank")Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(horizontal=24.dp).mooncellEnter(selected?.id),horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(12.dp)){
                    Spacer(Modifier.height(if(compact)8.dp else 32.dp))
                    if(!privateMode&&ui.on("start_search",true)&&ui.ui("search_position")=="top")SearchBox()
                    if(privateMode||ui.on("logo")){
                        Surface(shape=RoundedCornerShape(topStart=32.dp,topEnd=12.dp,bottomStart=12.dp,bottomEnd=32.dp),color=MaterialTheme.colorScheme.surfaceContainer,modifier=Modifier.fillMaxWidth()){
                            Row(Modifier.padding(if(compact)12.dp else 20.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(16.dp)){
                                BrowserMark(Modifier.size(if(compact)44.dp else 64.dp))
                                Column(Modifier.weight(1f)){
                                    Text(if(privateMode)"Private browsing" else "Mooncell",style=MaterialTheme.typography.headlineMedium,fontWeight=FontWeight.Bold)
                                    if(!privateMode)Text(profileName,style=MaterialTheme.typography.bodyMedium,color=MaterialTheme.colorScheme.onSurfaceVariant,maxLines=1,overflow=TextOverflow.Ellipsis)
                                }
                                if(!privateMode)ChromeButton("profile","Manage profiles",{safe{refreshProfiles();panel="profiles"}})
                            }
                        }
                    }
                    if(privateMode)Text("Private tabs aren’t saved when you close the browser.",style=MaterialTheme.typography.bodyMedium)
                    else{
                        if(ui.on("clock",false))Text(java.text.DateFormat.getTimeInstance(java.text.DateFormat.SHORT).format(java.util.Date(time)),style=MaterialTheme.typography.headlineLarge,color=uiContrast(pageColor))
                        if(ui.on("date",false))Text(java.text.DateFormat.getDateInstance(java.text.DateFormat.FULL).format(java.util.Date(time)),color=uiContrast(pageColor))
                        if(ui.on("start_search",true)&&ui.ui("search_position","center")=="center")SearchBox()
                        if(ui.on("shortcuts")){
                            Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(6.dp)){
                                listOf("Bookmarks" to "bookmarks","History" to "history","Downloads" to "downloads").forEach{(label,action)->
                                    FilledTonalButton(onClick={safe{openRecords(action)}},modifier=Modifier.weight(1f),contentPadding=PaddingValues(horizontal=3.dp,vertical=10.dp)){
                                        Column(horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(4.dp)){Icon(chromeIcon(action),null);Text(label,style=MaterialTheme.typography.labelSmall,maxLines=1)}
                                    }
                                }
                            }
                            Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween,verticalAlignment=Alignment.CenterVertically){Text("Quick sites",style=MaterialTheme.typography.titleMedium,color=uiContrast(pageColor));ChromeButton("edit","Manage shortcuts",{safe{openShortcuts()}})}
                            val items=shortcuts.map{Triple(it.getString("title"),it.getString("title").take(1),it.getString("url"))}+listOf(Triple("Add site","+",""))
                            val columns=ui.num("shortcut_columns",4).coerceIn(2,6)
                            items.chunked(columns).forEach{row->Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.spacedBy(5.dp)){
                                row.forEach{(title,mark,url)->ShortcutTile(title,mark,Modifier.weight(1f)){if(url.isNotEmpty())navigate(url) else if(mark=="+")safe{openShortcuts()}else safe{openRecords("bookmarks")}}}
                                repeat(columns-row.size){Spacer(Modifier.weight(1f))}
                            }}
                        }
                        if(recent.isNotEmpty())ChromeSection("Recent websites"){recent.forEach{r->ChromeRow(r.optString("title").ifBlank{r.optString("url")},r.optString("url"),"history"){navigate(r.optString("url"))}}}
                        if(ui.on("start_search",true)&&ui.ui("search_position")=="bottom")SearchBox()
                    }
                    Spacer(Modifier.height(12.dp))
                }
            }
        }
    }

    @OptIn(ExperimentalFoundationApi::class)
    @Composable private fun AddressBar(){
        val focus=LocalFocusManager.current
        val keyboard=LocalSoftwareKeyboardController.current
        var editing by remember(selected?.owner,selected?.id){mutableStateOf(false)}
        val finishEditing={focus.clearFocus();keyboard?.hide();editing=false;Unit}
        val ui=chromeOptions
        val actions=ui.order("toolbar_buttons",listOf("home","reload","menu"))
        val extra=actions.size>4
        val visible=if(extra)listOf("menu")else actions
        val size=when(ui.ui("toolbar_size")){"compact"->42.dp;"large"->54.dp;else->48.dp}
        fun actionLabel(action:String)=when(action){"home"->"Start page";"reload"->"Refresh page";"menu"->"Browser menu";"tabs"->"All tabs";"profiles"->"Manage profiles";else->uiLabel(action)}
        val addressColor by animateColorAsState(if(editing)MaterialTheme.colorScheme.secondaryContainer else MaterialTheme.colorScheme.surfaceContainerHigh,tween(uiDuration(140,ui)),label="address focus")
        Column{
        if(extra&&!editing)Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.Center){
            actions.filter{it!="menu"}.forEach{action->ChromeButton(if(action=="profiles")"profile" else if(action=="tabs")"reorder" else action,actionLabel(action),{toolbarAction(action)},modifier=Modifier.size(size))}
        }
        Surface(Modifier.fillMaxWidth().padding(horizontal=10.dp,vertical=6.dp).mooncellEnter(Unit),shape=RoundedCornerShape(when(ui.ui("address_style")){"flat"->4.dp;"rounded"->uiRadius(ui);else->28.dp}),color=addressColor){
            Row(Modifier.fillMaxWidth().then(if(editing)Modifier else Modifier.pointerInput(ui.ui("swipe_left"),ui.ui("swipe_right")){
                var distance=0f
                detectHorizontalDragGestures(onDragStart={distance=0f},onDragEnd={
                    if(kotlin.math.abs(distance)>=48.dp.toPx())toolbarAction(if(distance<0f)ui.ui("swipe_left","next_tab")else ui.ui("swipe_right","previous_tab"))
                },onDragCancel={distance=0f}){change,amount->change.consume();distance+=amount}
            }).padding(horizontal=3.dp,vertical=2.dp),verticalAlignment=Alignment.CenterVertically){
                if(!editing&&visible.firstOrNull()!="menu")visible.firstOrNull()?.let{action->ChromeButton(if(action=="profiles")"profile" else if(action=="tabs")"reorder" else action,actionLabel(action),{toolbarAction(action)},modifier=Modifier.size(size))}
                Icon(chromeIcon(if(!editing&&selected?.url?.startsWith("https://")==true)"privacy" else "search"),"Search engine: "+searchLabel(),Modifier.size(24.dp).clickable{finishEditing();openSearchSettings()},tint=MaterialTheme.colorScheme.onSurfaceVariant)
                if(editing){
                    val requester=remember{FocusRequester()}
                    var acquired by remember{mutableStateOf(false)}
                    // A new edit session starts with the entire current URL selected.
                    // Keep subsequent selection/IME changes instead of selecting on each recomposition.
                    var input by remember{mutableStateOf(TextFieldValue(address,selection=TextRange(0,address.length)))}
                    BasicTextField(value=input,onValueChange={input=it;address=it.text},singleLine=true,textStyle=MaterialTheme.typography.bodyLarge.copy(color=MaterialTheme.colorScheme.onSurface),cursorBrush=SolidColor(MaterialTheme.colorScheme.primary),
                        modifier=Modifier.weight(1f).padding(horizontal=8.dp,vertical=12.dp).focusRequester(requester).onFocusChanged{if(it.isFocused)acquired=true else if(acquired)editing=false},
                        keyboardOptions=KeyboardOptions(imeAction=ImeAction.Go),keyboardActions=KeyboardActions(onGo={val value=input.text;finishEditing();navigate(value)}),
                        decorationBox={inner->Box(contentAlignment=Alignment.CenterStart){if(input.text.isEmpty())Text("Search or type URL",style=MaterialTheme.typography.bodyMedium,color=MaterialTheme.colorScheme.onSurfaceVariant,maxLines=1);inner()}})
                    LaunchedEffect(Unit){requester.requestFocus();keyboard?.show()}
                    ChromeButton("forward","Go",{val value=input.text;finishEditing();navigate(value)})
                }else{
                    Box(Modifier.weight(1f).combinedClickable(onClick={editing=true},onLongClick=ui.ui("long_press","none").takeIf{it!="none"}?.let{action->{toolbarAction(action)}},onDoubleClick=ui.ui("double_tap","none").takeIf{it!="none"}?.let{action->{toolbarAction(action)}}).padding(horizontal=8.dp,vertical=12.dp).semantics{
                        customActions=listOf(CustomAccessibilityAction("Previous tab"){safe{swipeTab(-1)};true},CustomAccessibilityAction("Next tab"){safe{swipeTab(1)};true})
                    },contentAlignment=Alignment.CenterStart){
                        Text(address.ifBlank{"Search or type URL"},maxLines=1,overflow=TextOverflow.Ellipsis,style=MaterialTheme.typography.bodyMedium,color=if(address.isBlank())MaterialTheme.colorScheme.onSurfaceVariant else MaterialTheme.colorScheme.onSurface)
                    }
                    visible.drop(if(visible.firstOrNull()=="menu")0 else 1).filter{it!="menu"}.forEach{action->ChromeButton(if(action=="profiles")"profile" else if(action=="tabs")"reorder" else action,actionLabel(action),{toolbarAction(action)},modifier=Modifier.size(size))}
                }
                ChromeButton("menu","Browser menu",{finishEditing();panel="menu"})
            }
        }
        }
    }

    private var pickerTab by mutableStateOf<Tab?>(null)
    private var pickerUrl=""
    private fun stopPicker(){
        runCatching{pickerTab?.session?.evaluateJavascript("window.__mooncellPicker?.stop()",null)}
        pickerTab=null;pickerUrl=""
    }
    private fun pickElement(){
        val tab=selected?:return;val view=tab.session?:return
        if(tab.privateMode||!tab.url.startsWith("http")||appLocked)return
        if(pickerTab!==tab||pickerUrl!=tab.url){
            stopPicker();pickerTab=tab;pickerUrl=tab.url
            view.evaluateJavascript(assets.open("blocker/element-picker.js").bufferedReader().use{it.readText()},null)
            notifyUser("Tap an element, then open the menu and choose Save picked element.");panel="";return
        }
        val url=pickerUrl;val owner=tab.owner
        view.evaluateJavascript("({selector:window.__mooncellPicker?.selector||'',host:location.hostname})"){raw->
            if(appLocked||selected!==tab||tab.url!=url||profile!=owner||pickerTab!==tab)return@evaluateJavascript
            safe{
                val result=JSONObject(raw);val host=Uri.parse(url).host?.lowercase()?.trimEnd('.').orEmpty()
                val selector=result.optString("selector")
                if(selector.isBlank()||result.optString("host").lowercase().trimEnd('.')!=host){notifyUser("Select an element first");return@safe}
                NativeCore.call("filter_add_cosmetic","profile" to owner,"domain" to host,"selector" to selector)
                stopPicker();updateBlocker();panel="";view.reload();notifyUser("Element blocking rule saved")
            }
        }
    }
    @OptIn(ExperimentalMaterial3Api::class)
    @Composable private fun BrowserMenu(pageTools:Boolean=false){
        val privateMode=selected?.privateMode==true
        ModalBottomSheet(onDismissRequest={panel=""},sheetState=rememberModalBottomSheetState(skipPartiallyExpanded=true),containerColor=MaterialTheme.colorScheme.surface,shape=RoundedCornerShape(topStart=32.dp,topEnd=32.dp)){
            Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).padding(start=16.dp,end=16.dp,bottom=22.dp),verticalArrangement=Arrangement.spacedBy(8.dp)){
                val actions=chromeOptions.order("menu_actions",listOf("new_tab","private_tab","bookmark","tab_meta","site_block","settings","lock"))
                if(!pageTools){
                    Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically){
                        Text(profileName,style=MaterialTheme.typography.titleMedium,modifier=Modifier.weight(1f),maxLines=1,overflow=TextOverflow.Ellipsis)
                        TextButton(onClick={refreshProfiles();panel="profiles"}){Text("Profiles")}
                    }
                    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(8.dp)){
                        chromeOptions.order("quick_actions",listOf("bookmarks","history","downloads")).take(7).forEach{icon->
                            val label=uiLabel(icon);val enabled=!privateMode||icon !in listOf("bookmarks","history")
                            Surface(Modifier.width(96.dp).height(64.dp).clickable(enabled=enabled){panel="";toolbarAction(icon)},shape=RoundedCornerShape(18.dp),color=MaterialTheme.colorScheme.secondaryContainer){
                                Column(horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.Center){
                                    Icon(chromeIcon(icon),null,Modifier.size(22.dp),tint=MaterialTheme.colorScheme.onSecondaryContainer)
                                    Text(label,style=MaterialTheme.typography.labelMedium,color=MaterialTheme.colorScheme.onSecondaryContainer,modifier=Modifier.padding(top=5.dp))
                                }
                            }
                        }
                    }
                    Surface(shape=RoundedCornerShape(22.dp),color=MaterialTheme.colorScheme.surfaceContainer){
                        Column{
                            actions.forEach{action->when(action){
                                "new_tab"->ChromeRow("New tab",icon="add"){safe{requestNewTab()}}
                                "private_tab"->ChromeRow("New private tab",icon="privacy"){safe{newTab(true)}}
                                "settings"->{ChromeRow("Page tools",icon="edit"){panel="pageTools"};ChromeRow("Settings",icon="settings"){openSettings()}}
                                "lock"->if(appLockEnabled)ChromeRow("Lock now",icon="privacy"){lockNow()}
                            }}
                            if(!chromeOptions.on("strip_visible"))ChromeRow("All tabs",icon="reorder"){panel="";safe{showOverview()}}
                        }
                    }
                }else{
                    Row(Modifier.fillMaxWidth(),verticalAlignment=Alignment.CenterVertically){
                        ChromeButton("back","Back to browser menu",{panel="menu"})
                        Text("Page tools",style=MaterialTheme.typography.titleLarge,modifier=Modifier.weight(1f))
                    }
                    Surface(shape=RoundedCornerShape(22.dp),color=MaterialTheme.colorScheme.surfaceContainer){
                        Column{
                            if("tab_meta" in actions)ChromeRow("Pin or group tab",icon="edit"){entry=selected?.group.orEmpty();panel="tabmeta"}
                            if(!privateMode&&settings.optString("ad_block")=="true"&&selected?.url?.startsWith("http")==true){
                                val host=Uri.parse(selected!!.url).host?.lowercase()?.trimEnd('.').orEmpty()
                                if(settings.optString("javascript")=="true"&&host.contains('.')&&!WebBlocking.exempt(profile,selected!!.url)){
                                    ChromeRow(if(pickerTab===selected&&pickerUrl==selected?.url)"Save picked element" else "Block an element",icon="privacy"){safe{pickElement()}}
                                    if(pickerTab===selected)ChromeRow("Cancel element picker",icon="close"){safe{stopPicker();panel=""}}
                                }
                                if(host.contains('.')&&"site_block" in actions)ChromeRow(if(WebBlocking.exempt(profile,selected!!.url))"Enable blocking on this site" else "Pause blocking on this site","$host · "+selected!!.blockedRequests.get()+" blocked","privacy"){safe{
                                    val old=settings.optString("filter_exceptions").lines().filter{it.isNotBlank()}.toMutableSet()
                                    if(WebBlocking.exempt(profile,selected!!.url))old.removeAll{host==it||host.endsWith("."+it)}else old.add(host)
                                    setting("filter_exceptions",old.joinToString("\n"));panel="";refreshSelectedPage()
                                }}
                            }
                        }
                    }
                }
                if(!pageTools)Surface(shape=RoundedCornerShape(25.dp),color=MaterialTheme.colorScheme.surfaceContainerHigh){
                    Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceEvenly){
                        ChromeButton("back","Back",{selected?.session?.goBack();panel=""},selected?.back==true)
                        ChromeButton("forward","Forward",{selected?.session?.goForward();panel=""})
                        ChromeButton("reload","Reload",{safe{refreshSelectedPage()};panel=""})
                        if("bookmark" in actions)ChromeButton("bookmarks","Bookmark page",{bookmarkCurrent()},!privateMode&&selected?.url!="about:blank")
                        ChromeButton("close","Close tab",{selected?.let{safe{closeTab(it)}};panel=""})
                    }
                }
            }
        }
    }

    @Composable private fun ProfileSettings(scroll:ScrollState?){
        var menuId by remember{mutableStateOf<Long?>(null)}
        var renameTarget by remember{mutableStateOf<Profile?>(null)}
        var renameName by remember{mutableStateOf("")}
        var dragging by remember{mutableStateOf<Long?>(null)}
        var settling by remember{mutableStateOf(false)}
        var dragTop by remember{mutableFloatStateOf(0f)}
        var preview by remember{mutableStateOf<List<Long>>(emptyList())}
        var listCoordinates by remember{mutableStateOf<LayoutCoordinates?>(null)}
        val scope=rememberCoroutineScope()
        val density=LocalDensity.current
        val haptic=LocalHapticFeedback.current
        val rowHeight=72.dp*density.fontScale.coerceAtLeast(1f)
        val gap=6.dp
        val step=with(density){(rowHeight+gap).toPx()}
        val committed=profiles.map{it.id}
        val order=if(dragging!=null&&preview.size==committed.size)preview else committed
        val protectedId=profiles.minOfOrNull{it.id}
        fun moveFinger(delta:Float){
            val id=dragging?:return
            if(settling)return
            dragTop=(dragTop+delta).coerceIn(0f,step*(preview.size-1).coerceAtLeast(0))
            val next=ProfileDragOrder.move(preview,id,ProfileDragOrder.slot(dragTop,step,preview.size))
            if(next!==preview){preview=next;if(chromeOptions.on("haptics"))haptic.performHapticFeedback(HapticFeedbackType.TextHandleMove)}
        }
        fun finishDrag(commit:Boolean){
            val id=dragging?:return
            if(settling)return
            settling=true
            // Commit exactly once on release. Cancellation never changes saved order.
            if(commit&&preview!=profiles.map{it.id})safe{
                try{NativeCore.call("reorder_profiles","ids" to JSONArray(preview))}
                finally{refreshProfiles()}
            }
            preview=profiles.map{it.id}
            val target=preview.indexOf(id)
            if(target<0){dragging=null;settling=false;return}
            scope.launch{
                try{
                    Animatable(dragTop).animateTo(target*step,spring(dampingRatio=Spring.DampingRatioNoBouncy,stiffness=Spring.StiffnessMediumLow)){
                        dragTop=value
                    }
                }finally{dragging=null;settling=false;preview=emptyList()}
            }
        }
        // Auto-scroll only while a finger is holding a row, including long profile lists.
        LaunchedEffect(dragging,settling,scroll,step){
            if(dragging==null||settling||scroll==null)return@LaunchedEffect
            val edge=with(density){60.dp.toPx()}
            val maxSpeed=with(density){500.dp.toPx()}
            var previous=0L
            while(dragging!=null&&!settling){
                val time=withFrameNanos{it}
                val dt=if(previous==0L)0f else ((time-previous)/1_000_000_000f).coerceIn(0f,.05f)
                previous=time
                val coords=listCoordinates?:continue
                if(!coords.isAttached)continue
                val bounds=coords.boundsInWindow()
                val origin=coords.positionInWindow().y
                val finger=origin+dragTop+step/2
                val speed=when{
                    bounds.top>origin+1f&&finger<bounds.top+edge->-maxSpeed*((bounds.top+edge-finger)/edge).coerceIn(0f,1f)
                    bounds.bottom<origin+step*preview.size-1f&&finger>bounds.bottom-edge->maxSpeed*((finger-bounds.bottom+edge)/edge).coerceIn(0f,1f)
                    else->0f
                }
                if(speed!=0f&&dt>0f){val moved=scroll.scrollBy(speed*dt);if(moved!=0f)moveFinger(moved)}
            }
        }
        Text("Your profiles",style=MaterialTheme.typography.labelLarge,color=MaterialTheme.colorScheme.primary,modifier=Modifier.padding(start=12.dp))
        // Each card owns a stable absolute slot. The actively held card is NOT
        // interpolated: it tracks the finger directly while other cards spring.
        Box(Modifier.fillMaxWidth().height((rowHeight+gap)*profiles.size.toFloat()).onGloballyPositioned{listCoordinates=it}){
            profiles.forEach{p->key(p.id){
                val index=order.indexOf(p.id).coerceAtLeast(0)
                val held=dragging==p.id
                var handleCoordinates by remember{mutableStateOf<LayoutCoordinates?>(null)}
                val lifted=held&&!settling
                val slotY by animateFloatAsState(index*step,spring(dampingRatio=Spring.DampingRatioNoBouncy,stiffness=Spring.StiffnessMedium),label="profile slot")
                val scale by animateFloatAsState(if(lifted)1.035f else 1f,spring(stiffness=Spring.StiffnessMedium),label="profile lift")
                val shadow by animateDpAsState(if(lifted)12.dp else 0.dp,spring(stiffness=Spring.StiffnessMedium),label="profile elevation")
                val highlight by animateColorAsState(if(held)MaterialTheme.colorScheme.secondaryContainer else MaterialTheme.colorScheme.surfaceContainer,tween(160),label="profile drag")
                Box(Modifier.fillMaxWidth().height(rowHeight).zIndex(if(held)2f else 0f)
                    .offset{IntOffset(0,(if(held)dragTop else slotY).roundToInt())}
                    .graphicsLayer{scaleX=scale;scaleY=scale}){
                    Surface(Modifier.fillMaxSize(),shape=RoundedCornerShape(20.dp),color=highlight,shadowElevation=shadow,
                        border=if(held)androidx.compose.foundation.BorderStroke(1.dp,MaterialTheme.colorScheme.primary)else null){
                        Row(Modifier.fillMaxSize(),verticalAlignment=Alignment.CenterVertically){
                            Column(Modifier.weight(1f)){
                                ChromeRow(p.name,if(p.id==profile)"Currently active" else "Switch profile","profile",onLongClick={if(dragging==null)menuId=p.id}){
                                    if(dragging==null)safe{switchProfile(p.id)}
                                }
                            }
                            if(profiles.size>1)Box(Modifier.size(48.dp).semantics{
                                contentDescription="Reorder ${p.name}"
                                customActions=buildList{
                                    if(index>0&&dragging==null)add(CustomAccessibilityAction("Move up"){safe{if(moveProfile(p.id,-1))persistProfileOrder()};true})
                                    if(index<profiles.lastIndex&&dragging==null)add(CustomAccessibilityAction("Move down"){safe{if(moveProfile(p.id,1))persistProfileOrder()};true})
                                }
                            }.onGloballyPositioned{handleCoordinates=it}.pointerInput(p.id,step){
                                detectDragGesturesAfterLongPress(
                                    onDragStart={
                                        if(dragging==null){
                                            preview=profiles.map{it.id};dragTop=slotY
                                            dragging=p.id;settling=false;menuId=null
                                            if(chromeOptions.on("haptics"))haptic.performHapticFeedback(HapticFeedbackType.LongPress)
                                        }
                                    },
                                    onDragEnd={if(dragging==p.id)finishDrag(true)},
                                    onDragCancel={if(dragging==p.id)finishDrag(false)}
                                ){change,amount->
                                    if(dragging==p.id&&!settling){
                                        val coords=handleCoordinates
                                        val delta=if(coords!=null&&coords.isAttached)(coords.localToWindow(change.position)-coords.localToWindow(change.previousPosition)).y else amount.y
                                        change.consume();moveFinger(delta)
                                    }
                                }
                            },contentAlignment=Alignment.Center){
                                Icon(chromeIcon("reorder"),null,Modifier.size(22.dp),tint=if(held)MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                            else ChromeButton("menu","Profile options",{menuId=p.id})
                        }
                    }
                    DropdownMenu(expanded=menuId==p.id&&dragging==null,onDismissRequest={menuId=null}){
                        DropdownMenuItem(text={Text("Rename")},leadingIcon={Icon(chromeIcon("edit"),null)},onClick={menuId=null;renameName=p.name;renameTarget=p})
                        DropdownMenuItem(text={Text("Delete")},leadingIcon={Icon(chromeIcon("delete"),null)},enabled=p.id!=protectedId,onClick={menuId=null;removeProfile(p.id)})
                        if(profiles.size>1){
                            HorizontalDivider()
                            DropdownMenuItem(text={Text("Move up")},enabled=index>0,onClick={menuId=null;safe{if(moveProfile(p.id,-1))persistProfileOrder()}})
                            DropdownMenuItem(text={Text("Move down")},enabled=index<profiles.lastIndex,onClick={menuId=null;safe{if(moveProfile(p.id,1))persistProfileOrder()}})
                        }
                    }
                }
            }}
        }
        Text("Hold a profile for options. Hold and drag its handle to reorder.",style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant,modifier=Modifier.padding(horizontal=12.dp))
        OutlinedTextField(entry,{entry=it},label={Text("New profile name")},singleLine=true,enabled=dragging==null,modifier=Modifier.fillMaxWidth())
        Button(onClick={safe{val id=(NativeCore.call("create_profile","name" to entry) as Number).toLong();entry="";refreshProfiles();switchProfile(id)}},enabled=entry.isNotBlank()&&dragging==null){Text("Create profile")}
        renameTarget?.let{target->
            AlertDialog(onDismissRequest={renameTarget=null},shape=RoundedCornerShape(30.dp),title={Text("Rename profile")},
                text={OutlinedTextField(renameName,{renameName=it},label={Text("Profile name")},singleLine=true,modifier=Modifier.fillMaxWidth())},
                confirmButton={Button(enabled=renameName.isNotBlank(),onClick={safe{
                    NativeCore.call("rename_profile","profile" to target.id,"name" to renameName)
                    refreshProfiles();renameTarget=null
                }}){Text("Save")}},dismissButton={TextButton(onClick={renameTarget=null}){Text("Cancel")}})
        }
    }

    @Composable private fun PanelContent(scroll:ScrollState?=null){
                when(panel) {
                    "chooseProfile" -> {
                        profiles.forEach { p ->
                            ChromeRow(p.name,if(p.id==profile)"Current profile" else "Open in this profile","profile"){safe{createTabFor(p.id,pendingTabUrl)}}
                        }
                    }
                    "profiles" -> ProfileSettings(scroll)
                    "tabmeta" -> {
                        selected?.let{tab->
                            FilterChip(selected=tab.pinned,onClick={safe{tab.pinned=!tab.pinned;tabMeta(tab)}},label={Text("Pinned")})
                            OutlinedTextField(entry,{entry=it},label={Text("Group name")})
                            Button(onClick={safe{tab.group=entry.take(48);tabMeta(tab);panel=""}}){Text("Save group")}
                        }
                    }
                    "settings" -> SettingsHome()
                    "settingsSearch" -> {
                        ChromeSection("Search provider"){
                            searchEngines.forEach{engine->
                                val key=engine.getString("id");val label=engine.getString("name")
                                Row(Modifier.fillMaxWidth().clickable{safe{setting("search",key)}}.padding(12.dp),verticalAlignment=Alignment.CenterVertically){
                                    RadioButton(selected=settings.optString("search")==key,onClick={safe{setting("search",key)}})
                                    Text(label,style=MaterialTheme.typography.titleMedium,modifier=Modifier.weight(1f))
                                }
                            }
                        }
                        if(settings.optString("search")=="custom"){
                            OutlinedTextField(entry,{entry=it},label={Text("HTTPS template with {query}")},modifier=Modifier.fillMaxWidth())
                            Button(onClick={safe{setting("custom_search",entry);entry=""}},modifier=Modifier.fillMaxWidth()){Text("Save search template")}
                        }
                    }
                    "settingsAppearance" -> {
                        ChromeSection("Theme"){
                            listOf("system" to "System","dark" to "Dark","light" to "Light").forEach{(key,label)->
                                Row(Modifier.fillMaxWidth().clickable{safe{setting("theme",key)}}.padding(10.dp),verticalAlignment=Alignment.CenterVertically){
                                    RadioButton(settings.optString("theme")==key,{safe{setting("theme",key)}});Text(label)
                                }
                            }
                        }
                        ChromeSection("Browser layout"){
                            ChromeRow("Homepage",settings.optString("homepage").ifBlank{"Start page"},"home"){entry=settings.optString("homepage");panel="homepage"}
                            Column(Modifier.padding(16.dp)){
                                Text("Address bar",style=MaterialTheme.typography.titleMedium)
                                Row(horizontalArrangement=Arrangement.spacedBy(8.dp)){
                                    listOf("top","bottom").forEach{v->FilterChip(settings.optString("toolbar")==v,{safe{setting("toolbar",v)}},label={Text(v.replaceFirstChar{it.uppercase()})})}
                                }
                            }
                        }
                    }
                    "extensions" -> {
                        ChromeSection("Extension compatibility"){
                            Column(Modifier.padding(16.dp),verticalArrangement=Arrangement.spacedBy(8.dp)){
                                Text("Android WebView",style=MaterialTheme.typography.titleMedium,color=MaterialTheme.colorScheme.primary)
                                Text("The current lightweight Android engine cannot load Chrome Web Store extensions, CRX files or unpacked Chromium extensions. A JavaScript injection is not a complete extension runtime.")
                                Text("Windows supports local extension imports. Open Mooncell on Windows and go to Settings → Extensions → Install from Chrome Web Store, follow the steps in Chrome, then import the installed extension.")
                            }
                        }
                        ChromeSection("Built-in tools"){
                            ChromeRow("Content blocking and filters","Manage in Privacy & security","privacy"){panel="settingsPrivacy"}
                            ChromeRow("Password manager","Proton Pass and Android autofill","profile"){panel="settingsPasswords"}
                        }
                    }
                    "appLock" -> AppLockSettings()
                    "settingsPrivacy" -> {
                        ChromeSection("App access"){ChromeRow("App lock",if(appLockEnabled)"Enabled" else "Disabled","privacy"){panel="appLock"}}
                        ChromeSection("Protection"){
                            listOf("tracking" to "Block third-party cookies","ad_block" to "Content blocking","advanced_block" to "Advanced Rust blocker","builtin_filters" to "uBlock & EasyList protection","javascript" to "JavaScript","https_only" to "HTTPS-only navigation").forEach{(key,label)->
                                ChromeToggle(label,if(key=="advanced_block")"More extensive blocking · higher overhead" else if(key=="passwords")"Stored locally on this device" else "",settings.optString(key)=="true"){safe{setting(key,it.toString())}}
                            }
                        }
                        ChromeSection("Manage"){
                            ChromeRow("Custom blocking rules",icon="privacy"){safe{entry=NativeCore.call("filter_source","profile" to profile) as String;panel="filters"}}
                            ChromeRow("Filter subscriptions",icon="sync"){safe{subscriptions()}}
                            settings.optString("filter_exceptions").lines().filter{it.isNotBlank()}.forEach{host->ChromeRow("Resume protection: "+host,icon="privacy"){safe{setting("filter_exceptions",settings.optString("filter_exceptions").lines().filter{it!=host&&it.isNotBlank()}.joinToString("\n"))}}}

                        }
                    }
                    "settingsDownloads" -> {
                        ChromeSection("Storage"){
                            Column(Modifier.padding(16.dp)){Text("Downloads",style=MaterialTheme.typography.titleMedium);Text("Completed regular downloads are saved automatically in the system Downloads folder. Private downloads remain temporary unless explicitly saved.")}
                            ChromeRow("Open download manager",icon="downloads"){safe{openRecords("downloads")}}
                        }
                        ChromeSection("Transfer settings"){Column(Modifier.padding(14.dp)){DownloadControls()}}
                    }
                    "settingsPasswords" -> {
                        ChromeSection("Proton Pass"){
                            Column(Modifier.padding(16.dp),verticalArrangement=Arrangement.spacedBy(6.dp)){
                                Text("Passwords, passkeys and autofill",style=MaterialTheme.typography.titleMedium)
                                Text("Install Proton Pass, sign in in its own app, and select it as Android’s autofill service. Mooncell uses native WebView autofill in regular tabs; private tabs disable autofill. Support varies with Android and WebView.")
                            }
                            ChromeRow("Proton Pass","Use Android’s password autofill service","profile"){safe{
                                // Open system service picker, never silently select a provider.
                                val picker=Intent(android.provider.Settings.ACTION_REQUEST_SET_AUTOFILL_SERVICE,Uri.parse("package:proton.android.pass"))
                                try{startActivity(picker)}catch(_:Exception){startActivity(Intent(android.provider.Settings.ACTION_SETTINGS))}
                                notifyUser("Choose Proton Pass as your autofill service, then return to Mooncell.")
                            }}
                            ChromeRow("Open or install Proton Pass","Official password manager","profile"){safe{
                                val installed=packageManager.getLaunchIntentForPackage("proton.android.pass")
                                startActivity(installed?:Intent(Intent.ACTION_VIEW,Uri.parse("https://proton.me/pass/download")))
                            }}
                            ChromeRow("Legacy saved logins","Read-only account list from older versions","profile"){safe{records=loginVault.labels();panel="logins"}}
                        }
                    }
                    "settingsPerformance" -> {
                        ChromeSection("Memory"){
                            Column(Modifier.padding(18.dp)){
                                Text("Live tabs",style=MaterialTheme.typography.titleMedium)
                                Text(settings.optString("tab_limit","3"),style=MaterialTheme.typography.headlineLarge,color=MaterialTheme.colorScheme.primary)
                                var limit by remember { mutableFloatStateOf(settings.optString("tab_limit","3").toFloatOrNull()?:3f) }
                                Slider(limit,{limit=it},valueRange=1f..12f,steps=10,onValueChangeFinished={safe{setting("tab_limit",limit.toInt().toString())}})
                                Text("Up to 12 recent tabs stay live, prioritizing the last active page in each profile. Android may still reclaim renderers under memory pressure.",style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                    "settingsData" -> {
                        ChromeSection("Browser data"){
                            ChromeRow("History",icon="history",enabled=selected?.privateMode!=true){safe{openRecords("history")}}
                            ChromeRow("Bookmarks",icon="bookmarks",enabled=selected?.privateMode!=true){safe{openRecords("bookmarks")}}
                            ChromeRow("Start page shortcuts",icon="home",enabled=selected?.privateMode!=true){safe{openShortcuts()}}
                            ChromeRow("Clear website data and history","Closes this profile's tabs","delete",enabled=tabs.none{it.privateMode}){showBrowserPrompt("Clear this profile's website data?","All open tabs will be closed and website login data removed.","Clear"){safe{
                                tabs.forEach{dispose(it)};selected=null
                                clearEngineProfile(engineName(profile));rotateEngineProfile(profile)
                                NativeCore.call("clear_history","profile" to profile);NativeCore.call("clear_tabs","profile" to profile);ProfilePreview.removeProfile(this@MainActivity,profile);AutoplayChoices.clear(this@MainActivity,profile);loadProfile(profile)
                            }}}
                        }
                    }
                    "settingsBackup" -> {
                        ChromeSection("Backup"){
                            ChromeRow("Complete browser backup","All profiles · encrypted file","privacy",enabled=tabs.none{it.privateMode}){clearWorkspacePreview();backupChoices.keys.toList().forEach{backupChoices[it]=it!="files"};panel="workspaceBackup"}
                            ChromeRow("Legacy profile backup",icon="privacy",enabled=tabs.none{it.privateMode}){panel="backup"}
                            ChromeRow("Manual remote backup",icon="sync",enabled=tabs.none{it.privateMode}){panel="remote"}
                        }
                    }
                    "customization" -> if(customization.has("schema"))CustomizationEditor(profile,customization,{applyCustomization(it)},{notifyUser(it)})
                    "settingsUpdates" -> UpdateSettings()
                    "settingsAbout" -> {
                        ChromeSection("App"){
                            ChromeRow("Default browser","Android system settings","settings"){safe{startActivity(Intent(android.provider.Settings.ACTION_MANAGE_DEFAULT_APPS_SETTINGS))}}
                            ChromeRow("Version",AppUpdates.currentVersion(this@MainActivity),"info",enabled=false){}
                        }
                    }
                    "shortcuts" -> {
                        ChromeSection("Add site"){
                            Column(Modifier.padding(16.dp),verticalArrangement=Arrangement.spacedBy(10.dp)){
                                OutlinedTextField(shortcutTitle,{shortcutTitle=it},label={Text("Name")},singleLine=true,modifier=Modifier.fillMaxWidth())
                                OutlinedTextField(shortcutUrl,{shortcutUrl=it},label={Text("Website URL")},singleLine=true,modifier=Modifier.fillMaxWidth())
                                Button(enabled=shortcutTitle.isNotBlank()&&shortcutUrl.isNotBlank(),onClick={safe{
                                    val url=if(shortcutUrl.contains("://"))shortcutUrl.trim() else "https://"+shortcutUrl.trim()
                                    NativeCore.call("shortcut_add","profile" to profile,"title" to shortcutTitle,"url" to url)
                                    reloadShortcuts();shortcutTitle="";shortcutUrl=""
                                }},modifier=Modifier.fillMaxWidth()){Text("Add shortcut")}
                            }
                        }
                        if(shortcuts.isNotEmpty())ChromeSection("Saved shortcuts"){
                            shortcuts.forEach{row->
                                Row(Modifier.fillMaxWidth().padding(14.dp),verticalAlignment=Alignment.CenterVertically){
                                    Column(Modifier.weight(1f)){Text(row.getString("title"),style=MaterialTheme.typography.titleMedium);Text(row.getString("url"),style=MaterialTheme.typography.bodySmall,maxLines=1,overflow=TextOverflow.Ellipsis)}
                                    ChromeButton("up","Move shortcut up",{safe{NativeCore.call("shortcut_move","profile" to profile,"id" to row.getLong("id"),"direction" to -1);reloadShortcuts()}})
                                    ChromeButton("down","Move shortcut down",{safe{NativeCore.call("shortcut_move","profile" to profile,"id" to row.getLong("id"),"direction" to 1);reloadShortcuts()}})
                                    ChromeButton("delete","Remove shortcut",{safe{NativeCore.call("shortcut_remove","profile" to profile,"id" to row.getLong("id"));reloadShortcuts()}})
                                }
                            }
                        }
                    }
                    "logins" -> {
                        records.forEach{item->Text(item.getString("origin")+" · "+item.getString("username"))
                            TextButton(onClick={safe{loginVault.delete(item.getString("guid"));records=loginVault.labels()}}){Text("Delete saved login")}}
                        if(records.isEmpty())Text("No saved logins")
                        Text("Previous engine vault is retained; use Android autofill for new sign-ins.")
                    }
                    "homepage" -> {
                        OutlinedTextField(entry,{entry=it},label={Text("Homepage URL (empty for blank)")})
                        Button(onClick={safe{setting("homepage",entry);entry="";panel="settingsAppearance"}}){Text("Save")}
                    }
                    "remote" -> {
                        Text("Use your own HTTPS snapshot endpoint. Upload replaces that remote snapshot; download merges it into this profile.")
                        OutlinedTextField(remoteUrl,{remoteUrl=it},label={Text("HTTPS endpoint")},singleLine=true)
                        OutlinedTextField(remoteToken,{remoteToken=it},label={Text("Worker token")},visualTransformation=PasswordVisualTransformation())
                        OutlinedTextField(backupPassword,{backupPassword=it},label={Text("Backup password")},visualTransformation=PasswordVisualTransformation())
                        Button(enabled=!backupBusy&&backupPassword.length>=8&&remoteToken.length>=32,onClick={remoteTransfer(true)}){Text("Upload snapshot")}
                        FilledTonalButton(enabled=!backupBusy&&backupPassword.length>=8&&remoteToken.length>=32,onClick={remoteTransfer(false)}){Text("Download / merge")}
                    }
                    "workspaceBackup" -> {
                        Text("Portable workspace",style=MaterialTheme.typography.headlineSmall,fontWeight=FontWeight.SemiBold)
                        Text("All regular profiles are included. Private tabs and data never enter the backup.")
                        if(backupBusy){LinearProgressIndicator(Modifier.fillMaxWidth());Text("Processing encrypted backup…")}
                        val preview=workspacePreview
                        if(preview!=null){
                            ChromeSection("Restore preview"){
                                Text("Profiles: "+preview.getJSONArray("profiles").let{a->(0 until a.length()).joinToString{a.getString(it)}},Modifier.padding(14.dp),style=MaterialTheme.typography.bodyMedium)
                                val counts=preview.getJSONObject("counts")
                                Text("Tabs: "+counts.optInt("tabs")+" · Bookmarks: "+counts.optInt("bookmarks")+" · Visits: "+counts.optInt("history")+" · Downloads: "+counts.optInt("downloads")+" · Files: "+preview.optInt("files"),Modifier.padding(horizontal=14.dp,vertical=8.dp))
                                Text("Saved logins: "+preview.optInt("logins")+" · Site preferences: "+preview.optInt("site_preferences"),Modifier.padding(horizontal=14.dp))
                                if(preview.optInt("cookies")>0)Text("Windows cookies cannot be restored by Android WebView.",Modifier.padding(14.dp))
                                if(preview.optInt("missing_files")>0)Text("Missing downloaded files: "+preview.optInt("missing_files"),Modifier.padding(14.dp))
                            }
                        }
                        ChromeSection("Choose data"){
                            Row(Modifier.fillMaxWidth().padding(horizontal=12.dp),horizontalArrangement=Arrangement.SpaceBetween){
                                TextButton(enabled=!backupBusy,onClick={backupChoices.keys.toList().forEach{key->backupChoices[key]=preview==null||preview.getJSONArray("sections").let{a->(0 until a.length()).any{a.getString(it)==key}}}}){Text("Select all")}
                                TextButton(enabled=!backupBusy,onClick={backupChoices.keys.toList().forEach{backupChoices[it]=false}}){Text("Clear")}
                            }
                            backupSections.forEach{(key,label)->
                                val available=preview==null||preview.getJSONArray("sections").let{a->(0 until a.length()).any{a.getString(it)==key}}
                                Row(Modifier.fillMaxWidth().padding(horizontal=12.dp),verticalAlignment=Alignment.CenterVertically){
                                    Checkbox(checked=backupChoices[key]==true,enabled=!backupBusy&&available,onCheckedChange={checked->backupChoices[key]=checked;if(key=="files"&&checked)backupChoices["downloads"]=true;if(key=="downloads"&&!checked)backupChoices["files"]=false})
                                    Text(label,Modifier.weight(1f),style=MaterialTheme.typography.bodyMedium)
                                }
                            }
                        }
                        OutlinedTextField(backupPassword,{backupPassword=it},enabled=!backupBusy,label={Text("Backup password (8+ characters)")},visualTransformation=PasswordVisualTransformation(),singleLine=true,modifier=Modifier.fillMaxWidth())
                        if(preview==null){
                            Button(enabled=backupReady(),onClick={workspaceExport.launch("Mooncell-workspace.mcb")},modifier=Modifier.fillMaxWidth()){Text("Export encrypted backup")}
                            FilledTonalButton(enabled=backupReady(),onClick={workspaceImport.launch(arrayOf("*/*"))},modifier=Modifier.fillMaxWidth()){Text("Open backup & preview")}
                        }else{
                            ChromeToggle("Replace empty factory profile","Only select if the original default profile has no valuable site data. Existing profiles with database data are retained.",replaceEmpty){replaceEmpty=it}
                            Button(enabled=backupReady(),onClick={restoreWorkspace()},modifier=Modifier.fillMaxWidth()){Text("Restore selected data")}
                            TextButton(enabled=!backupBusy,onClick={clearWorkspacePreview();backupPassword=""}){Text("Cancel restore")}
                        }
                        Text("Portability limits",style=MaterialTheme.typography.titleMedium)
                        Text("Android WebView cookies, website storage, engine permissions and OS autofill cannot be exported safely. Mooncell vault logins are re-encrypted with a new device key. Website logins may need reauthentication. Downloads without files retain history only. Maximum encrypted file: 64 MiB; optional files: 12 MiB.",style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant)
                    }
                    "backup" -> {
                        Text("Transfer bookmarks, open page URLs and settings using a password-protected backup. Cookies, history and extensions are not included.")
                        OutlinedTextField(backupPassword,{backupPassword=it},label={Text("Backup password")},visualTransformation=PasswordVisualTransformation())
                        Button(enabled=!backupBusy&&backupPassword.length>=8,onClick={exportPicker.launch("Mooncell-profile.nbb")}){Text("Export")}
                        FilledTonalButton(enabled=!backupBusy&&backupPassword.length>=8,onClick={importPicker.launch(arrayOf("*/*"))}){Text("Import / merge")}
                    }
                    "subscriptions" -> {
                        Text("Built-in protection lists refresh daily when enabled. No website URLs are sent.")
                        ChromeToggle("uBlock & EasyList protection","Uses the advanced Rust filter engine",settings.optString("builtin_filters")=="true"){safe{setting("builtin_filters",it.toString())}}
                        builtinRows.forEach{row->Text(row.getString("name"),style=MaterialTheme.typography.titleSmall);Text(if(row.optLong("updated")==0L)"Not downloaded yet" else (row.optLong("bytes")/1024).toString()+" KB cached")}
                        Text("Custom subscriptions · up to three HTTPS lists, each 2 MiB.")
                        OutlinedTextField(subscriptionUrl,{subscriptionUrl=it},label={Text("HTTPS list URL")},singleLine=true)
                        Button(enabled=!subscriptionBusy&&subscriptionUrl.startsWith("https://"),onClick={safe{updateSubscriptions(subscriptionUrl,true)}}){Text("Add / refresh list")}
                        FilledTonalButton(enabled=!subscriptionBusy,onClick={safe{updateSubscriptions(null,true)}}){Text("Refresh all")}
                        subscriptionRows.forEach{row->Text(row.getString("url"),style=MaterialTheme.typography.labelMedium);Text((row.optLong("bytes")/1024).toString()+" KB");TextButton(enabled=!subscriptionBusy,onClick={safe{NativeCore.call("filter_subscription_remove","profile" to profile,"url" to row.getString("url"));updateBlocker();subscriptions()}}){Text("Remove")}}
                        if(subscriptionBusy)LinearProgressIndicator(Modifier.fillMaxWidth())
                    }
                    "filters" -> {
                        Text("Hosts, ||domain^, URL paths, supported resource types, ##CSS selectors and #@# exceptions. Unsupported rules are skipped. Reload after 30 seconds to apply cosmetics.")
                        OutlinedTextField(entry,{entry=it},label={Text("Filter rules")},modifier=Modifier.fillMaxWidth(),minLines=5,maxLines=12)
                        FilledTonalButton(onClick={filterPicker.launch(arrayOf("*/*"))}){Text("Import filter file")}
                        Button(onClick={safe{val result=NativeCore.call("filter_set","profile" to profile,"rules" to entry) as JSONObject;updateBlocker();notifyUser("Saved; skipped "+result.optInt("skipped")+" unsupported rules");panel="settingsPrivacy";entry=""}}){Text("Save rules")}
                    }
                    "downloads" -> DownloadManagerPage()
                    else -> {
                        if(panel=="history") TextButton(onClick={safe{NativeCore.call("clear_history","profile" to profile);openRecords("history")}}){Text("Clear history")}
                        if(records.isNotEmpty())Surface(shape=RoundedCornerShape(24.dp),color=MaterialTheme.colorScheme.surfaceContainer){
                            Column{
                                records.forEach { item ->
                                    Row(verticalAlignment=Alignment.CenterVertically){
                                        Column(Modifier.weight(1f)){ChromeRow(item.getString("title").ifBlank{item.getString("url")},item.getString("url"),if(panel=="bookmarks")"bookmarks" else "history"){navigate(item.getString("url"))}}
                                        if(panel=="bookmarks")ChromeButton("delete","Remove bookmark",{safe{NativeCore.call("remove_bookmark","profile" to profile,"id" to item.getLong("id"));openRecords("bookmarks")}})
                                    }
                                }
                            }
                        }
                        if(records.isEmpty()) Text("Nothing here yet.")
                    }
                }
    }

    private fun downloadSetting(key:String,value:String){
        NativeCore.call("set_setting","profile" to profile,"key" to key,"value" to value);settings=NativeCore.call("settings","profile" to profile) as JSONObject
    }
    @Composable private fun DownloadControls(){
        val connections=settings.optString("download_connections","4")
        val cap=settings.optString("download_limit_kib","0")
        var custom by remember(profile,cap){mutableStateOf(cap)}
        Text("Maximum connections per public download",style=MaterialTheme.typography.titleSmall)
        Row(horizontalArrangement=Arrangement.spacedBy(5.dp)){
            (1..4).forEach{n->FilterChip(connections==n.toString(),{safe{downloadSetting("download_connections",n.toString())}},label={Text(n.toString())})}
        }
        Text("Speed limit per managed download",style=MaterialTheme.typography.titleSmall)
        Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(5.dp)){
            listOf("0" to "Unlimited","256" to "256 KiB/s","1024" to "1 MiB/s","5120" to "5 MiB/s").forEach{(value,label)->
                FilterChip(cap==value,{safe{downloadSetting("download_limit_kib",value)}},label={Text(label)})
            }
        }
        Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(6.dp)){
            OutlinedTextField(custom,{custom=it.filter(Char::isDigit).take(6)},label={Text("Custom KiB/s (0 = unlimited)")},singleLine=true,modifier=Modifier.weight(1f))
            TextButton(enabled=custom.toLongOrNull()?.let{it in 0L..102400L}==true,onClick={safe{downloadSetting("download_limit_kib",custom.toLong().toString())}}){Text("Save")}
        }
        Text("Applies to new or resumed managed transfers. Capped transfers use one connection; private and authenticated transfers remain single-stream.",style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant)
    }

    @Composable private fun DownloadPromptDialog(prompt:DownloadPrompt){
        var url by remember(prompt){mutableStateOf(prompt.url)}
        var name by remember(prompt){mutableStateOf(prompt.name)}
        var editedName by remember(prompt){mutableStateOf(false)}
        var result by remember(prompt){mutableStateOf<Downloads.Probe?>(null)}
        var checking by remember(prompt){mutableStateOf(false)}
        var checkedUrl by remember(prompt){mutableStateOf("")}
        var message by remember(prompt){mutableStateOf("")}
        var advanced by remember(prompt){mutableStateOf(false)}
        val scope=rememberCoroutineScope()
        val unchanged=url.trim()==prompt.url
        val metadata=result.takeIf{checkedUrl==url.trim()}
        val length=metadata?.size?:if(unchanged)prompt.size else 0L
        val mime=metadata?.mime?:if(unchanged)prompt.mime else ""
        val server=Downloads.host(metadata?.url?:url)
        fun change(value:String){url=value;message="";result=null;if(!editedName)name=if(value.trim()==prompt.url)prompt.name else if(Downloads.validLink(value.trim()))Downloads.fileName(value.trim(),null,null)else ""}
        AlertDialog(onDismissRequest={downloadPrompt=null},shape=RoundedCornerShape(30.dp),
            icon={Icon(chromeIcon("downloads"),null)},title={Text("Download file")},
            text={Column(Modifier.heightIn(max=460.dp).verticalScroll(rememberScrollState()),verticalArrangement=Arrangement.spacedBy(8.dp)){
                OutlinedTextField(url,{change(it)},label={Text("Direct download link")},modifier=Modifier.fillMaxWidth(),minLines=2,maxLines=3)
                Row(horizontalArrangement=Arrangement.spacedBy(4.dp)){
                    TextButton(enabled=url.isNotBlank(),onClick={copyDownloadLink(url)}){Text("Copy")}
                    TextButton(onClick={change(pastedLink().trim())}){Text("Paste")}
                    TextButton(enabled=Downloads.validLink(url.trim())&&!checking,onClick={
                        val value=url.trim();if(settings.optString("https_only")=="true"&&!value.startsWith("https://")){message="HTTPS-only navigation is enabled";return@TextButton};checking=true;message=""
                        scope.launch{try{val info=withContext(Dispatchers.IO){Downloads.probe(value)};if(url.trim()==value){result=info;checkedUrl=value;if(!editedName&&!unchanged)name=info.name}}
                        catch(e:kotlinx.coroutines.CancellationException){throw e}
                        catch(e:Exception){if(url.trim()==value)message=e.message?:"Size unavailable"}finally{checking=false}}
                    }){Text(if(checking)"Checking…" else "Check size")}
                }
                OutlinedTextField(name,{name=it;editedName=true},label={Text("File name")},singleLine=true,modifier=Modifier.fillMaxWidth())
                Surface(shape=RoundedCornerShape(20.dp),color=MaterialTheme.colorScheme.surfaceContainerHigh,modifier=Modifier.fillMaxWidth()){
                    Column(Modifier.padding(12.dp),verticalArrangement=Arrangement.spacedBy(4.dp)){
                        Text("Size: "+if(length>0)android.text.format.Formatter.formatFileSize(this@MainActivity,length) else "Unknown until server responds")
                        Text("Server: "+server)
                        if(mime.isNotBlank())Text("Type: "+mime,style=MaterialTheme.typography.bodySmall)
                        metadata?.server?.takeIf{it.isNotBlank()}?.let{Text("Server software: "+it,style=MaterialTheme.typography.bodySmall)}
                    }
                }
                if(message.isNotBlank())Text(message,style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.error)
                if(prompt.authenticated&&!unchanged)Text("Edited links use a new public request without website cookies.",style=MaterialTheme.typography.bodySmall)
                TextButton(onClick={advanced=!advanced}){Text(if(advanced)"Hide transfer settings" else "Transfer settings")}
                AnimatedVisibility(advanced){Column(verticalArrangement=Arrangement.spacedBy(5.dp)){DownloadControls()}}
            }},
            confirmButton={Button(enabled=Downloads.validLink(url.trim())&&name.isNotBlank()&&(settings.optString("https_only")!="true"||url.trim().startsWith("https://")),onClick={
                val value=url.trim();val filename=if(!prompt.authenticated||editedName||!unchanged&&name.isNotBlank())name else null
                downloadPrompt=null;prompt.accept(value,filename,length)
            }){Text("Download")}},dismissButton={TextButton(onClick={downloadPrompt=null}){Text("Cancel")}})
    }

    @Composable private fun DownloadManagerPage(){
        val privateMode=selected?.privateMode==true
        val owner=profile
        var query by remember(owner,privateMode){mutableStateOf("")}
        var category by remember(owner,privateMode){mutableStateOf("All")}
        var showOptions by remember(owner,privateMode){mutableStateOf(false)}
        var sort by remember(owner,privateMode){mutableStateOf("Newest")}
        var detail by remember(owner,privateMode){mutableStateOf<JSONObject?>(null)}
        var deleteTarget by remember(owner,privateMode){mutableStateOf<JSONObject?>(null)}
        var deleting by remember(owner,privateMode){mutableStateOf(false)}
        var deleteError by remember(owner,privateMode){mutableStateOf("")}
        val scope=rememberCoroutineScope()
        deleteTarget?.let{item->
            AlertDialog(onDismissRequest={if(!deleting)deleteTarget=null},shape=RoundedCornerShape(28.dp),
                icon={Icon(chromeIcon("delete"),null,tint=MaterialTheme.colorScheme.error)},title={Text("Permanently delete file?")},
                text={Column(verticalArrangement=Arrangement.spacedBy(8.dp)){
                    Text("Delete ${item.optString("name")} from this device and remove its download record? This cannot be undone.")
                    if(deleteError.isNotBlank())Text(deleteError,color=MaterialTheme.colorScheme.error)
                }},
                confirmButton={Button(enabled=!deleting,colors=ButtonDefaults.buttonColors(containerColor=MaterialTheme.colorScheme.error,contentColor=MaterialTheme.colorScheme.onError),onClick={
                    deleting=true;deleteError=""
                    scope.launch{
                        try{
                            withContext(Dispatchers.IO){Downloads.deleteCompleted(this@MainActivity,owner,privateMode,item.getLong("id"),item.getString("path"))}
                            records=withContext(Dispatchers.IO){Downloads.list(owner,privateMode)}
                            deleteTarget=null;notifyUser("File deleted")
                        }catch(e:kotlinx.coroutines.CancellationException){throw e}
                        catch(e:Exception){deleteError=e.message?:"Could not delete file"}
                        finally{deleting=false}
                    }
                }){Text(if(deleting)"Deleting…" else "Delete permanently")}},dismissButton={TextButton(enabled=!deleting,onClick={deleteTarget=null}){Text("Cancel")}})
        }
        val rates=remember(owner,privateMode){mutableStateMapOf<Long,Long>()}
        LaunchedEffect(owner,privateMode){
            val previous=mutableMapOf<Long,Long>();var timestamp=android.os.SystemClock.elapsedRealtime()
            while(true){
                val fresh=try{withContext(Dispatchers.IO){Downloads.list(owner,privateMode)}}catch(e:kotlinx.coroutines.CancellationException){throw e}catch(_:Exception){null}
                if(fresh!=null){
                    val now=android.os.SystemClock.elapsedRealtime();val elapsed=(now-timestamp).coerceAtLeast(1)
                    fresh.forEach{row->
                        val id=row.getLong("id");val got=row.optLong("received")
                        val rate=if(row.optString("status")=="In progress"&&previous.containsKey(id)){
                            val instant=(got-previous.getValue(id)).coerceAtLeast(0)*1000.0/elapsed
                            val old=rates[id]?:0L
                            val weight=1.0-kotlin.math.exp(-elapsed/3200.0)
                            (old+(instant-old)*weight).toLong()
                        } else 0L
                        if(rates[id]!=rate)rates[id]=rate
                        previous[id]=got
                    }
                    previous.keys.retainAll(fresh.map{it.getLong("id")}.toSet());rates.keys.filter{it !in previous}.forEach{rates.remove(it)};timestamp=now
                    if(fresh.map{it.toString()}!=records.map{it.toString()})records=fresh
                }
                delay(if(Downloads.active())850L else 2000L)
            }
        }
        fun size(bytes:Long)=android.text.format.Formatter.formatFileSize(this@MainActivity,bytes)
        val activeRows=records.filter{it.optString("status") in listOf("In progress","Queued")}
        val running=activeRows.count{it.optString("status")=="In progress"}
        val pending=activeRows.size-running
        val completed=records.count{it.optString("status")=="Completed"}
        val rate=activeRows.sumOf{rates[it.optLong("id")]?:0L}
        Surface(shape=RoundedCornerShape(26.dp),color=MaterialTheme.colorScheme.primaryContainer,modifier=Modifier.fillMaxWidth()){
            Column(Modifier.padding(16.dp),verticalArrangement=Arrangement.spacedBy(8.dp)){
                Row(verticalAlignment=Alignment.CenterVertically){
                    Column(Modifier.weight(1f)){
                        Text(if(privateMode)"Private downloads" else profileName,style=MaterialTheme.typography.titleMedium)
                        Text(size(rate)+"/s",style=MaterialTheme.typography.headlineMedium,fontWeight=FontWeight.Bold)
                        Text("$running active · $pending queued · $completed completed",style=MaterialTheme.typography.bodyMedium)
                    }
                    ChromeButton("settings","Download settings",{showOptions=!showOptions})
                    ChromeButton("add","Add direct download",{manualDownloadPrompt(owner,privateMode)})
                }
                Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(6.dp)){
                    FilledTonalButton(enabled=activeRows.any{it.optBoolean("can_resume")&&it.optString("status")=="In progress"},onClick={Downloads.pauseProfile(activeRows.filter{it.optBoolean("can_resume")}.map{it.getLong("id")})}){Text("Pause resumable")}
                    FilledTonalButton(enabled=records.any{it.optBoolean("can_resume")&&it.optString("status") in listOf("Paused","Interrupted","Failed")},onClick={safe{
                        records.filter{it.optBoolean("can_resume")&&it.optString("status") in listOf("Paused","Interrupted","Failed")}.forEach{item->Downloads.resume(this@MainActivity,owner,item.getLong("id")){}}
                    }}){Text("Resume all")}
                }
            }
        }
        AnimatedVisibility(showOptions){Column(verticalArrangement=Arrangement.spacedBy(8.dp)){DownloadControls()}}
        detail?.let{saved->
            val item=records.firstOrNull{it.optLong("id")==saved.optLong("id")}?:saved
            val source=item.optString("source");val finalUrl=item.optString("final_url")
            AlertDialog(onDismissRequest={detail=null},shape=RoundedCornerShape(28.dp),title={Text("Download details")},text={
                Column(Modifier.heightIn(max=440.dp).verticalScroll(rememberScrollState()),verticalArrangement=Arrangement.spacedBy(8.dp)){
                    Text(item.optString("name"),style=MaterialTheme.typography.titleMedium)
                    Text("Size: "+if(item.optLong("total")>0)size(item.optLong("total"))else "Unknown")
                    Text("Server: "+Downloads.host(finalUrl.ifBlank{source}))
                    Text("Type: "+item.optString("mime").ifBlank{"Unknown"})
                    item.optString("server").takeIf{it.isNotBlank()}?.let{Text("Server software: "+it)}
                    if(source.isNotBlank()){OutlinedTextField(source,{},readOnly=true,label={Text("Original direct link")},modifier=Modifier.fillMaxWidth(),maxLines=4);TextButton(onClick={copyDownloadLink(source)}){Text("Copy link")}}
                    if(finalUrl.isNotBlank()&&finalUrl!=source){OutlinedTextField(finalUrl,{},readOnly=true,label={Text("Final redirected link")},modifier=Modifier.fillMaxWidth(),maxLines=4);TextButton(onClick={copyDownloadLink(finalUrl)}){Text("Copy final link")}}
                    if(source.isBlank())Text("Link not recorded for this older download.")
                    if(item.optInt("connections")>0)Text("Connection limit: ${item.optInt("connections")} · Speed limit: "+if(item.optLong("limit_kib")>0)"${item.optLong("limit_kib")} KiB/s" else "Unlimited")
                    Text("Location: "+item.optString("path").let{if(DownloadDestination.contentUri(it)!=null)"Downloads" else it})
                    Text("Editing or retrying a link creates a new public download; existing files and partial data are kept.",style=MaterialTheme.typography.bodySmall)
                }
            },confirmButton={TextButton(onClick={detail=null;manualDownloadPrompt(owner,privateMode,source,item.optString("name"),item.optLong("total"))}){Text("Edit / retry link")}},dismissButton={TextButton(onClick={detail=null}){Text("Close")}})
        }
        OutlinedTextField(query,{query=it},label={Text("Find downloads")},singleLine=true,modifier=Modifier.fillMaxWidth(),leadingIcon={Icon(chromeIcon("search"),null)})
        Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(6.dp)){
            listOf("All","Active","Paused","Completed","Failed").forEach{filter->FilterChip(category==filter,{category=filter},label={Text(filter)})}
        }
        Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(6.dp)){
            listOf("Newest","Name","Size","Status").forEach{value->FilterChip(sort==value,{sort=value},label={Text(value)})}
        }
        val shown=records.filter{item->
            val state=item.optString("status")
            (query.isBlank()||item.optString("name").contains(query,true)||item.optString("source").contains(query,true)||item.optString("final_url").contains(query,true))&&when(category){
                "Active"->state in listOf("In progress","Queued")
                "Paused"->state in listOf("Paused","Interrupted")
                "Completed"->state=="Completed"
                "Failed"->state in listOf("Failed","Cancelled")
                else->true
            }
        }
        val sorted=when(sort){"Name"->shown.sortedBy{it.optString("name").lowercase()};"Size"->shown.sortedByDescending{it.optLong("total")};"Status"->shown.sortedBy{it.optString("status")};else->shown.sortedByDescending{if(privateMode)-it.optLong("id") else it.optLong("id")}}
        if(sorted.isEmpty())Text("No matching downloads",style=MaterialTheme.typography.bodyMedium)
        sorted.forEach{item->key(item.getLong("id")){
            val id=item.getLong("id");val state=item.optString("status");val received=item.optLong("received");val total=item.optLong("total");val speed=rates[id]?:0L
            val progress=if(total>0)(received.toFloat()/total).coerceIn(0f,1f) else 0f
            Surface(shape=RoundedCornerShape(22.dp),color=MaterialTheme.colorScheme.surfaceContainer,modifier=Modifier.fillMaxWidth().animateContentSize()){
                Column(Modifier.padding(14.dp),verticalArrangement=Arrangement.spacedBy(6.dp)){
                    Row(verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(9.dp)){
                        Icon(chromeIcon(if(state=="Completed")"check" else "downloads"),null,tint=MaterialTheme.colorScheme.primary)
                        Text(item.optString("name"),style=MaterialTheme.typography.titleMedium,modifier=Modifier.weight(1f),maxLines=2,overflow=TextOverflow.Ellipsis)
                        if(total>0)Text("${(progress*100).toInt()}%",style=MaterialTheme.typography.labelMedium)
                    }
                    Text(state+" · "+size(received)+(if(total>0)" / "+size(total) else " / Unknown size"),style=MaterialTheme.typography.bodySmall)
                    val source=item.optString("source");val host=Downloads.host(item.optString("final_url").ifBlank{source})
                    if(source.isNotBlank())Text(host,style=MaterialTheme.typography.labelMedium,color=MaterialTheme.colorScheme.onSurfaceVariant)
                    if(state=="In progress"){
                        if(total>0)LinearProgressIndicator(progress={progress},modifier=Modifier.fillMaxWidth()) else LinearProgressIndicator(Modifier.fillMaxWidth())
                        val eta=if(speed>0&&total>received)(total-received)/speed else -1
                        Text(size(speed)+"/s"+(if(eta>=0)" · ${eta/60}m ${eta%60}s left" else ""),style=MaterialTheme.typography.labelMedium,color=MaterialTheme.colorScheme.primary)
                    }
                    if(state=="Paused"&&total>0)LinearProgressIndicator(progress={progress},modifier=Modifier.fillMaxWidth())
                    Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(4.dp)){
                        TextButton(onClick={detail=item}){Text("Details")}
                        if(source.isNotBlank())TextButton(onClick={copyDownloadLink(source)}){Text("Copy link")}
                        if(state in listOf("In progress","Queued"))TextButton(onClick={Downloads.cancel(id)}){Text("Cancel")}
                        if(item.optBoolean("can_resume")&&state=="In progress")TextButton(onClick={Downloads.pause(id)}){Text("Pause")}
                        if(item.optBoolean("can_resume")&&state in listOf("Paused","Interrupted","Failed"))TextButton(onClick={safe{Downloads.resume(this@MainActivity,owner,id){}}}){Text("Resume")}
                        if(state=="Completed"){
                            TextButton(onClick={safe{Downloads.open(this@MainActivity,item.getString("path"))}}){Text("Open")}
                            TextButton(onClick={safe{saveDownload(item)}}){Text("Save")}
                            TextButton(onClick={safe{Downloads.share(this@MainActivity,item.getString("path"))}}){Text("Share")}
                        }
                        if(!privateMode&&state !in listOf("In progress","Queued","Completed"))TextButton(onClick={safe{Downloads.remove(this@MainActivity,owner,id);openRecords("downloads")}}){Text("Remove record")}
                    }
                    if(state=="Completed")Row(Modifier.fillMaxWidth(),horizontalArrangement=Arrangement.SpaceBetween,verticalAlignment=Alignment.CenterVertically){
                        TextButton(enabled=!deleting,onClick={deleteError="";deleteTarget=item},colors=ButtonDefaults.textButtonColors(contentColor=MaterialTheme.colorScheme.error)){
                            Icon(chromeIcon("delete"),null,Modifier.size(18.dp));Spacer(Modifier.width(6.dp));Text("Delete")
                        }
                        if(!privateMode)TextButton(onClick={safe{Downloads.remove(this@MainActivity,owner,id);openRecords("downloads")}}){Text("Remove record only")}
                    }
                }
            }
        }}
    }

    @OptIn(ExperimentalMaterial3Api::class)
    // The strip is driven by durable workspace order, not the current profile's
    // local tabs. Live sessions supply fresh captions without database polling.
    @Composable private fun GlobalTabStrip(){
        val live=liveByKey
        val rows=globalTabRows+tabs.filter{it.privateMode}.map{
            JSONObject().put("id",it.id).put("profile",it.owner).put("private",true)
        }
        val state=rememberLazyListState()
        val currentId=selected?.id
        val currentOwner=profile
        LaunchedEffect(currentOwner,currentId,rows.size){
            val index=rows.indexOfFirst{it.getLong("profile")==currentOwner&&it.getLong("id")==currentId}
            if(index>=0&&state.layoutInfo.visibleItemsInfo.none{it.index==index})if(uiMotion(chromeOptions)==0)state.scrollToItem(index)else state.animateScrollToItem(index)
        }
        Row(Modifier.fillMaxWidth().padding(horizontal=4.dp,vertical=4.dp).mooncellEnter(Unit),verticalAlignment=Alignment.CenterVertically){
            ChromeButton("profile","Manage profiles",{refreshProfiles();panel="profiles"},modifier=Modifier.size(42.dp))
            LazyRow(state=state,modifier=Modifier.weight(1f).heightIn(min=48.dp).selectableGroup(),horizontalArrangement=Arrangement.spacedBy(4.dp),verticalAlignment=Alignment.CenterVertically,contentPadding=PaddingValues(horizontal=2.dp)){
                items(rows,key={row->"${row.getLong("profile")}:${row.getLong("id")}:${row.optBoolean("private")}"}){row->
                    val owner=row.getLong("profile")
                    val id=row.getLong("id")
                    val privateMode=row.optBoolean("private")
                    val tab=live[owner to id]
                    val name=profiles.firstOrNull{it.id==owner}?.name?:row.optString("profile_name","Profile")
                    val url=tab?.pendingUrl?:tab?.url?:row.optString("url","about:blank")
                    val title=tab?.security?.takeIf{it.isNotBlank()}?:(tab?.title?:row.optString("title")).ifBlank{if(url=="about:blank")"Start page" else url}
                    val active=owner==currentOwner&&id==currentId
                    val identity=customization.optJSONObject("identities")?.optJSONObject(owner.toString());val mark=identity?.optString("icon").orEmpty();val badge=uiColor(identity?.optString("accent").orEmpty())
                    val label=(if(mark.isNotBlank())"$mark " else "")+name+if(privateMode)" · Private" else ""
                    val color by animateColorAsState(if(active)badge?:MaterialTheme.colorScheme.secondaryContainer else MaterialTheme.colorScheme.surfaceContainer,tween(uiDuration(150,chromeOptions)),label="active tab")
                    val foreground=if(active&&badge!=null)uiContrast(badge) else if(active)MaterialTheme.colorScheme.onSecondaryContainer else MaterialTheme.colorScheme.onSurface
                    Surface(shape=RoundedCornerShape(15.dp),color=color,modifier=Modifier.widthIn(min=if(chromeOptions.ui("tab_style")=="compact")64.dp else 84.dp,max=if(chromeOptions.ui("tab_style")=="expanded")200.dp else 132.dp).heightIn(min=46.dp).selectable(selected=active,onClick={if(!active)safe{selectOverview(row)}},role=Role.Tab).semantics{contentDescription=(if(active)"Active tab, " else "Tab, ")+label+", "+title}){
                        Column(Modifier.padding(horizontal=10.dp,vertical=5.dp),verticalArrangement=Arrangement.Center){
                            if(chromeOptions.on("favicons",false))tab?.session?.favicon?.let{Image(it.asImageBitmap(),"Website favicon",Modifier.size(16.dp))}
                            if(chromeOptions.on("profile_labels")||privateMode)Text(label,style=MaterialTheme.typography.labelLarge,color=foreground,fontWeight=if(active)FontWeight.SemiBold else FontWeight.Normal,maxLines=1,overflow=TextOverflow.Ellipsis)
                            if(chromeOptions.on("tab_titles")||!chromeOptions.on("profile_labels"))Text(title,style=MaterialTheme.typography.labelSmall,color=if(active)foreground else MaterialTheme.colorScheme.onSurfaceVariant,maxLines=1,overflow=TextOverflow.Ellipsis)
                        }
                    }
                }
            }
            ChromeButton("reorder","All tabs",{safe{showOverview()}},modifier=Modifier.size(42.dp))
            ChromeButton("add","New tab",{safe{requestNewTab()}},modifier=Modifier.size(42.dp))
        }
    }

    @OptIn(ExperimentalMaterial3Api::class)
    @Composable private fun Browser() {
        BackHandler { if(switching||backupBusy)return@BackHandler; if(panel.isNotEmpty())dismissPanel() else if(overview)overview=false else if(selected?.back==true)selected?.session?.goBack() else finish() }
        LaunchedEffect(panel){if(panel.isEmpty())settingsContext=false}
        val fullPanel=panel.isNotEmpty()&&panel!="menu"&&panel!="pageTools"&&panel!="chooseProfile"&&panel!="homepage"&&panel!="tabmeta"
        val covered=fullPanel||overview
        val transition=remember{Animatable(0f)}
        LaunchedEffect(profile,selected?.id){toolbarHidden=false;transition.snapTo(if(uiMotion(chromeOptions)==0)0f else .14f);transition.animateTo(0f,tween(uiDuration(190,chromeOptions)))}
        val focusManager=LocalFocusManager.current
        LaunchedEffect(covered){if(covered)focusManager.clearFocus()}
        Surface(Modifier.fillMaxSize(),color=MaterialTheme.colorScheme.surface){
          Box(Modifier.fillMaxSize()){
            Column(Modifier.fillMaxSize().then(if(covered)Modifier.clearAndSetSemantics{} else Modifier).windowInsetsPadding(WindowInsets.safeDrawing)){
                if(chromeOptions.on("strip_visible")&&chromeOptions.ui("strip_position","top")=="top")GlobalTabStrip()
                if(toolbarPosition()=="top"&&!toolbarHidden)AddressBar()
                AnimatedVisibility(selected?.loading==true,enter=fadeIn(tween(uiDuration(120,chromeOptions))),exit=fadeOut(tween(uiDuration(160,chromeOptions)))){LinearProgressIndicator(Modifier.fillMaxWidth())}
                Box(Modifier.weight(1f).fillMaxWidth()){
                    val tab=selected
                    // Retained pages stay attached to one host across profile changes.
                    // Only the selected page is visible and touchable.
                    val retained=retainedViews
                    val current=if(covered||(tab?.url=="about:blank"&&tab?.pendingUrl==null))null else tab?.session
                    AndroidView(factory={FrameLayout(this@MainActivity)},modifier=Modifier.fillMaxSize(),update={host->
                        for(i in host.childCount-1 downTo 0){val child=host.getChildAt(i);if(retained.none{it===child})host.removeViewAt(i)}
                        retained.forEach{view->
                            if(view.parent!==host){(view.parent as? ViewGroup)?.removeView(view);host.addView(view,FrameLayout.LayoutParams(-1,-1))}
                            val visibility=if(view===current)android.view.View.VISIBLE else android.view.View.INVISIBLE
                            if(view.visibility!=visibility)view.visibility=visibility
                        }
                    },onRelease={it.removeAllViews()})
                    val target=tab?.pendingUrl?:tab?.url
                    if(target=="about:blank"){if(!covered)StartPage()}
                    else if(tab!=null&&tab.session==null){
                        Column(Modifier.align(Alignment.Center).padding(20.dp),horizontalAlignment=Alignment.CenterHorizontally){
                            Text(providerError.ifBlank{"Page is not loaded."})
                            Button(onClick={checkedProvider=false;providerError="";safe{select(tab)}}){Text("Retry")}
                        }
                    }else if(tab!=null&&!tab.hasPaint&&!covered){
                        val preview=rememberPreview(profile,tab.id,target.orEmpty(),tab.privateMode)
                        Surface(Modifier.fillMaxSize().pointerInput(Unit){
                            awaitPointerEventScope{while(true){awaitPointerEvent().changes.forEach{it.consume()}}}
                        },color=MaterialTheme.colorScheme.surface){
                            Box(Modifier.fillMaxSize(),contentAlignment=Alignment.Center){
                                if(preview!=null){
                                    Image(preview.asImageBitmap(),contentDescription="Last rendered page, loading",modifier=Modifier.fillMaxSize(),contentScale=ContentScale.Fit)
                                    Surface(Modifier.align(Alignment.TopCenter).padding(10.dp),shape=RoundedCornerShape(20.dp),color=MaterialTheme.colorScheme.surfaceContainerHigh){
                                        Text("Restoring page…",style=MaterialTheme.typography.labelMedium,modifier=Modifier.padding(horizontal=12.dp,vertical=6.dp))
                                    }
                                }else Text("Loading page…",style=MaterialTheme.typography.bodyMedium,color=MaterialTheme.colorScheme.onSurfaceVariant)
                            }
                        }
                    }
                    if(!covered){
                        if(toolbarHidden)FilledTonalButton(onClick={toolbarHidden=false},modifier=Modifier.align(Alignment.BottomEnd).padding(6.dp)){Text("Show toolbar")}
                        Box(Modifier.matchParentSize().graphicsLayer{alpha=transition.value}.background(MaterialTheme.colorScheme.surface))
                    }
                }
                if(toolbarPosition()!="top"&&!toolbarHidden)AddressBar()
                if(chromeOptions.on("strip_visible")&&chromeOptions.ui("strip_position")=="bottom")GlobalTabStrip()
            }
            if(covered)Surface(Modifier.fillMaxSize(),color=MaterialTheme.colorScheme.surface){
                if(fullPanel)Column(Modifier.fillMaxSize().windowInsetsPadding(WindowInsets.safeDrawing)){
                    Row(Modifier.fillMaxWidth().padding(horizontal=8.dp,vertical=8.dp).mooncellEnter(panel),verticalAlignment=Alignment.CenterVertically){
                        ChromeButton("back","Back",{dismissPanel()},enabled=!backupBusy)
                        Text(panelTitle(),style=MaterialTheme.typography.headlineSmall,fontWeight=FontWeight.SemiBold,modifier=Modifier.weight(1f).padding(start=6.dp))
                        ChromeButton("close","Close page",{clearWorkspacePreview();panel="";settingsContext=false;entry="";backupPassword="";remoteToken=""},enabled=!backupBusy)
                    }
                    key(panel){val panelScroll=rememberScrollState();Column(Modifier.fillMaxSize().verticalScroll(panelScroll).padding(horizontal=16.dp,vertical=10.dp).mooncellEnter(panel),verticalArrangement=Arrangement.spacedBy(18.dp)){PanelContent(panelScroll);Spacer(Modifier.height(12.dp))}}
                }else TabOverview()
            }
          }
        }
        if(panel=="menu"||panel=="pageTools")BrowserMenu(panel=="pageTools")
        if(panel=="chooseProfile"){
            ModalBottomSheet(onDismissRequest={panel=""},containerColor=MaterialTheme.colorScheme.surface,shape=RoundedCornerShape(topStart=32.dp,topEnd=32.dp)){
                Column(Modifier.fillMaxWidth().heightIn(max=520.dp).verticalScroll(rememberScrollState()).padding(horizontal=16.dp).padding(bottom=24.dp),verticalArrangement=Arrangement.spacedBy(10.dp)){
                    Text("Open tab in",style=MaterialTheme.typography.headlineSmall,modifier=Modifier.padding(8.dp))
                    Surface(shape=RoundedCornerShape(24.dp),color=MaterialTheme.colorScheme.surfaceContainer){Column{PanelContent()}}
                }
            }
        }
        downloadPrompt?.let{DownloadPromptDialog(it)}
        browserPrompt?.let{prompt->
            AlertDialog(onDismissRequest={browserPrompt=null;prompt.deny()},shape=RoundedCornerShape(30.dp),
                icon={Icon(chromeIcon(if(prompt.positive=="Delete"||prompt.positive=="Clear")"delete" else if(prompt.positive=="Download")"downloads" else "privacy"),null)},
                title={Text(prompt.title,style=MaterialTheme.typography.headlineSmall)},
                text={Text(prompt.message,style=MaterialTheme.typography.bodyMedium)},
                confirmButton={Button(onClick={browserPrompt=null;prompt.accept()}){Text(prompt.positive)}},
                dismissButton={TextButton(onClick={browserPrompt=null;prompt.deny()}){Text(prompt.negative)}})
        }
        if(panel in listOf("homepage","tabmeta"))AlertDialog(onDismissRequest={dismissPanel()},shape=RoundedCornerShape(30.dp),title={Text(panelTitle())},text={Column(verticalArrangement=Arrangement.spacedBy(8.dp)){PanelContent()}},confirmButton={TextButton(onClick={dismissPanel()}){Text("Done")}})
    }
}
