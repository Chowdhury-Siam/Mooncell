@file:OptIn(androidx.compose.material3.ExperimentalMaterial3Api::class, androidx.compose.foundation.ExperimentalFoundationApi::class)

package com.mooncell

import android.content.Context
import android.graphics.Bitmap
import android.graphics.BitmapFactory
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.*
import androidx.compose.foundation.gestures.detectDragGesturesAfterLongPress
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.*
import androidx.compose.runtime.*
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.input.pointer.pointerInput
import androidx.compose.ui.platform.LocalClipboardManager
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.AnnotatedString
import androidx.compose.ui.unit.dp
import androidx.compose.ui.zIndex
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import org.json.JSONObject
import org.json.JSONArray
import kotlin.math.roundToInt

internal val LocalChromeOptions=compositionLocalOf{JSONObject()}
internal fun JSONObject.ui(key:String,fallback:String="")=optString(key,fallback)
internal fun JSONObject.on(key:String,default:Boolean=true)=optString(key,default.toString())=="true"
internal fun JSONObject.num(key:String,default:Int)=optString(key).toIntOrNull()?:default
internal fun JSONObject.order(key:String, defaults:List<String>):List<String> =
    if(!has(key)||optString(key)=="default")defaults else optString(key).split(',').filter{it.isNotBlank()}
internal fun uiColor(value:String):Color?=if(value.matches(Regex("#[0-9a-fA-F]{6}")))Color(android.graphics.Color.parseColor(value))else null
internal fun uiContrast(color:Color)=if(0.299*color.red+0.587*color.green+0.114*color.blue>0.55)Color.Black else Color.White
internal fun uiLabel(value:String)=value.replace('_',' ').replaceFirstChar{it.uppercase()}
internal fun JSONArray.strings()=(0 until length()).map{getString(it)}
internal fun JSONArray.objects()=(0 until length()).map{getJSONObject(it)}
internal fun JSONObject.copyUi()=JSONObject(toString())
internal fun JSONObject.withUi(key:String,value:String)=copyUi().put(key,value)
internal fun uiDefault(field:JSONObject)=field.getString("default")
internal fun uiMotion(options:JSONObject)=options.num("motion",100).coerceIn(0,150)
internal fun uiDuration(ms:Int,options:JSONObject)=if(uiMotion(options)==0)0 else (ms*100/uiMotion(options)).coerceIn(1,1000)
internal fun uiRadius(options:JSONObject)=options.num("radius",24).coerceIn(8,36).dp

private fun readWallpaper(ctx:Context,uri:android.net.Uri):String{
    val bounds=BitmapFactory.Options().apply{inJustDecodeBounds=true}
    ctx.contentResolver.openInputStream(uri)?.use{BitmapFactory.decodeStream(it,null,bounds)}?:Unit
    require(bounds.outWidth in 1..20000&&bounds.outHeight in 1..20000){"Unsupported image size"}
    var sample=1
    while(maxOf(bounds.outWidth,bounds.outHeight)/sample>900)sample*=2
    val bitmap=ctx.contentResolver.openInputStream(uri)?.use{BitmapFactory.decodeStream(it,null,BitmapFactory.Options().apply{inSampleSize=sample})}?:error("Cannot decode image")
    try{
        for(quality in listOf(85,65,45,25)){
            val out=java.io.ByteArrayOutputStream()
            bitmap.compress(Bitmap.CompressFormat.JPEG,quality,out)
            if(out.size()<=256*1024)return android.util.Base64.encodeToString(out.toByteArray(),android.util.Base64.NO_WRAP)
        }
        error("Image exceeds the portable wallpaper limit")
    }finally{bitmap.recycle()}
}
internal fun decodeWallpaper(value:String):Bitmap?=runCatching{
    if(value.isBlank()||value.length>350000)return null
    val data=android.util.Base64.decode(value,android.util.Base64.DEFAULT)
    val bounds=BitmapFactory.Options().apply{inJustDecodeBounds=true}
    BitmapFactory.decodeByteArray(data,0,data.size,bounds)
    if(bounds.outWidth !in 1..20000||bounds.outHeight !in 1..20000)return null
    var sample=1
    while(maxOf(bounds.outWidth,bounds.outHeight)/sample>1000)sample*=2
    BitmapFactory.decodeByteArray(data,0,data.size,BitmapFactory.Options().apply{inSampleSize=sample})
}.getOrNull()

@Composable internal fun CustomizationEditor(profile:Long, initial:JSONObject, onChange:(JSONObject)->Unit, notify:(String)->Unit){
    val context=LocalContext.current
    val clipboard=LocalClipboardManager.current
    val coroutine=rememberCoroutineScope()
    var document by remember(profile){mutableStateOf(initial.copyUi())}
    var scope by remember(profile){mutableStateOf(if(initial.optBoolean("inherit",true))"global" else "profile")}
    var draft by remember(profile){mutableStateOf(initial.getJSONObject(if(initial.optBoolean("inherit",true))"global" else "local").copyUi())}
    val fields=remember(initial){initial.getJSONArray("schema").objects()}
    var group by remember{mutableStateOf("Appearance")}
    var presetName by remember{mutableStateOf("")}
    var selectedPreset by remember{mutableStateOf("")}
    var portable by remember{mutableStateOf("")}
    var showPortable by remember{mutableStateOf(false)}
    var resetConfirm by remember{mutableStateOf(false)}
    fun set(key:String,value:String){draft=draft.withUi(key,value)}
    fun adopt(result:JSONObject){document=result;onChange(result)}
    fun perform(block:()->Unit){try{block()}catch(e:Exception){notify(e.message?:"Customization failed")}}
    fun apply(){
        val result=NativeCore.call("customization_save","profile" to profile,"scope" to scope,"values" to draft) as JSONObject
        adopt(result);draft=result.getJSONObject(if(scope=="global")"global" else "local").copyUi()
        notify("Customization applied")
    }
    fun savePresets(presets:JSONObject){adopt(NativeCore.call("customization_presets","profile" to profile,"presets" to presets) as JSONObject)}
    val wallpaperPicker=rememberLauncherForActivityResult(ActivityResultContracts.GetContent()){uri->
        if(uri!=null)coroutine.launch{try{set("wallpaper",withContext(Dispatchers.IO){readWallpaper(context,uri)})}catch(e:Exception){notify(e.message?:"Cannot read wallpaper")}}
    }
    val exportPicker=rememberLauncherForActivityResult(ActivityResultContracts.CreateDocument("application/json")){uri->
        if(uri!=null){val data=JSONObject().put("kind","MooncellCustomization/1").put("values",draft).toString()
            coroutine.launch{try{withContext(Dispatchers.IO){context.contentResolver.openOutputStream(uri)?.use{it.write(data.toByteArray(Charsets.UTF_8))}?:error("Cannot write preset")};notify("Preset exported")}catch(e:Exception){notify(e.message?:"Export failed")}}
        }
    }
    val importPicker=rememberLauncherForActivityResult(ActivityResultContracts.GetContent()){uri->
        if(uri!=null)coroutine.launch{try{portable=withContext(Dispatchers.IO){context.contentResolver.openInputStream(uri)?.bufferedReader()?.use{reader->val chars=CharArray(400001);var used=0;while(used<chars.size){val n=reader.read(chars,used,chars.size-used);if(n<0)break;used+=n};require(used<=400000){"Preset is too large"};String(chars,0,used)}?:error("Cannot read preset")};showPortable=true;group="Presets"}catch(e:Exception){notify(e.message?:"Import failed")}}
    }
    ChromeSection("Scope"){
        Column(Modifier.padding(12.dp),verticalArrangement=Arrangement.spacedBy(8.dp)){
            Row(horizontalArrangement=Arrangement.spacedBy(8.dp)){
                listOf("global","profile").forEach{value->FilterChip(selected=scope==value,onClick={scope=value;draft=document.getJSONObject(if(value=="global")"global" else "local").copyUi()},label={Text(if(value=="global")"Global" else "This profile")})}
            }
            ChromeToggle("Inherit global appearance","Only affects this profile",document.optBoolean("inherit",true)){value->perform{
                adopt(NativeCore.call("customization_inherit","profile" to profile,"inherit" to value) as JSONObject)
                scope=if(value)"global" else "profile";draft=document.getJSONObject(if(value)"global" else "local").copyUi()
            }}
            Text("Edit a preview, then apply. Global changes affect profiles that inherit them.",style=MaterialTheme.typography.bodySmall)
        }
    }
    val bg=uiColor(draft.ui("background")).takeIf{it!=null}?:if(draft.ui("theme")=="amoled")Color.Black else MaterialTheme.colorScheme.background
    val surf=uiColor(draft.ui("surface"))?:MaterialTheme.colorScheme.surfaceContainer
    val accent=if(draft.ui("color_mode")=="custom")uiColor(draft.ui("accent"))?:MaterialTheme.colorScheme.primary else MaterialTheme.colorScheme.primary
    Surface(shape=RoundedCornerShape(uiRadius(draft)),color=bg,modifier=Modifier.fillMaxWidth()){
        Column(Modifier.padding(12.dp),verticalArrangement=Arrangement.spacedBy(8.dp)){
            Text("Live preview",color=uiContrast(bg),style=MaterialTheme.typography.labelMedium)
            if(draft.on("strip_visible"))Row(horizontalArrangement=Arrangement.spacedBy(6.dp)){
                Surface(shape=RoundedCornerShape(uiRadius(draft)),color=accent){Text("Personal",Modifier.padding(8.dp),color=uiContrast(accent))}
                Surface(shape=RoundedCornerShape(uiRadius(draft)),color=surf){Text("Work",Modifier.padding(8.dp),color=uiContrast(surf))}
            }
            Surface(shape=RoundedCornerShape(if(draft.ui("address_style")=="flat")4.dp else uiRadius(draft)),color=surf){
                Row(Modifier.fillMaxWidth().padding(8.dp),verticalAlignment=Alignment.CenterVertically){
                    Icon(chromeIcon("search"),null,tint=uiContrast(surf));Text(" mooncell · Start page",Modifier.weight(1f),color=uiContrast(surf))
                    draft.order("toolbar_buttons",listOf("home","reload","menu")).take(4).forEach{Icon(chromeIcon(it),null,Modifier.padding(3.dp).size(18.dp),tint=uiContrast(surf))}
                }
            }
        }
    }
    Row(Modifier.fillMaxWidth().horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(6.dp)){
        (fields.map{it.getString("group")}.distinct()+"Presets").forEach{title->FilterChip(selected=group==title,onClick={group=title},label={Text(title)})}
    }
    if(group=="Presets"){
        ChromeSection("Saved presets"){
            Column(Modifier.padding(12.dp),verticalArrangement=Arrangement.spacedBy(10.dp)){
                val presets=document.getJSONObject("presets")
                presets.keys().asSequence().toList().forEach{name->
                    FilterChip(selected=selectedPreset==name,onClick={selectedPreset=name;presetName=name;draft=presets.getJSONObject(name).copyUi()},label={Text(name)})
                }
                OutlinedTextField(presetName,{presetName=it.take(48)},label={Text("Preset name")},singleLine=true,modifier=Modifier.fillMaxWidth())
                Button(onClick={perform{val next=presets.copyUi().put(presetName.trim(),draft);savePresets(next);selectedPreset=presetName.trim();notify("Preset saved")}},enabled=presetName.isNotBlank()){Text("Save draft as preset")}
                Row(horizontalArrangement=Arrangement.spacedBy(8.dp)){
                    TextButton(enabled=selectedPreset.isNotBlank()&&presetName.isNotBlank()&&selectedPreset!=presetName&&!presets.has(presetName),onClick={perform{val next=presets.copyUi();val value=next.getJSONObject(selectedPreset);next.remove(selectedPreset);next.put(presetName,value);savePresets(next);selectedPreset=presetName}}){Text("Rename")}
                    TextButton(enabled=selectedPreset.isNotBlank()&&presetName.isNotBlank()&&!presets.has(presetName),onClick={perform{savePresets(presets.copyUi().put(presetName,presets.getJSONObject(selectedPreset)));selectedPreset=presetName}}){Text("Duplicate")}
                    TextButton(enabled=selectedPreset.isNotBlank(),onClick={perform{val next=presets.copyUi();next.remove(selectedPreset);savePresets(next);selectedPreset=""}}){Text("Delete")}
                }
                Row(horizontalArrangement=Arrangement.spacedBy(8.dp)){
                    FilledTonalButton(onClick={portable=JSONObject().put("kind","MooncellCustomization/1").put("values",draft).toString();clipboard.setText(AnnotatedString(portable));notify("Preset JSON copied")}){Text("Export")}
                    FilledTonalButton(onClick={portable=clipboard.getText()?.text.orEmpty().take(400000);showPortable=true}){Text("Import")}
                }
                Row(horizontalArrangement=Arrangement.spacedBy(8.dp)){
                    TextButton(onClick={exportPicker.launch("Mooncell-customization.json")}){Text("Export file")}
                    TextButton(onClick={importPicker.launch("application/json")}){Text("Import file")}
                }
                if(showPortable){
                    OutlinedTextField(portable,{portable=it.take(400000)},label={Text("Portable preset JSON")},maxLines=4,modifier=Modifier.fillMaxWidth())
                    Button(onClick={perform{
                        val parsed=JSONObject(portable);require(parsed.optString("kind","MooncellCustomization/1")=="MooncellCustomization/1"){"Unsupported preset"}
                        val incoming=parsed.optJSONObject("values")?:parsed;val clean=JSONObject();fields.forEach{f->val k=f.getString("key");clean.put(k,incoming.optString(k,uiDefault(f)))}
                        draft=clean;showPortable=false;notify("Preset loaded into preview. Apply to save.")
                    }}){Text("Load preview")}
                }
                Text("Presets can include the wallpaper. Export contains customization only, never browsing data.",style=MaterialTheme.typography.bodySmall)
            }
        }
    }else{
        ChromeSection(group){
            fields.filter{it.getString("group")==group}.forEach{f->
                val key=f.getString("key");val label=f.getString("label");val value=draft.optString(key,uiDefault(f))
                if(key.startsWith("key_"))return@forEach
                when(f.getString("kind")){
                    "toggle"->ChromeToggle(label,"",value=="true"){set(key,it.toString())}
                    "choice"->Column(Modifier.fillMaxWidth().padding(12.dp)){
                        Text(label,style=MaterialTheme.typography.titleSmall)
                        Row(Modifier.horizontalScroll(rememberScrollState()),horizontalArrangement=Arrangement.spacedBy(6.dp)){
                            f.getJSONArray("choices").strings().forEach{item->FilterChip(selected=value==item,onClick={set(key,item)},label={Text(uiLabel(item))})}
                        }
                    }
                    "number"->Column(Modifier.fillMaxWidth().padding(horizontal=12.dp,vertical=6.dp)){
                        Text("$label: $value",style=MaterialTheme.typography.titleSmall)
                        val min=f.getInt("min");val max=f.getInt("max");val step=f.getInt("step")
                        Slider(value=(value.toIntOrNull()?:min).coerceIn(min,max).toFloat(),onValueChange={set(key,((it-min)/step).roundToInt().times(step).plus(min).coerceIn(min,max).toString())},valueRange=min.toFloat()..max.toFloat(),steps=((max-min)/step-1).coerceAtLeast(0))
                    }
                    "color","text"->OutlinedTextField(value,{set(key,it.take(if(f.getString("kind")=="color")7 else 16))},label={Text(label)},singleLine=true,modifier=Modifier.fillMaxWidth().padding(10.dp),supportingText={if(f.getString("kind")=="color")Text("Hex #RRGGBB, empty = automatic")})
                    "image"->Row(Modifier.fillMaxWidth().padding(10.dp),horizontalArrangement=Arrangement.spacedBy(8.dp)){FilledTonalButton(onClick={wallpaperPicker.launch("image/*")}){Text("Choose wallpaper")};TextButton(onClick={set(key,"")},enabled=value.isNotBlank()){Text("Remove")}}
                    "order"->OrderEditor(label,value,f.getJSONArray("choices").strings(),f.getJSONArray("required").strings(),if(key=="toolbar_buttons")listOf("home","reload","menu") else emptyList()){set(key,it)}
                }
            }
        }
        TextButton(onClick={fields.filter{it.getString("group")==group}.forEach{set(it.getString("key"),uiDefault(it))}}){Text("Reset $group")}
    }
    Button(onClick={perform{apply()}},modifier=Modifier.fillMaxWidth()){Text("Apply customization")}
    TextButton(onClick={resetConfirm=true}){Text("Reset all customizations")}
    if(resetConfirm)AlertDialog(onDismissRequest={resetConfirm=false},title={Text("Reset this scope?")},text={Text("Restores appearance and layout defaults for the selected scope. Presets and browsing data are kept.")},confirmButton={Button(onClick={fields.forEach{set(it.getString("key"),uiDefault(it))};resetConfirm=false;perform{apply()}}){Text("Reset")}},dismissButton={TextButton(onClick={resetConfirm=false}){Text("Cancel")}})
}

@Composable private fun OrderEditor(label:String,value:String,allowed:List<String>,required:List<String>,defaults:List<String>,change:(String)->Unit){
    val active=if(value=="default")defaults else value.split(',').filter{it in allowed}.distinct()
    val ordered=active+allowed.filter{it !in active}
    Column(Modifier.fillMaxWidth().padding(10.dp)){
        Text(label,style=MaterialTheme.typography.titleSmall)
        Text("Hold and drag the handle, or use the arrow buttons.",style=MaterialTheme.typography.bodySmall)
        ordered.forEach{item->key(item){
            var offset by remember{mutableStateOf(0f)}
            val index=active.indexOf(item)
            fun move(to:Int){if(index>=0&&active.isNotEmpty()){val next=active.toMutableList();next.removeAt(index);next.add(to.coerceIn(0,next.size),item);change(next.joinToString(","))}}
            Row(Modifier.fillMaxWidth().zIndex(if(offset!=0f)2f else 0f).graphicsLayer{translationY=offset}.heightIn(min=48.dp),verticalAlignment=Alignment.CenterVertically){
                Checkbox(checked=index>=0,onCheckedChange={enabled->change((if(enabled)active+item else active-item).joinToString(","))},enabled=item !in required)
                Text(uiLabel(item),Modifier.weight(1f),style=MaterialTheme.typography.bodyMedium)
                if(index>=0){
                    Icon(chromeIcon("reorder"),"Drag "+uiLabel(item),Modifier.size(40.dp).padding(8.dp).pointerInput(index,active){
                        detectDragGesturesAfterLongPress(onDragStart={offset=0f},onDragEnd={move(index+(offset/48.dp.toPx()).roundToInt());offset=0f},onDragCancel={offset=0f}){event,delta->event.consume();offset+=delta.y}
                    })
                    TextButton(onClick={move(index-1)},enabled=index>0,contentPadding=PaddingValues(0.dp),modifier=Modifier.width(38.dp)){Text("↑")}
                    TextButton(onClick={move(index+1)},enabled=index<active.lastIndex,contentPadding=PaddingValues(0.dp),modifier=Modifier.width(38.dp)){Text("↓")}
                }
            }
        }}
    }
}
