package com.mooncell

import android.app.*
import android.Manifest
import android.content.pm.PackageManager
import android.os.Build
import android.content.Intent
import android.os.Handler
import android.os.IBinder
import android.os.Looper

class DownloadService: Service() {
    private val handler=Handler(Looper.getMainLooper())
    private fun notification(): Notification = Notification.Builder(this,"downloads")
        .setSmallIcon(android.R.drawable.stat_sys_download)
        .setContentTitle("Mooncell downloads")
        .setContentText("Active: ${(Downloads.count()-Downloads.queuedCount()).coerceAtLeast(0)} · Queued: ${Downloads.queuedCount().coerceAtLeast(0)}")
        .setOngoing(true).setOnlyAlertOnce(true)
        .setContentIntent(PendingIntent.getActivity(this,0,Intent(this,MainActivity::class.java),PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        .build()
    private val tick=object:Runnable {
        override fun run(){
            if(!Downloads.active()){stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();return}
            // Android 13+ requires a runtime grant for notification updates.
            // The foreground download itself does not depend on that grant.
            if(Build.VERSION.SDK_INT<33||checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS)==PackageManager.PERMISSION_GRANTED){
                try{getSystemService(NotificationManager::class.java).notify(41,notification())}
                catch(_:SecurityException){/* Permission may have been revoked between check and notify. */}
            }
            handler.postDelayed(this,1500)
        }
    }
    override fun onBind(intent:Intent?):IBinder?=null
    override fun onStartCommand(intent:Intent?, flags:Int, startId:Int):Int {
        getSystemService(NotificationManager::class.java).createNotificationChannel(NotificationChannel("downloads","Downloads",NotificationManager.IMPORTANCE_LOW))
        startForeground(41,notification())
        handler.removeCallbacks(tick);handler.post(tick)
        return START_NOT_STICKY
    }
    override fun onTimeout(startId:Int, fgsType:Int){Downloads.pauseAll();stopForeground(STOP_FOREGROUND_REMOVE);stopSelf()}
    override fun onDestroy(){handler.removeCallbacks(tick);super.onDestroy()}
}
