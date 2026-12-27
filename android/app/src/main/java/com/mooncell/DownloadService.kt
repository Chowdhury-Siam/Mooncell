package com.mooncell

import android.app.*
import android.content.Intent
import android.os.Handler
import android.os.IBinder
import android.os.Looper

class DownloadService: Service() {
    private val handler=Handler(Looper.getMainLooper())
    private fun notification(): Notification = Notification.Builder(this,"downloads")
        .setSmallIcon(android.R.drawable.stat_sys_download)
        .setContentTitle("Mooncell downloads")
        .setContentText("Transfers in progress: ${Downloads.count()}")
        .setOngoing(true).setOnlyAlertOnce(true)
        .setContentIntent(PendingIntent.getActivity(this,0,Intent(this,MainActivity::class.java),PendingIntent.FLAG_IMMUTABLE or PendingIntent.FLAG_UPDATE_CURRENT))
        .build()
    private val tick=object:Runnable {
        override fun run(){
            if(!Downloads.active()){stopForeground(STOP_FOREGROUND_REMOVE);stopSelf();return}
            getSystemService(NotificationManager::class.java).notify(41,notification())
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
