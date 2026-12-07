using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

internal sealed class FakePort : IScreenPort
{
    public bool Disposed;
    public int DelayMs { get; set; }
    public Action? BeforeWrite;
    public long BytesWritten;
    public int Writes;
    public readonly List<byte[]> Packets = new();
    public bool IsOpen { get; private set; }

    public void Open() => IsOpen = true;

    public void Write(byte[] data, int offset, int count)
    {
        if (!IsOpen)
        {
            throw new IOException("Puerto falso cerrado");
        }
        BeforeWrite?.Invoke();
        BytesWritten += count;
        Writes++;
        byte[] copy = new byte[count];
        Buffer.BlockCopy(data, offset, copy, 0, count);
        lock (Packets)
        {
            Packets.Add(copy);
        }
        if (DelayMs > 0)
        {
            Thread.Sleep(DelayMs);
        }
    }

    public void Dispose()
    {
        IsOpen = false;
        Disposed = true;
    }
}

[TestClass]
public sealed class ProtocolAndDeviceTests
{
    [TestMethod]
    public void ProtocolCommandsAndRgb565EncodeAccurately()
    {
        CollectionAssert.AreEqual(
            new byte[] { 0, 0, 4, 253, 223, 197 },
            Protocol.Command(197, 0, 0, 319, 479));

        CollectionAssert.AreEqual(
            new byte[] { 0, 248, 224, 7, 31, 0 },
            Protocol.Rgb565(new byte[] { 0, 0, 255, 255, 0, 255, 0, 255, 255, 0, 0, 255 }, 3, 0, 0, 3, 1));

        byte[] orient = Protocol.Orientation(320, 480, 0);
        Assert.AreEqual(16, orient.Length);
        Assert.AreEqual(121, orient[5]);
        Assert.AreEqual(100, orient[6]);
        Assert.AreEqual(1, orient[7]);
        Assert.AreEqual(64, orient[8]);
        Assert.AreEqual(1, orient[9]);
        Assert.AreEqual(224, orient[10]);
    }

    [TestMethod]
    public async Task DeviceSendsFullSkipsIdenticalAndSendsPartial()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            RuntimeState.Options.Paused = false;
            RuntimeState.Options.ScreenOff = false;
            RuntimeState.OutputOff = false;

            FakePort port = new();
            Preferences prefs = new() { Simulation = false, Port = "FAKE1", Brightness = 75, Orientation = 0 };
            using Device dev = new(prefs, _ => port, () => "FAKE1");

            byte[] frame = new byte[320 * 480 * 4];
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1);
            long afterFirst = dev.BytesSent;
            Assert.IsTrue(afterFirst > 300000L, $"Expected > 300000 B, got {afterFirst}");

            // Identical frame should be skipped
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await Task.Delay(120);
            Assert.AreEqual(1L, dev.FramesSent);

            // Partial small patch
            frame[0] = 255;
            dev.Submit((byte[])frame.Clone(), 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 2);
            long partialDelta = dev.BytesSent - afterFirst;
            Assert.IsTrue(partialDelta < 1000L, $"Expected partial < 1000 B, got {partialDelta}");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task DeviceRecoversFromMidWriteDisconnectionAndRejectsInvalidFrame()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            int attempt = 0;
            List<FakePort> ports = new();
            Preferences prefs = new() { Simulation = false, Port = "FAKE2" };
            using Device dev = new(prefs, _ =>
            {
                attempt++;
                FakePort fp = new();
                if (attempt == 1)
                {
                    fp.BeforeWrite = () => throw new IOException("Cable desconectado");
                }
                ports.Add(fp);
                return fp;
            }, () => "FAKE2");

            Assert.ThrowsException<ArgumentException>(() => dev.Submit(new byte[100], 10, 10));

            byte[] valid = new byte[320 * 480 * 4];
            dev.Submit(valid, 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1, 5000);
            Assert.IsTrue(ports.Count >= 2, $"Expected >= 2 ports, got {ports.Count}");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public async Task DeviceRunsOnDedicatedThreadIndependentOfThreadPool()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            RuntimeState.Options.SendHz = 30;
            string? capturedThreadName = null;
            bool capturedIsThreadPool = true;
            Preferences prefs = new() { Simulation = false, Port = "DEDICATED" };

            using Device dev = new(prefs, _ =>
            {
                capturedThreadName = System.Threading.Thread.CurrentThread.Name;
                capturedIsThreadPool = System.Threading.Thread.CurrentThread.IsThreadPoolThread;
                return new FakePort();
            }, () => "DEDICATED");

            byte[] frame = new byte[320 * 480 * 4];
            dev.Submit(frame, 320, 480);
            await TestHelpers.WaitUntilAsync(() => dev.FramesSent >= 1, 5000);

            Assert.AreEqual("NOVA-USB-Device", capturedThreadName);
            Assert.IsFalse(capturedIsThreadPool, "USB Device loop must run on a dedicated thread, not the ThreadPool.");
            Assert.IsFalse(dev.HasPendingFrame, "HasPendingFrame must clear once the dedicated USB thread consumes the frame.");
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }
}
