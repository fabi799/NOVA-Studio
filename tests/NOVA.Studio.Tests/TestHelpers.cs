using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Nova;

[assembly: DoNotParallelize]

namespace NOVA.Studio.Tests;

internal static class TestHelpers
{
    public static string CreateIsolatedRoot(string prefix = "nova_test_")
    {
        string path = Path.Combine(Path.GetTempPath(), prefix + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(path);
        Store.Root = path;
        Store.Init();
        return path;
    }

    public static void CleanupRoot(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch
        {
        }
    }

    public static void RunSta(Action action)
    {
        Exception? failure = null;
        Thread t = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (failure != null)
        {
            throw new AggregateException(failure);
        }
    }

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 4000)
    {
        long deadline = Environment.TickCount64 + timeoutMs;
        while (!condition())
        {
            if (Environment.TickCount64 >= deadline)
            {
                throw new TimeoutException($"Condition not satisfied within {timeoutMs} ms");
            }
            await Task.Delay(25);
        }
    }
}
