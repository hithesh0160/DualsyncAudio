package com.dualsync.audio

import kotlin.math.abs
import kotlin.math.floor
import kotlin.math.max
import kotlin.math.min

internal class DelayRingBuffer(
    private val sampleRate: Int,
    private val channels: Int,
    capacityMs: Int,
    initialDelayMs: Int
) {
    private val maxFrames: Int = max(sampleRate, (sampleRate * capacityMs) / 1000)
    private val buf = FloatArray(maxFrames * channels)
    private var writtenFrames: Long = 0L
    private var readFrames: Double = 0.0

    @Volatile
    var bufferedMs: Double = initialDelayMs.toDouble()
        private set

    init {
        val eff = max(6.0, initialDelayMs.toDouble())
        val initFrames = ((eff * sampleRate) / 1000.0).toLong().coerceIn(0L, (maxFrames - 1024).toLong())
        writtenFrames = initFrames
        readFrames = 0.0
        bufferedMs = eff
    }

    fun writeShorts(pcm: ShortArray, frames: Int, extraClick: FloatArray? = null) {
        if (frames <= 0) return
        val inv = 1.0f / 32768.0f
        for (f in 0 until frames) {
            val slotBase = ((writtenFrames + f) % maxFrames).toInt() * channels
            val srcBase = f * channels
            for (c in 0 until channels) {
                var s = pcm[srcBase + c] * inv
                if (extraClick != null) {
                    s += extraClick[srcBase + c]
                    if (s > 1.0f) s = 1.0f else if (s < -1.0f) s = -1.0f
                }
                buf[slotBase + c] = s
            }
        }
        writtenFrames += frames
        val available = writtenFrames - readFrames
        if (available > maxFrames - 256) {
            readFrames = (writtenFrames - (maxFrames - 256)).toDouble()
        }
    }

    fun readDelayedShorts(
        outPcm: ShortArray,
        framesRequested: Int,
        targetDelayMs: Int,
        gain: Float
    ): Pair<Double, Double> {
        var peak = 0.0
        val effectiveMs = max(6.0, targetDelayMs.toDouble())
        val maxAllowedTarget = (maxFrames - framesRequested - 256).toDouble()
        val targetFrames = ((effectiveMs * sampleRate) / 1000.0).coerceIn(0.0, maxAllowedTarget)

        val available = writtenFrames - readFrames
        val errorFrames = available - targetFrames
        val jumpThreshold = sampleRate * 0.045

        if (abs(errorFrames) > jumpThreshold) {
            val newRead = max(0.0, writtenFrames - targetFrames - framesRequested)
            val fadeFrames = min(framesRequested, max(32, sampleRate / 120))
            for (f in 0 until framesRequested) {
                val oldPos = readFrames + f
                val newPos = newRead + f
                val mix = if (f < fadeFrames) f.toFloat() / fadeFrames else 1.0f
                for (c in 0 until channels) {
                    val sOld = if (oldPos < writtenFrames - 1.001) sampleLinear(oldPos, c) else 0.0f
                    val sNew = if (newPos < writtenFrames - 1.001) sampleLinear(newPos, c) else 0.0f
                    val v = clampGain((sOld * (1.0f - mix)) + (sNew * mix), gain)
                    outPcm[f * channels + c] = (v * 32767.0f).toInt().toShort()
                    val a = abs(v.toDouble())
                    if (a > peak) peak = a
                }
            }
            readFrames = min(writtenFrames.toDouble(), newRead + framesRequested)
            bufferedMs = (writtenFrames - readFrames) * 1000.0 / sampleRate
            return Pair(peak, 1.0)
        }

        val deadband = sampleRate * 0.003
        val driftRate = when {
            errorFrames > deadband -> 1.0 + min(0.008, (errorFrames / sampleRate) * 0.25)
            errorFrames < -deadband -> 1.0 - min(0.008, (-errorFrames / sampleRate) * 0.25)
            else -> 1.0
        }

        val maxReadable = writtenFrames - 1.001
        var pos = readFrames
        for (f in 0 until framesRequested) {
            if (pos >= maxReadable) {
                for (c in 0 until channels) {
                    outPcm[f * channels + c] = 0
                }
            } else {
                for (c in 0 until channels) {
                    val v = clampGain(sampleLinear(pos, c), gain)
                    outPcm[f * channels + c] = (v * 32767.0f).toInt().toShort()
                    val a = abs(v.toDouble())
                    if (a > peak) peak = a
                }
                pos += driftRate
            }
        }

        readFrames = min(writtenFrames.toDouble(), pos)
        bufferedMs = (writtenFrames - readFrames) * 1000.0 / sampleRate
        return Pair(peak, driftRate)
    }

    private fun sampleLinear(framePos: Double, channel: Int): Float {
        val i0 = floor(framePos).toLong()
        val i1 = i0 + 1L
        val frac = (framePos - i0).toFloat()
        val slot0 = (i0 % maxFrames).toInt() * channels + channel
        val slot1 = (i1 % maxFrames).toInt() * channels + channel
        val s0 = buf[slot0]
        val s1 = buf[slot1]
        return s0 + (s1 - s0) * frac
    }

    private fun clampGain(sample: Float, gain: Float): Float {
        val scaled = sample * gain
        return when {
            scaled > 1.0f -> 1.0f
            scaled < -1.0f -> -1.0f
            else -> scaled
        }
    }
}
