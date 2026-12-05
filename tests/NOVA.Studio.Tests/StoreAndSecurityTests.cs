using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

namespace NOVA.Studio.Tests;

[TestClass]
public sealed class StoreAndSecurityTests
{
    [TestMethod]
    public void StoreRoundtripHistoryAndPortableExportWork()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            Project project = Templates.Hardware("Prueba");
            string path = Path.Combine(Store.Projects, "test.json");
            Store.Save(project, path);
            Assert.AreEqual(project.Layers.Count, Store.Load(path).Layers.Count);

            History history = new();
            history.Push(project);
            project.Name = "Editado";
            project = history.Undo(project);
            Assert.AreEqual("Prueba", project.Name);
            project = history.Redo(project);
            Assert.AreEqual("Editado", project.Name);

            // Create valid tiny PNG asset
            string imgPath = Path.Combine(root, "asset_src.png");
            using (System.Drawing.Bitmap bmp = new(16, 16))
            {
                bmp.Save(imgPath, System.Drawing.Imaging.ImageFormat.Png);
            }
            string assetId = project.BackgroundAsset = Store.AddAsset(imgPath);

            string novaPath = Path.Combine(root, "test.nova");
            Store.Export(project, novaPath);
            Project imported = Store.Import(novaPath);
            Assert.AreNotEqual(assetId, imported.BackgroundAsset);
            CollectionAssert.AreEqual(
                File.ReadAllBytes(Store.Resolve(assetId)),
                File.ReadAllBytes(Store.Resolve(imported.BackgroundAsset)));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void SecurityTraversalAndWindowsReservedNamesAreBlocked()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string[] badAssets =
            [
                "../evil.png",
                "..\\evil.png",
                ".",
                "..",
                "a/b.png",
                "bad.png.",
                "bad.png ",
                new string('a', 201) + ".png",
                "CON",
                "con.png",
                "PRN.jpg",
                "AUX.gif",
                "NUL.bmp",
                "COM1.png",
                "LPT9.txt"
            ];

            foreach (string asset in badAssets)
            {
                Assert.ThrowsException<InvalidDataException>(() => Store.Resolve(asset), $"Should block: {asset}");
            }

            Assert.ThrowsException<InvalidDataException>(() => Store.Validate(new Project { Width = 999, Height = 480 }));
            Assert.ThrowsException<InvalidDataException>(() => Store.Validate(new Project { Name = "x", Layers = null! }));
            Assert.ThrowsException<InvalidDataException>(() => Store.Validate(new Project
            {
                Layers = [new Layer { X = double.NaN }]
            }));
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void AtomicWriteRecoversFromBackupAndHandlesDiskFullOrDenied()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        try
        {
            string atomicPath = Path.Combine(root, "atomic.json");
            Store.Atomic(atomicPath, "one");
            Store.Atomic(atomicPath, "two");
            Assert.AreEqual("one", File.ReadAllText(atomicPath + ".bak"));

            Assert.ThrowsException<IOException>(() =>
            {
                SafeFiles.AtomicCore(atomicPath, "broken", (s, b) =>
                {
                    s.Write(b, 0, 2);
                    throw new IOException("ERROR_DISK_FULL");
                });
            });
            Assert.AreEqual("two", File.ReadAllText(atomicPath));
            Assert.AreEqual(0, Directory.GetFiles(root, "atomic.json.*.tmp").Length);

            Assert.ThrowsException<UnauthorizedAccessException>(() =>
            {
                SafeFiles.AtomicCore(atomicPath, "denied", (_, _) => throw new UnauthorizedAccessException("denied"));
            });
            Assert.AreEqual("two", File.ReadAllText(atomicPath));

            string corruptedPath = Path.Combine(root, "repaired.json");
            Store.Atomic(corruptedPath, Store.Serialize(new Preferences { Brightness = 73 }));
            Store.Atomic(corruptedPath, "{corrupt");
            Preferences recovered = SafeFiles.Read<Preferences>(corruptedPath, Configuration.Normalize);
            Assert.AreEqual(73, recovered.Brightness);
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }

    [TestMethod]
    public void CopyLimitedBlocksOverSizedPayloadsRegardlessOfZipHeaders()
    {
        using MemoryStream input = new(new byte[1024]);
        using MemoryStream output = new();
        Assert.ThrowsException<InvalidDataException>(() => SafeFiles.CopyLimited(input, output, 100));
        Assert.AreEqual(0L, output.Length);
    }

    [TestMethod]
    public void NoticesExpireAutomaticallyAndCanBeDismissed()
    {
        while (SafeFiles.ActiveNotice(out _))
        {
            SafeFiles.DismissNotice();
        }

        SafeFiles.Notice("Aviso temporal", TimeSpan.FromMilliseconds(40));
        Assert.IsTrue(SafeFiles.ActiveNotice(out string msg));
        Assert.AreEqual("Aviso temporal", msg);

        Thread.Sleep(70);
        Assert.IsFalse(SafeFiles.ActiveNotice(out _));

        SafeFiles.Notice("Aviso descartable", TimeSpan.FromSeconds(10));
        Assert.IsTrue(SafeFiles.ActiveNotice(out _));
        SafeFiles.DismissNotice();
        Assert.IsFalse(SafeFiles.ActiveNotice(out _));
    }

    [TestMethod]
    public void StartupRecognizesBothComAndFileNotFoundForMissingScheduledTask()
    {
        Assert.IsTrue(Startup.IsTaskMissingException(new FileNotFoundException("missing task")));
        Assert.IsTrue(Startup.IsTaskMissingException(new COMException("not found", unchecked((int)0x80070002))));
        Assert.IsFalse(Startup.IsTaskMissingException(new UnauthorizedAccessException("access denied")));
    }

    [TestMethod]
    public void DeploymentDoesNotLeaveEmptyMigrationBackupFolder()
    {
        string root = TestHelpers.CreateIsolatedRoot();
        string oldRoot = Path.Combine(root, "legacy");
        Directory.CreateDirectory(Path.Combine(oldRoot, "data"));
        try
        {
            // No files in oldRoot\data => zero migration-backup-* dirs created
            int _ = Deployment.Configure(["--install-config", "--migrate", oldRoot]);
            Assert.AreEqual(0, Directory.GetDirectories(root, "migration-backup-*").Length);
        }
        finally
        {
            TestHelpers.CleanupRoot(root);
        }
    }
}
