package com.mooncell

import androidx.compose.animation.core.Animatable
import androidx.compose.animation.core.animateFloatAsState
import androidx.compose.animation.core.animateDpAsState
import androidx.compose.animation.animateColorAsState
import androidx.compose.animation.core.tween
import androidx.compose.animation.core.spring
import androidx.compose.animation.core.Spring
import androidx.compose.foundation.LocalIndication
import androidx.compose.foundation.interaction.MutableInteractionSource
import androidx.compose.foundation.interaction.collectIsPressedAsState
import androidx.compose.foundation.background
import androidx.compose.foundation.clickable
import androidx.compose.foundation.combinedClickable
import androidx.compose.foundation.ExperimentalFoundationApi
import androidx.compose.foundation.layout.*
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material.icons.Icons
import androidx.compose.material.icons.filled.*
import androidx.compose.material3.*
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.remember
import androidx.compose.ui.composed
import androidx.compose.ui.graphics.graphicsLayer
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.graphics.vector.ImageVector
import androidx.compose.ui.graphics.vector.path
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextOverflow
import androidx.compose.ui.unit.dp

/** Short compositor-only entrance transitions; never animate the live web view. */
internal fun Modifier.mooncellEnter(key:Any?):Modifier=composed {
    val options=LocalChromeOptions.current
    val motion=uiMotion(options)
    val progress=remember(key){Animatable(if(motion==0)1f else 0f)}
    LaunchedEffect(key,motion){if(motion==0)progress.snapTo(1f) else progress.animateTo(1f,if(motion==100)spring(dampingRatio=Spring.DampingRatioNoBouncy,stiffness=Spring.StiffnessMedium) else tween(uiDuration(230,options)))}
    graphicsLayer {
        alpha=0.65f+0.35f*progress.value
        translationY=(1f-progress.value)*8.dp.toPx()
    }
}

// Simple outline glyphs, avoiding an extended icon dependency for three common browser actions.
private val downloadGlyph=ImageVector.Builder("BrowserDownload",24.dp,24.dp,24f,24f).apply{
    path(stroke=SolidColor(Color.Black),strokeLineWidth=1.9f,strokeLineCap=StrokeCap.Round,strokeLineJoin=StrokeJoin.Round,fill=null){
        moveTo(12f,3f);lineTo(12f,15f);moveTo(7f,10f);lineTo(12f,15f);lineTo(17f,10f)
        moveTo(4f,15f);lineTo(4f,19f);curveTo(4f,20f,5f,21f,6f,21f);lineTo(18f,21f);curveTo(19f,21f,20f,20f,20f,19f);lineTo(20f,15f)
    }
}.build()
private val historyGlyph=ImageVector.Builder("BrowserHistory",24.dp,24.dp,24f,24f).apply{
    path(stroke=SolidColor(Color.Black),strokeLineWidth=1.9f,strokeLineCap=StrokeCap.Round,strokeLineJoin=StrokeJoin.Round,fill=null){
        moveTo(4f,9f);curveTo(5f,5f,8f,3f,12f,3f);curveTo(17f,3f,21f,7f,21f,12f);curveTo(21f,17f,17f,21f,12f,21f);curveTo(8f,21f,5f,19f,3.5f,15f)
        moveTo(4f,4f);lineTo(4f,9f);lineTo(9f,9f)
        moveTo(12f,7f);lineTo(12f,12f);lineTo(16f,14f)
    }
}.build()
private val extensionGlyph=ImageVector.Builder("BrowserExtension",24.dp,24.dp,24f,24f).apply{
    path(stroke=SolidColor(Color.Black),strokeLineWidth=1.8f,strokeLineCap=StrokeCap.Round,strokeLineJoin=StrokeJoin.Round,fill=null){
        moveTo(4f,6f);lineTo(9f,6f);curveTo(8f,2f,16f,2f,15f,6f);lineTo(20f,6f);lineTo(20f,10f)
        curveTo(24f,9f,24f,16f,20f,15f);lineTo(20f,20f);lineTo(14f,20f)
        curveTo(14f,16f,8f,16f,8f,20f);lineTo(4f,20f);lineTo(4f,15f)
        curveTo(8f,15f,8f,9f,4f,9f);lineTo(4f,6f);close()
    }
}.build()

internal fun chromeIcon(name:String):ImageVector=when(name){
    "home"->Icons.Default.Home
    "up"->Icons.Default.KeyboardArrowUp
    "down"->Icons.Default.KeyboardArrowDown
    "profiles"->Icons.Default.Person
    "tabs"->Icons.Default.List
    "back"->Icons.Default.ArrowBack
    "forward"->Icons.Default.ArrowForward
    "reload"->Icons.Default.Refresh
    "menu"->Icons.Default.MoreVert
    "reorder"->Icons.Default.List
    "search"->Icons.Default.Search
    "add"->Icons.Default.Add
    "close"->Icons.Default.Close
    "profile"->Icons.Default.Person
    "settings"->Icons.Default.Settings
    "bookmarks"->Icons.Default.Star
    "history"->historyGlyph
    "downloads"->downloadGlyph
    "extensions"->extensionGlyph
    "privacy"->Icons.Default.Lock
    "check"->Icons.Default.Check
    "arrow"->Icons.Default.KeyboardArrowRight
    "edit"->Icons.Default.Edit
    "delete"->Icons.Default.Delete
    "info"->Icons.Default.Info
    "sync"->Icons.Default.Refresh
    else->Icons.Default.List
}

@Composable internal fun ChromeButton(icon:String,label:String,onClick:()->Unit,enabled:Boolean=true,modifier:Modifier=Modifier){
    val interaction=remember{MutableInteractionSource()}
    val pressed by interaction.collectIsPressedAsState()
    val options=LocalChromeOptions.current
    val scale by animateFloatAsState(if(pressed&&uiMotion(options)>0)0.94f else 1f,if(uiMotion(options)==100)spring(dampingRatio=Spring.DampingRatioMediumBouncy,stiffness=Spring.StiffnessHigh) else tween(uiDuration(120,options)),label="button press")
    IconButton(onClick=onClick,enabled=enabled,interactionSource=interaction,modifier=modifier.graphicsLayer{scaleX=scale;scaleY=scale}){
        Icon(chromeIcon(icon),contentDescription=label,modifier=Modifier.size(23.dp))
    }
}

@Composable internal fun BrowserMark(modifier:Modifier=Modifier){
    Surface(modifier.size(76.dp),shape=RoundedCornerShape(topStart=28.dp,topEnd=18.dp,bottomStart=18.dp,bottomEnd=28.dp),color=MaterialTheme.colorScheme.primaryContainer){
        Box(contentAlignment=Alignment.Center){
            Text("M",style=MaterialTheme.typography.displaySmall,fontWeight=FontWeight.Black,color=MaterialTheme.colorScheme.onPrimaryContainer)
        }
    }
}

@Composable internal fun ChromeSection(title:String,content:@Composable ColumnScope.()->Unit){
    Column(verticalArrangement=Arrangement.spacedBy(8.dp)){
        Text(title,style=MaterialTheme.typography.labelLarge,color=MaterialTheme.colorScheme.primary,modifier=Modifier.padding(start=12.dp))
        Surface(shape=RoundedCornerShape(uiRadius(LocalChromeOptions.current)),color=MaterialTheme.colorScheme.surfaceContainer){
            Column(Modifier.fillMaxWidth(),content=content)
        }
    }
}

@OptIn(ExperimentalFoundationApi::class)
@Composable internal fun ChromeRow(title:String,subtitle:String="",icon:String,enabled:Boolean=true,onLongClick:(()->Unit)?=null,onClick:()->Unit){
    val interaction=remember{MutableInteractionSource()}
    val pressed by interaction.collectIsPressedAsState()
    val options=LocalChromeOptions.current
    val scale by animateFloatAsState(if(pressed&&uiMotion(options)>0)0.985f else 1f,if(uiMotion(options)==100)spring(stiffness=Spring.StiffnessHigh) else tween(uiDuration(120,options)),label="row press")
    val iconRadius by animateDpAsState(if(pressed&&enabled&&uiMotion(options)>0)10.dp else 16.dp,if(uiMotion(options)==100)spring(dampingRatio=Spring.DampingRatioNoBouncy,stiffness=Spring.StiffnessHigh)else tween(uiDuration(140,options)),label="row shape")
    val iconColor by animateColorAsState(if(pressed&&enabled)MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.secondaryContainer,tween(uiDuration(130,options)),label="row tone")
    Row(Modifier.fillMaxWidth().graphicsLayer{scaleX=scale;scaleY=scale}.then(if(onLongClick==null)Modifier.clickable(interactionSource=interaction,indication=LocalIndication.current,enabled=enabled,onClick=onClick) else Modifier.combinedClickable(interactionSource=interaction,indication=LocalIndication.current,enabled=enabled,onLongClickLabel="Profile options",onLongClick=onLongClick,onClick=onClick)).padding(horizontal=14.dp,vertical=when(options.ui("density")){"compact"->6.dp;"spacious"->15.dp;else->10.dp}),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(14.dp)){
        Surface(shape=RoundedCornerShape(iconRadius),color=iconColor){
            Box(Modifier.size(39.dp),contentAlignment=Alignment.Center){Icon(chromeIcon(icon),null,Modifier.size(21.dp),tint=MaterialTheme.colorScheme.onSecondaryContainer)}
        }
        Column(Modifier.weight(1f)){
            Text(title,style=MaterialTheme.typography.titleMedium,maxLines=1,overflow=TextOverflow.Ellipsis,color=if(enabled)MaterialTheme.colorScheme.onSurface else MaterialTheme.colorScheme.onSurfaceVariant)
            if(subtitle.isNotEmpty())Text(subtitle,style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant,maxLines=2,overflow=TextOverflow.Ellipsis)
        }
        Icon(chromeIcon("arrow"),null,tint=MaterialTheme.colorScheme.onSurfaceVariant,modifier=Modifier.size(20.dp))
    }
}

@Composable internal fun ChromeToggle(title:String,subtitle:String="",checked:Boolean,onChange:(Boolean)->Unit){
    Row(Modifier.fillMaxWidth().padding(horizontal=14.dp,vertical=8.dp),verticalAlignment=Alignment.CenterVertically,horizontalArrangement=Arrangement.spacedBy(12.dp)){
        Column(Modifier.weight(1f)){
            Text(title,style=MaterialTheme.typography.titleMedium)
            if(subtitle.isNotEmpty())Text(subtitle,style=MaterialTheme.typography.bodySmall,color=MaterialTheme.colorScheme.onSurfaceVariant)
        }
        Switch(checked,onChange)
    }
}

@Composable internal fun ShortcutTile(title:String,mark:String,modifier:Modifier=Modifier,onClick:()->Unit){
    val interaction=remember{MutableInteractionSource()}
    val pressed by interaction.collectIsPressedAsState()
    val options=LocalChromeOptions.current
    val scale by animateFloatAsState(if(pressed&&uiMotion(options)>0)0.94f else 1f,if(uiMotion(options)==100)spring(stiffness=Spring.StiffnessHigh) else tween(uiDuration(120,options)),label="shortcut press")
    val tileRadius by animateDpAsState(if(pressed&&uiMotion(options)>0) (uiRadius(options)*.58f).coerceAtLeast(4.dp) else uiRadius(options),if(uiMotion(options)==100)spring(dampingRatio=Spring.DampingRatioNoBouncy,stiffness=Spring.StiffnessHigh)else tween(uiDuration(140,options)),label="shortcut shape")
    val tileColor by animateColorAsState(if(pressed)MaterialTheme.colorScheme.primaryContainer else MaterialTheme.colorScheme.secondaryContainer,tween(uiDuration(130,options)),label="shortcut tone")
    Column(modifier.graphicsLayer{scaleX=scale;scaleY=scale}.clickable(interactionSource=interaction,indication=LocalIndication.current,onClick=onClick).padding(vertical=8.dp),horizontalAlignment=Alignment.CenterHorizontally,verticalArrangement=Arrangement.spacedBy(8.dp)){
        Surface(Modifier.size(when(options.ui("shortcut_size")){"small"->44.dp;"large"->72.dp;else->58.dp}),shape=RoundedCornerShape(tileRadius),color=tileColor){
            Box(contentAlignment=Alignment.Center){
                if(mark=="+"||mark=="bookmarks")Icon(chromeIcon(if(mark=="+")"add" else mark),null,Modifier.size(26.dp),tint=MaterialTheme.colorScheme.onSecondaryContainer)
                else Text(mark.take(2).uppercase(),style=MaterialTheme.typography.titleLarge,fontWeight=FontWeight.Bold,color=MaterialTheme.colorScheme.onSecondaryContainer)
            }
        }
        Text(title,style=MaterialTheme.typography.labelMedium,maxLines=1,overflow=TextOverflow.Ellipsis)
    }
}
