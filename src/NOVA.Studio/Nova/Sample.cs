using System;

namespace Nova;

public sealed record Sample(DateTime Time, double Cpu, double RamMiB, double PrivateMiB, int Threads, double? GpuMaxEnginePercent, double? VramMiB, long Allocated, int GC0, int GC1, int GC2, ulong ReadOps, ulong WriteOps, ulong ReadBytes, ulong WriteBytes);
