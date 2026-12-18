package com.dualsync.audio

import android.annotation.SuppressLint
import android.app.Activity
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.media.AudioAttributes
import android.media.AudioDeviceInfo
import android.media.AudioFormat
import android.media.AudioManager
import android.media.AudioPlaybackCaptureConfiguration
import android.media.AudioRecord
import android.media.AudioTrack
import android.media.projection.MediaProjection
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Handler
import android.os.IBinder
import android.os.Looper
import android.os.Process
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import kotlin.math.PI
import kotlin.math.exp
import kotlin.math.max
import kotlin.math.sin

data class SyncUiState(
    val isRunning: Boolean = false,
    val statusText: String = "Ready",
    val bufferedMs: Double = 0.0,
    val targetDelayMs: Int = 180,
    val peakLevel: Double = 0.0,
    val errorText: String? = null
)

class AudioSyncService : Service() {

    companion object {
        const val CHANNEL_ID = "DualSyncAudioChannel"
        const val NOTIFICATION_ID = 2042
        const val ACTION_START = "com.dualsync.audio.START"
        const val ACTION_STOP = "com.dualsync.audio.STOP"
        const val EXTRA_RESULT_CODE = "result_code"
        const val EXTRA_RESULT_DATA = "result_data"

        private const val SAMPLE_RATE = 48000
        private const val CHANNELS = 2

        @Volatile
        var targetDelayMs: Int = 180

        @Volatile
        var phoneGainPercent: Int = 100

        @Volatile
        var testClickEnabled: Boolean = false

        @Volatile
        var currentState: SyncUiState = SyncUiState()
            private set

        @Volatile
        var stateListener: ((SyncUiState) -> Unit)? = null

        fun updateState(next: SyncUiState) {
            currentState = next
            stateListener?.invoke(next)
        }
    }

    private var mediaProjection: MediaProjection? = null
    private var projectionCallback: MediaProjection.Callback? = null
    private var workerThread: Thread? = null

    @Volatile
    private var running = false

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        if (intent?.action == ACTION_STOP) {
            stopSyncAndSelf()
            return START_NOT_STICKY
        }

        val resultCode = intent?.getIntExtra(EXTRA_RESULT_CODE, Activity.RESULT_CANCELED)
            ?: Activity.RESULT_CANCELED
        val resultData: Intent? = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            intent?.getParcelableExtra(EXTRA_RESULT_DATA, Intent::class.java)
        } else {
            @Suppress("DEPRECATION")
            intent?.getParcelableExtra(EXTRA_RESULT_DATA)
        }

        createNotificationChannel()
        val notification = buildNotification()
        val serviceType = if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.Q) {
            ServiceInfo.FOREGROUND_SERVICE_TYPE_MEDIA_PROJECTION
        } else {
            0
        }
        ServiceCompat.startForeground(this, NOTIFICATION_ID, notification, serviceType)

        if (resultCode != Activity.RESULT_OK || resultData == null) {
            updateState(SyncUiState(isRunning = false, statusText = "Capture permission canceled"))
            stopSelf()
            return START_NOT_STICKY
        }

        stopWorkerOnly()

        val mgr = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager
        val projection = mgr.getMediaProjection(resultCode, resultData)
        if (projection == null) {
            updateState(SyncUiState(isRunning = false, errorText = "Could not obtain MediaProjection"))
            stopSelf()
            return START_NOT_STICKY
        }
        mediaProjection = projection

        // Android 14+ requires registering a MediaProjection.Callback before starting capture
        val cb = object : MediaProjection.Callback() {
            override fun onStop() {
                stopSyncAndSelf()
            }
        }
        projectionCallback = cb
        projection.registerCallback(cb, Handler(Looper.getMainLooper()))

        startWorker(projection)
        return START_NOT_STICKY
    }

    @SuppressLint("MissingPermission")
    private fun startWorker(projection: MediaProjection) {
        running = true
        updateState(
            SyncUiState(
                isRunning = true,
                statusText = "Starting audio sync...",
                targetDelayMs = targetDelayMs
            )
        )

        workerThread = Thread({
            Process.setThreadPriority(Process.THREAD_PRIORITY_URGENT_AUDIO)
            var record: AudioRecord? = null
            var phoneTrack: AudioTrack? = null
            var btClickTrack: AudioTrack? = null

            try {
                val audioManager = getSystemService(Context.AUDIO_SERVICE) as AudioManager
                val builtinSpeaker = audioManager
                    .getDevices(AudioManager.GET_DEVICES_OUTPUTS)
                    .firstOrNull { it.type == AudioDeviceInfo.TYPE_BUILTIN_SPEAKER }
                    ?: throw IllegalStateException("Built-in phone speaker device not found.")

                val captureConfig = AudioPlaybackCaptureConfiguration.Builder(projection)
                    .addMatchingUsage(AudioAttributes.USAGE_MEDIA)
                    .addMatchingUsage(AudioAttributes.USAGE_GAME)
                    .addMatchingUsage(AudioAttributes.USAGE_UNKNOWN)
                    .excludeUid(Process.myUid())
                    .build()

                val minRecBytes = AudioRecord.getMinBufferSize(
                    SAMPLE_RATE,
                    AudioFormat.CHANNEL_IN_STEREO,
                    AudioFormat.ENCODING_PCM_16BIT
                )
                val recBufBytes = max(minRecBytes * 2, (SAMPLE_RATE * CHANNELS * 2 * 40) / 1000)

                record = AudioRecord.Builder()
                    .setAudioFormat(
                        AudioFormat.Builder()
                            .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                            .setSampleRate(SAMPLE_RATE)
                            .setChannelMask(AudioFormat.CHANNEL_IN_STEREO)
                            .build()
                    )
                    .setBufferSizeInBytes(recBufBytes)
                    .setAudioPlaybackCaptureConfig(captureConfig)
                    .build()

                val minTrkBytes = AudioTrack.getMinBufferSize(
                    SAMPLE_RATE,
                    AudioFormat.CHANNEL_OUT_STEREO,
                    AudioFormat.ENCODING_PCM_16BIT
                )
                val trkBufBytes = max(minTrkBytes, (SAMPLE_RATE * CHANNELS * 2 * 30) / 1000)

                val mediaAttrs = AudioAttributes.Builder()
                    .setUsage(AudioAttributes.USAGE_MEDIA)
                    .setContentType(AudioAttributes.CONTENT_TYPE_MUSIC)
                    .build()

                val outFmt = AudioFormat.Builder()
                    .setEncoding(AudioFormat.ENCODING_PCM_16BIT)
                    .setSampleRate(SAMPLE_RATE)
                    .setChannelMask(AudioFormat.CHANNEL_OUT_STEREO)
                    .build()

                phoneTrack = AudioTrack.Builder()
                    .setAudioAttributes(mediaAttrs)
                    .setAudioFormat(outFmt)
                    .setBufferSizeInBytes(trkBufBytes)
                    .setTransferMode(AudioTrack.MODE_STREAM)
                    .build()

                if (!phoneTrack.setPreferredDevice(builtinSpeaker)) {
                    throw IllegalStateException("Device refused routing AudioTrack to built-in speaker.")
                }

                // Secondary track using default Android routing (Bluetooth) solely for the Test Sync Click
                btClickTrack = AudioTrack.Builder()
                    .setAudioAttributes(mediaAttrs)
                    .setAudioFormat(outFmt)
                    .setBufferSizeInBytes(trkBufBytes)
                    .setTransferMode(AudioTrack.MODE_STREAM)
                    .build()

                val chunkFrames = (SAMPLE_RATE * 10) / 1000 // 10ms = 480 frames
                val inShorts = ShortArray(chunkFrames * CHANNELS)
                val outShorts = ShortArray(chunkFrames * CHANNELS)
                val clickFloats = FloatArray(chunkFrames * CHANNELS)
                val clickShorts = ShortArray(chunkFrames * CHANNELS)

                val ring = DelayRingBuffer(SAMPLE_RATE, CHANNELS, 2000, targetDelayMs)

                record.startRecording()
                phoneTrack.play()
                btClickTrack.play()

                var clickCursor = 0L
                var lastUiPush = 0L
                val periodSamples = (SAMPLE_RATE * 0.8).toInt()
                val pulseSamples = (SAMPLE_RATE * 0.016).toInt()

                while (running) {
                    val readSamples = record.read(inShorts, 0, inShorts.size)
                    if (readSamples < 0) {
                        throw IllegalStateException("AudioRecord read error: $readSamples")
                    }
                    val framesRead = readSamples / CHANNELS
                    if (framesRead <= 0) continue

                    val clickOn = testClickEnabled
                    if (clickOn) {
                        for (f in 0 until framesRead) {
                            val posInPeriod = ((clickCursor + f) % periodSamples).toInt()
                            val sample = if (posInPeriod < pulseSamples) {
                                val t = posInPeriod.toDouble() / SAMPLE_RATE
                                (0.45 * exp(-t * 240.0) * sin(2.0 * PI * 1100.0 * t)).toFloat()
                            } else {
                                0.0f
                            }
                            val s16 = (sample * 32767.0f).toInt().toShort()
                            for (c in 0 until CHANNELS) {
                                clickFloats[f * CHANNELS + c] = sample
                                clickShorts[f * CHANNELS + c] = s16
                            }
                        }
                        clickCursor += framesRead
                        btClickTrack.write(clickShorts, 0, framesRead * CHANNELS)
                        ring.writeShorts(inShorts, framesRead, clickFloats)
                    } else {
                        ring.writeShorts(inShorts, framesRead, null)
                    }

                    val delayNow = targetDelayMs
                    val gainNow = phoneGainPercent / 100.0f
                    val (peak, _) = ring.readDelayedShorts(outShorts, framesRead, delayNow, gainNow)
                    phoneTrack.write(outShorts, 0, framesRead * CHANNELS)

                    val now = System.currentTimeMillis()
                    if (now - lastUiPush >= 120L) {
                        lastUiPush = now
                        updateState(
                            SyncUiState(
                                isRunning = true,
                                statusText = "Syncing (Phone Speaker delayed)",
                                bufferedMs = ring.bufferedMs,
                                targetDelayMs = delayNow,
                                peakLevel = peak
                            )
                        )
                    }
                }
            } catch (ex: Exception) {
                if (running) {
                    updateState(
                        SyncUiState(
                            isRunning = false,
                            statusText = "Stopped",
                            errorText = ex.message ?: "Audio capture failed"
                        )
                    )
                }
            } finally {
                try { record?.stop() } catch (_: Exception) {}
                try { record?.release() } catch (_: Exception) {}
                try { phoneTrack?.stop() } catch (_: Exception) {}
                try { phoneTrack?.release() } catch (_: Exception) {}
                try { btClickTrack?.stop() } catch (_: Exception) {}
                try { btClickTrack?.release() } catch (_: Exception) {}
            }
        }, "DualSyncAudioAndroid")
        workerThread?.start()
    }

    private fun stopWorkerOnly() {
        running = false
        val t = workerThread
        if (t != null && t.isAlive) {
            try { t.join(1500) } catch (_: InterruptedException) {}
        }
        workerThread = null
    }

    private fun stopSyncAndSelf() {
        stopWorkerOnly()
        projectionCallback?.let { cb ->
            try { mediaProjection?.unregisterCallback(cb) } catch (_: Exception) {}
        }
        projectionCallback = null
        try { mediaProjection?.stop() } catch (_: Exception) {}
        mediaProjection = null

        updateState(SyncUiState(isRunning = false, statusText = "Stopped", targetDelayMs = targetDelayMs))
        stopForeground(STOP_FOREGROUND_REMOVE)
        stopSelf()
    }

    private fun createNotificationChannel() {
        val channel = NotificationChannel(
            CHANNEL_ID,
            "DualSync Audio",
            NotificationManager.IMPORTANCE_LOW
        ).apply {
            description = "Keeps Phone + Bluetooth speaker audio sync running"
        }
        val mgr = getSystemService(NotificationManager::class.java)
        mgr?.createNotificationChannel(channel)
    }

    private fun buildNotification(): Notification {
        val openIntent = PendingIntent.getActivity(
            this,
            0,
            Intent(this, MainActivity::class.java),
            PendingIntent.FLAG_IMMUTABLE
        )
        val stopIntent = PendingIntent.getService(
            this,
            1,
            Intent(this, AudioSyncService::class.java).apply { action = ACTION_STOP },
            PendingIntent.FLAG_IMMUTABLE
        )
        return NotificationCompat.Builder(this, CHANNEL_ID)
            .setContentTitle("DualSync Audio — Surround Sound")
            .setContentText("Playing media through Bluetooth + Phone Speaker")
            .setSmallIcon(android.R.drawable.ic_lock_silent_mode_off)
            .setContentIntent(openIntent)
            .addAction(android.R.drawable.ic_media_pause, "Stop Sync", stopIntent)
            .setOngoing(true)
            .build()
    }

    override fun onDestroy() {
        stopWorkerOnly()
        projectionCallback?.let { cb ->
            try { mediaProjection?.unregisterCallback(cb) } catch (_: Exception) {}
        }
        try { mediaProjection?.stop() } catch (_: Exception) {}
        super.onDestroy()
    }

    override fun onBind(intent: Intent?): IBinder? = null
}
