using System;
using System.Diagnostics;

namespace Nova;

public static class LaunchPolicy
{
	public static bool IsStartup(string[] args)
	{
		return args.Contains("--startup", StringComparer.OrdinalIgnoreCase);
	}

	public static bool Hidden(string[] args, bool requested)
	{
		return IsStartup(args) & requested;
	}

	public static bool RevealExisting(string[] args)
	{
		return !IsStartup(args);
	}

	public static ProcessPriorityClass ResolvePriority(string requested, bool gaming, string profile)
	{
		bool flag = !Enum.TryParse<ProcessPriorityClass>(requested, ignoreCase: true, out var result);
		if (!flag)
		{
			bool flag2;
			switch (result)
			{
			case ProcessPriorityClass.Normal:
			case ProcessPriorityClass.Idle:
			case ProcessPriorityClass.High:
			case ProcessPriorityClass.BelowNormal:
			case ProcessPriorityClass.AboveNormal:
				flag2 = true;
				break;
			default:
				flag2 = false;
				break;
			}
			flag = !flag2;
		}
		if (flag)
		{
			result = ProcessPriorityClass.BelowNormal;
		}
		if ((result == ProcessPriorityClass.High || result == ProcessPriorityClass.AboveNormal) ? true : false)
		{
			return result;
		}
		if (!gaming && !PerformanceOptions.IsEfficiencyProfile(profile))
		{
			return result;
		}
		return ProcessPriorityClass.BelowNormal;
	}

	public static int TaskPriority(ProcessPriorityClass priority)
	{
		return priority switch
		{
			ProcessPriorityClass.High => 1, 
			ProcessPriorityClass.AboveNormal => 3, 
			ProcessPriorityClass.Normal => 5, 
			ProcessPriorityClass.BelowNormal => 7, 
			_ => 9, 
		};
	}
}
