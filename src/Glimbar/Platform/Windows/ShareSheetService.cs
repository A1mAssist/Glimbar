using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Glimbar.App;
using WinRT;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;

namespace Glimbar.Platform.Windows;

internal sealed class ShareSheetService
{
	[ComImport]
	[Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8")]
	[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
	private interface IDataTransferManagerInterop
	{
		void GetForWindow(nint windowHandle, in Guid riid, out nint managerPointer);

		void ShowShareUIForWindow(nint windowHandle);
	}

	private static readonly Guid DataTransferManagerId = new Guid("A5CAEE9B-8708-49D1-8D36-67D25A8DA00C");

	private DataTransferManager? _manager;

	private IDataTransferManagerInterop? _interop;

	private IReadOnlyList<string> _paths = Array.Empty<string>();

	private nint _ownerWindow;

	public bool IsAvailable { get; private set; }

	public void InitializeForWindow(nint ownerWindow)
	{
		_ownerWindow = ownerWindow;
		try
		{
			_interop = DataTransferManager.As<IDataTransferManagerInterop>();
			_interop.GetForWindow(ownerWindow, in DataTransferManagerId, out var managerPointer);
			_manager = MarshalInterface<DataTransferManager>.FromAbi(managerPointer);
			Marshal.Release(managerPointer);
			_manager.DataRequested += OnDataRequested;
			IsAvailable = true;
		}
		catch (Exception exception)
		{
			AppLogger.Log("Share sheet unavailable: " + exception.Message);
			IsAvailable = false;
		}
	}

	public void ShowShareSheet(IReadOnlyList<string> paths)
	{
		if (!IsAvailable || _interop == null || paths.Count == 0)
		{
			return;
		}
		_paths = paths;
		try
		{
			_interop.ShowShareUIForWindow(_ownerWindow);
		}
		catch (Exception exception)
		{
			AppLogger.Log("Share sheet would not open: " + exception.Message);
		}
	}

	private void OnDataRequested(DataTransferManager sender, DataRequestedEventArgs args)
	{
		IReadOnlyList<string> paths = _paths;
		if (paths.Count != 0)
		{
			DataRequestDeferral deferral = args.Request.GetDeferral();
			_ = PopulateShareAsync(args.Request, paths, deferral);
		}
	}

	private static async Task PopulateShareAsync(DataRequest request, IReadOnlyList<string> paths, DataRequestDeferral deferral)
	{
		try
		{
			List<IStorageItem> items = new List<IStorageItem>();
			foreach (string path in paths)
			{
				try
				{
					if (Directory.Exists(path))
					{
						items.Add(await StorageFolder.GetFolderFromPathAsync(path));
					}
					else if (File.Exists(path))
					{
						items.Add(await StorageFile.GetFileFromPathAsync(path));
					}
				}
				catch (Exception exception)
				{
					AppLogger.Log("Share skipped " + path + ": " + exception.Message);
				}
			}
			if (items.Count == 0)
			{
				request.FailWithDisplayText("Those files are no longer there.");
				return;
			}
			DataPackagePropertySet properties = request.Data.Properties;
			string title;
			if (items.Count != 1)
			{
				title = $"{items.Count} items";
			}
			else
			{
				title = items[0].Name;
			}
			properties.Title = title;
			request.Data.SetStorageItems(items);
		}
		catch (Exception shareError)
		{
			AppLogger.Log("Share payload failed: " + shareError.Message);
			request.FailWithDisplayText("Those files could not be shared.");
		}
		finally
		{
			deferral.Complete();
		}
	}
}
