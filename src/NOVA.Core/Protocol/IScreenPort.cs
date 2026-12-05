using System;

namespace Nova;

public interface IScreenPort : IDisposable
{
	bool IsOpen { get; }

	void Open();

	void Write(byte[] buffer, int offset, int count);
}
