using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Glimbar.Recovery;

public static class RawData
{
	public static byte[] LoadEmbedded(Assembly assembly, string resourceName)
	{
		ArgumentNullException.ThrowIfNull(assembly);
		ArgumentException.ThrowIfNullOrEmpty(resourceName);

		using Stream? stream = assembly.GetManifestResourceStream(resourceName);
		if (stream is null)
		{
			throw new InvalidOperationException(
				$"Embedded resource '{resourceName}' was not found in '{assembly.GetName().Name}'.");
		}

		using MemoryStream buffer = new(checked((int)stream.Length));
		stream.CopyTo(buffer);
		return buffer.ToArray();
	}

	public static T Read<T>(byte[] data) where T : unmanaged
	{
		ArgumentNullException.ThrowIfNull(data);

		var expectedSize = Unsafe.SizeOf<T>();
		if (data.Length != expectedSize)
		{
			throw new ArgumentException(
				$"Expected {expectedSize} bytes for {typeof(T).FullName}, got {data.Length}.",
				nameof(data));
		}

		return MemoryMarshal.Read<T>(data);
	}
}
