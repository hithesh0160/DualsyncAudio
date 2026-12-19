package com.dualsync.audio

import android.Manifest
import android.app.Activity
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.media.AudioDeviceCallback
import android.media.AudioDeviceInfo
import android.media.AudioManager
import android.media.projection.MediaProjectionManager
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.widget.Button
import android.widget.FrameLayout
import android.widget.SeekBar
import android.widget.TextView
import androidx.activity.result.contract.ActivityResultContracts
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import com.google.android.gms.ads.AdRequest
import com.google.android.gms.ads.AdSize
import com.google.android.gms.ads.AdView
import com.google.android.gms.ads.MobileAds

class MainActivity : AppCompatActivity() {

    private lateinit var txtBtStatus: TextView
    private lateinit var txtDelayValue: TextView
    private lateinit var txtPhoneVol: TextView
    private lateinit var txtStatus: TextView
    private lateinit var seekDelay: SeekBar
    private lateinit var seekPhoneVol: SeekBar
    private lateinit var btnStartStop: Button
    private lateinit var btnTestClick: Button
    private lateinit var adContainer: FrameLayout
    private var adView: AdView? = null

    private lateinit var audioManager: AudioManager
    private lateinit var projectionManager: MediaProjectionManager
    private val mainHandler = Handler(Looper.getMainLooper())

    private val permissionLauncher = registerForActivityResult(
        ActivityResultContracts.RequestMultiplePermissions()
    ) { grants ->
        val recordGranted = grants[Manifest.permission.RECORD_AUDIO] == true ||
            ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) == PackageManager.PERMISSION_GRANTED
        if (recordGranted) {
            projectionLauncher.launch(projectionManager.createScreenCaptureIntent())
        } else {
            txtStatus.text = "Audio permission required to capture media playback."
        }
    }

    private val projectionLauncher = registerForActivityResult(
        ActivityResultContracts.StartActivityForResult()
    ) { result ->
        if (result.resultCode == Activity.RESULT_OK && result.data != null) {
            val intent = Intent(this, AudioSyncService::class.java).apply {
                action = AudioSyncService.ACTION_START
                putExtra(AudioSyncService.EXTRA_RESULT_CODE, result.resultCode)
                putExtra(AudioSyncService.EXTRA_RESULT_DATA, result.data)
            }
            ContextCompat.startForegroundService(this, intent)
        } else {
            txtStatus.text = "Capture dialog canceled."
        }
    }

    private val deviceCallback = object : AudioDeviceCallback() {
        override fun onAudioDevicesAdded(addedDevices: Array<out AudioDeviceInfo>?) = refreshBluetoothStatus()
        override fun onAudioDevicesRemoved(removedDevices: Array<out AudioDeviceInfo>?) = refreshBluetoothStatus()
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)

        val rootLayout = findViewById<View>(R.id.rootLayout)
        ViewCompat.setOnApplyWindowInsetsListener(rootLayout) { v, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars())
            v.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }

        audioManager = getSystemService(Context.AUDIO_SERVICE) as AudioManager
        projectionManager = getSystemService(Context.MEDIA_PROJECTION_SERVICE) as MediaProjectionManager

        txtBtStatus = findViewById(R.id.txtBtStatus)
        txtDelayValue = findViewById(R.id.txtDelayValue)
        txtPhoneVol = findViewById(R.id.txtPhoneVol)
        txtStatus = findViewById(R.id.txtStatus)
        seekDelay = findViewById(R.id.seekDelay)
        seekPhoneVol = findViewById(R.id.seekPhoneVol)
        btnStartStop = findViewById(R.id.btnStartStop)
        btnTestClick = findViewById(R.id.btnTestClick)
        adContainer = findViewById(R.id.adContainer)

        setupAdMobBanner()

        val prefs = getSharedPreferences("dualsync_prefs", Context.MODE_PRIVATE)
        val savedDelay = prefs.getInt("delay_ms", 180).coerceIn(0, 450)
        val savedGain = prefs.getInt("phone_gain", 100).coerceIn(0, 200)

        AudioSyncService.targetDelayMs = savedDelay
        AudioSyncService.phoneGainPercent = savedGain

        seekDelay.max = 450
        seekDelay.progress = savedDelay
        txtDelayValue.text = "$savedDelay ms"

        seekPhoneVol.max = 200
        seekPhoneVol.progress = savedGain
        txtPhoneVol.text = "$savedGain%"

        seekDelay.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(sb: SeekBar?, progress: Int, fromUser: Boolean) {
                AudioSyncService.targetDelayMs = progress
                txtDelayValue.text = "$progress ms"
                prefs.edit().putInt("delay_ms", progress).apply()
            }
            override fun onStartTrackingTouch(sb: SeekBar?) {}
            override fun onStopTrackingTouch(sb: SeekBar?) {}
        })

        seekPhoneVol.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(sb: SeekBar?, progress: Int, fromUser: Boolean) {
                AudioSyncService.phoneGainPercent = progress
                txtPhoneVol.text = "$progress%"
                prefs.edit().putInt("phone_gain", progress).apply()
            }
            override fun onStartTrackingTouch(sb: SeekBar?) {}
            override fun onStopTrackingTouch(sb: SeekBar?) {}
        })

        findViewById<Button>(R.id.btnMinus10).setOnClickListener { nudgeDelay(-10) }
        findViewById<Button>(R.id.btnMinus1).setOnClickListener { nudgeDelay(-1) }
        findViewById<Button>(R.id.btnPlus1).setOnClickListener { nudgeDelay(1) }
        findViewById<Button>(R.id.btnPlus10).setOnClickListener { nudgeDelay(10) }

        btnStartStop.setOnClickListener {
            if (AudioSyncService.currentState.isRunning) {
                AudioSyncService.testClickEnabled = false
                startService(Intent(this, AudioSyncService::class.java).apply {
                    action = AudioSyncService.ACTION_STOP
                })
            } else {
                requestPermissionsAndStart()
            }
        }

        btnTestClick.setOnClickListener {
            if (!AudioSyncService.currentState.isRunning) return@setOnClickListener
            val next = !AudioSyncService.testClickEnabled
            AudioSyncService.testClickEnabled = next
            btnTestClick.text = if (next) "Test Click: ON" else "Test Click: OFF"
        }

        AudioSyncService.stateListener = { state ->
            mainHandler.post { applyUiState(state) }
        }
        applyUiState(AudioSyncService.currentState)
    }

    override fun onStart() {
        super.onStart()
        audioManager.registerAudioDeviceCallback(deviceCallback, mainHandler)
        refreshBluetoothStatus()
    }

    override fun onPause() {
        adView?.pause()
        super.onPause()
    }

    override fun onResume() {
        super.onResume()
        adView?.resume()
    }

    override fun onStop() {
        super.onStop()
        audioManager.unregisterAudioDeviceCallback(deviceCallback)
    }

    override fun onDestroy() {
        AudioSyncService.stateListener = null
        adView?.destroy()
        adView = null
        super.onDestroy()
    }

    private fun setupAdMobBanner() {
        Thread {
            MobileAds.initialize(applicationContext) {
                runOnUiThread {
                    if (isFinishing || isDestroyed) return@runOnUiThread
                    val banner = AdView(this).apply {
                        setAdSize(AdSize.BANNER)
                        adUnitId = BuildConfig.ADMOB_BANNER_ID
                        layoutParams = FrameLayout.LayoutParams(
                            FrameLayout.LayoutParams.WRAP_CONTENT,
                            FrameLayout.LayoutParams.WRAP_CONTENT,
                            Gravity.CENTER
                        )
                    }
                    adContainer.removeAllViews()
                    adContainer.addView(banner)
                    banner.loadAd(AdRequest.Builder().build())
                    adView = banner
                }
            }
        }.start()
    }

    private fun nudgeDelay(delta: Int) {
        val next = (seekDelay.progress + delta).coerceIn(0, 450)
        seekDelay.progress = next
    }

    private fun requestPermissionsAndStart() {
        val needed = mutableListOf<String>()
        if (ContextCompat.checkSelfPermission(this, Manifest.permission.RECORD_AUDIO) != PackageManager.PERMISSION_GRANTED) {
            needed.add(Manifest.permission.RECORD_AUDIO)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED
        ) {
            needed.add(Manifest.permission.POST_NOTIFICATIONS)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S &&
            ContextCompat.checkSelfPermission(this, Manifest.permission.BLUETOOTH_CONNECT) != PackageManager.PERMISSION_GRANTED
        ) {
            needed.add(Manifest.permission.BLUETOOTH_CONNECT)
        }

        if (needed.isNotEmpty()) {
            permissionLauncher.launch(needed.toTypedArray())
        } else {
            projectionLauncher.launch(projectionManager.createScreenCaptureIntent())
        }
    }

    private fun refreshBluetoothStatus() {
        val outputs = audioManager.getDevices(AudioManager.GET_DEVICES_OUTPUTS)
        val bt = outputs.firstOrNull {
            it.type == AudioDeviceInfo.TYPE_BLUETOOTH_A2DP ||
                (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S &&
                    (it.type == AudioDeviceInfo.TYPE_BLE_SPEAKER || it.type == AudioDeviceInfo.TYPE_BLE_HEADSET))
        }
        txtBtStatus.text = if (bt != null) {
            "Bluetooth connected: ${bt.productName}"
        } else {
            "No Bluetooth stereo speaker connected"
        }
    }

    private fun applyUiState(state: SyncUiState) {
        btnStartStop.text = if (state.isRunning) "Stop Sync" else "Start Sync"
        btnTestClick.isEnabled = state.isRunning
        if (!state.isRunning) {
            btnTestClick.text = "Test Click: OFF"
        }
        txtStatus.text = when {
            state.errorText != null -> "Error: ${state.errorText}"
            state.isRunning -> "${state.statusText} (Buffer: ${"%.1f".format(state.bufferedMs)} ms)"
            else -> state.statusText
        }
    }
}
