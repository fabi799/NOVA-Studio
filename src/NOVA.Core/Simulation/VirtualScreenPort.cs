using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;

namespace Nova;

public sealed record UsbPacketLogEntry(
    DateTime UtcTimestamp,
    string CommandName,
    byte CommandCode,
    int X,
    int Y,
    int Width,
    int Height,
    int PayloadBytes);

public sealed record DiffComparisonResult(int TotalPixels, int MismatchedPixels)
{
    public bool ExactMatch => MismatchedPixels == 0;
}

/// <summary>
/// Full virtual Turing Smart Screen USB port implementing IScreenPort.
/// Decodes real 6-byte commands, 16-byte orientation packets, and partial/full RGB565 bitmap regions,
/// reconstructing the exact hardware framebuffer for live preview and automated verification.
/// </summary>
public sealed class VirtualScreenPort : IScreenPort
{
    private readonly object gate = new();
    private readonly Queue<UsbPacketLogEntry> packetLog = new(256);
    private readonly byte[] headerBuf = new byte[16];
    private int headerPos;
    private int expectedHeaderLen = 6;
    private int remainingPixelBytes;
    private int pendingX;
    private int pendingY;
    private int pendingEndX;
    private int pendingEndY;
    private int cursorX;
    private int cursorY;
    private bool hasPendingLowByte;
    private byte pendingLowByte;

    private ushort[] framebuffer = new ushort[320 * 480];

    public bool IsOpen { get; private set; }
    public bool SimulatedConnected { get; set; } = true;
    public bool InjectNextWriteError { get; set; }
    public int LatencyMs { get; set; }

    public int Width { get; private set; } = 320;
    public int Height { get; private set; } = 480;
    public int Orientation { get; private set; }
    public bool ScreenOn { get; private set; } = true;
    public int BrightnessPercent { get; private set; } = 55;
    public long TotalBytesReceived { get; private set; }
    public long TotalPacketsReceived { get; private set; }
    public long TotalBitmapRegionsReceived { get; private set; }

    public event Action? FramebufferUpdated;

    public void Open()
    {
        lock (gate)
        {
            if (!SimulatedConnected)
            {
                throw new IOException("Dispositivo virtual desconectado.");
            }
            IsOpen = true;
            ResetParser();
        }
    }

    public void Write(byte[] data, int offset, int count)
    {
        if (LatencyMs > 0)
        {
            Thread.Sleep(LatencyMs);
        }

        bool updated = false;
        lock (gate)
        {
            if (!IsOpen || !SimulatedConnected)
            {
                IsOpen = false;
                throw new IOException("Dispositivo virtual desconectado durante escritura.");
            }
            if (InjectNextWriteError)
            {
                InjectNextWriteError = false;
                throw new IOException("Error de comunicación USB simulado.");
            }

            TotalBytesReceived += count;
            int idx = offset;
            int end = offset + count;
            while (idx < end)
            {
                if (remainingPixelBytes > 0)
                {
                    int take = Math.Min(remainingPixelBytes, end - idx);
                    ConsumePixelBytes(data, idx, take);
                    idx += take;
                    remainingPixelBytes -= take;
                    if (remainingPixelBytes == 0)
                    {
                        updated = true;
                    }
                    continue;
                }

                // Accumulate command header bytes
                headerBuf[headerPos++] = data[idx++];
                if (headerPos == 6)
                {
                    byte cmd = headerBuf[5];
                    if (cmd == 121)
                    {
                        expectedHeaderLen = 16;
                    }
                    else
                    {
                        ProcessCommand6();
                        headerPos = 0;
                        expectedHeaderLen = 6;
                    }
                }
                else if (headerPos == expectedHeaderLen && expectedHeaderLen == 16)
                {
                    ProcessOrientation16();
                    headerPos = 0;
                    expectedHeaderLen = 6;
                    updated = true;
                }
            }
        }

        if (updated)
        {
            FramebufferUpdated?.Invoke();
        }
    }

    private void ProcessCommand6()
    {
        int x = (headerBuf[0] << 2) | (headerBuf[1] >> 6);
        int y = ((headerBuf[1] & 0x3F) << 4) | (headerBuf[2] >> 4);
        int ex = ((headerBuf[2] & 0x0F) << 6) | (headerBuf[3] >> 2);
        int ey = ((headerBuf[3] & 0x03) << 8) | headerBuf[4];
        byte cmd = headerBuf[5];

        TotalPacketsReceived++;
        switch (cmd)
        {
            case 108:
                ScreenOn = false;
                AppendLog("SCREEN_OFF", cmd, 0, 0, 0, 0, 0);
                break;
            case 109:
                ScreenOn = true;
                AppendLog("SCREEN_ON", cmd, 0, 0, 0, 0, 0);
                break;
            case 110:
                BrightnessPercent = Math.Clamp((int)Math.Round((255.0 - x) / 2.55), 0, 100);
                AppendLog($"BRIGHTNESS({BrightnessPercent}%)", cmd, x, 0, 0, 0, 0);
                break;
            case 197:
                int rw = Math.Max(0, ex - x + 1);
                int rh = Math.Max(0, ey - y + 1);
                int payload = rw * rh * 2;
                pendingX = x;
                pendingY = y;
                pendingEndX = ex;
                pendingEndY = ey;
                cursorX = x;
                cursorY = y;
                hasPendingLowByte = false;
                remainingPixelBytes = payload;
                TotalBitmapRegionsReceived++;
                AppendLog("BITMAP_REGION", cmd, x, y, rw, rh, payload);
                break;
            default:
                AppendLog($"CMD_{cmd}", cmd, x, y, ex, ey, 0);
                break;
        }
    }

    private void ProcessOrientation16()
    {
        TotalPacketsReceived++;
        Orientation = Math.Max(0, headerBuf[6] - 100);
        int w = (headerBuf[7] << 8) | headerBuf[8];
        int h = (headerBuf[9] << 8) | headerBuf[10];
        if ((w == 320 && h == 480) || (w == 480 && h == 320))
        {
            Width = w;
            Height = h;
            framebuffer = new ushort[w * h];
        }
        AppendLog($"ORIENTATION({Width}x{Height},r={Orientation})", 121, 0, 0, Width, Height, 10);
    }

    private void ConsumePixelBytes(byte[] data, int offset, int count)
    {
        int end = offset + count;
        int i = offset;
        while (i < end)
        {
            if (!hasPendingLowByte)
            {
                pendingLowByte = data[i++];
                hasPendingLowByte = true;
                if (i >= end)
                {
                    break;
                }
            }

            byte high = data[i++];
            hasPendingLowByte = false;
            ushort rgb565 = (ushort)(pendingLowByte | (high << 8));

            if (cursorX >= 0 && cursorX < Width && cursorY >= 0 && cursorY < Height)
            {
                framebuffer[cursorY * Width + cursorX] = rgb565;
            }
            cursorX++;
            if (cursorX > pendingEndX)
            {
                cursorX = pendingX;
                cursorY++;
            }
        }
    }

    private void AppendLog(string name, byte code, int x, int y, int w, int h, int payloadBytes)
    {
        packetLog.Enqueue(new UsbPacketLogEntry(DateTime.UtcNow, name, code, x, y, w, h, payloadBytes));
        while (packetLog.Count > 200)
        {
            packetLog.Dequeue();
        }
    }

    private void ResetParser()
    {
        headerPos = 0;
        expectedHeaderLen = 6;
        remainingPixelBytes = 0;
        hasPendingLowByte = false;
    }

    public UsbPacketLogEntry[] GetPacketLog()
    {
        lock (gate)
        {
            return packetLog.ToArray();
        }
    }

    public void ClearPacketLog()
    {
        lock (gate)
        {
            packetLog.Clear();
        }
    }

    public byte[] ReconstructBgra32()
    {
        lock (gate)
        {
            byte[] bgra = new byte[Width * Height * 4];
            for (int i = 0; i < framebuffer.Length; i++)
            {
                ushort p = framebuffer[i];
                int dst = i * 4;
                bgra[dst] = (byte)((p & 0x1F) << 3);
                bgra[dst + 1] = (byte)(((p >> 5) & 0x3F) << 2);
                bgra[dst + 2] = (byte)(((p >> 11) & 0x1F) << 3);
                bgra[dst + 3] = 255;
            }
            return bgra;
        }
    }

    /// <summary>
    /// Compares a rendered BGRA32 frame (quantized to RGB565 identically to Protocol.Rgb565)
    /// pixel-for-pixel against the framebuffer reconstructed from received differential USB packets.
    /// </summary>
    public DiffComparisonResult CompareAgainstRenderedBgra(byte[] renderedBgra, int width, int height)
    {
        lock (gate)
        {
            if (width != Width || height != Height || renderedBgra.Length < width * height * 4)
            {
                return new DiffComparisonResult(width * height, width * height);
            }

            int total = width * height;
            int mismatches = 0;
            for (int i = 0; i < total; i++)
            {
                int src = i * 4;
                ushort expected = (ushort)(((renderedBgra[src + 2] >> 3) << 11) |
                                           ((renderedBgra[src + 1] >> 2) << 5) |
                                           (renderedBgra[src] >> 3));
                if (framebuffer[i] != expected)
                {
                    mismatches++;
                }
            }
            return new DiffComparisonResult(total, mismatches);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            IsOpen = false;
            ResetParser();
        }
    }
}
