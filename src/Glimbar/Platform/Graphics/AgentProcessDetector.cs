using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.InteropServices;
using Glimbar.App;
using Glimbar.Platform.Interop;

namespace Glimbar.Platform.Graphics;

internal static class AgentProcessDetector
{
	private const int AddressFamilyIPv4 = 2;

	private const int TcpTableOwnerPidConnections = 4;

	private static readonly HashSet<string> _agentProcessNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"curl.exe",
		"bash.exe",
		"sh.exe",
		"dash.exe",
		"zsh.exe",
		"cmd.exe",
		"powershell.exe",
		"pwsh.exe",
		"conhost.exe",
		"env.exe",
		"wsl.exe"
	};

	[DllImport("iphlpapi.dll", EntryPoint = "GetExtendedTcpTable", SetLastError = true)]
	private static extern uint GetExtendedTcpTable(nint table, ref int size, bool order, int addressFamily, int tableClass, uint reserved);

	public static int? FindLoopbackClientProcessId(IPEndPoint? clientEndPoint, int serverPort)
	{
		if (clientEndPoint == null || !IPAddress.IsLoopback(clientEndPoint.Address))
		{
			return null;
		}
		try
		{
			return FindProcessByLocalPort(clientEndPoint.Port, serverPort);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Agent process: " + exception.Message);
			return null;
		}
	}

	public static int? FindAgentProcessId(int clientProcessId)
	{
		try
		{
			return FindAncestorOutsideAgentHosts(clientProcessId);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Agent process: " + exception.Message);
			return null;
		}
	}

	private static int? FindProcessByLocalPort(int localPort, int remotePort)
	{
		int tableSize = 0;
		GetExtendedTcpTable(0, ref tableSize, false, 2, 4, 0u);
		nint tcpTable = Marshal.AllocHGlobal(tableSize);
		try
		{
			if (GetExtendedTcpTable(tcpTable, ref tableSize, false, 2, 4, 0u) != 0)
			{
				return null;
			}
			int rowCount = Marshal.ReadInt32(tcpTable);
			for (int index = 0; index < rowCount; index++)
			{
				nint row = tcpTable + 4 + index * 24;
				int rowLocalPort = SwapPortBytes(Marshal.ReadInt32(row + 8));
				int rowRemotePort = SwapPortBytes(Marshal.ReadInt32(row + 16));
				if (rowLocalPort == localPort && rowRemotePort == remotePort)
				{
					return Marshal.ReadInt32(row + 20);
				}
			}
			return null;
		}
		finally
		{
			Marshal.FreeHGlobal(tcpTable);
		}
	}

	private static int SwapPortBytes(int value)
	{
		return ((value & 0xFF) << 8) | ((value >> 8) & 0xFF);
	}

	private static int? FindAncestorOutsideAgentHosts(int processId)
	{
		var processes = ProcessSnapshot.ReadProcessTable();
		for (int index = 0; index < 10; index++)
		{
			if (!processes.TryGetValue(processId, out var process))
			{
				return null;
			}
			if (!_agentProcessNames.Contains(process.Exe))
			{
				return processId;
			}
			if (process.Parent == processId || process.Parent <= 4)
			{
				return null;
			}
			processId = process.Parent;
		}
		return null;
	}
}
