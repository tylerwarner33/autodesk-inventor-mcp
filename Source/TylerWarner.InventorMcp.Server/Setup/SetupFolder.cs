using System.Diagnostics;
using System.Runtime.InteropServices;

using Microsoft.Win32.SafeHandles;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	The folder operations of <see cref="PackageSetup"/>.
/// </summary>
internal static class SetupFolder
{
	private const uint ShareAll = 0x7;
	private const uint OpenExisting = 3;
	private const uint BackupSemantics = 0x02000000;

	private static readonly TimeSpan _retryInterval = TimeSpan.FromMilliseconds(250);

	/// <summary>
	/// 	Copies a folder with all that it holds.
	/// </summary>
	/// <param name="source">
	/// 	The folder to copy.
	/// </param>
	/// <param name="target">
	/// 	The new folder.
	/// </param>
	/// <param name="include">
	/// 	Selects the files by their path in the source folder. Null copies each file.
	/// </param>
	public static void Copy(string source, string target, Func<string, bool>? include = null)
	{
		foreach (string file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
		{
			string relative = Path.GetRelativePath(source, file);

			if (include?.Invoke(relative) is false)
				continue;

			string copy = Path.Combine(target, relative);
			_ = Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
			File.Copy(file, copy, overwrite: true);
		}
	}

	/// <summary>
	/// 	Moves a folder. Windows refuses it while a program uses a file in the folder, and then nothing changes.
	/// </summary>
	/// <param name="source">
	/// 	The folder to move.
	/// </param>
	/// <param name="target">
	/// 	The new path, on the same drive.
	/// </param>
	/// <param name="wait">
	/// 	The time to try again, because a program that just ended or a virus scan can hold a file for a moment.
	/// </param>
	/// <returns>
	/// 	False when a program uses the folder.
	/// </returns>
	public static bool TryMove(string source, string target, TimeSpan wait)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();

		while (true)
		{
			try
			{
				Directory.Move(source, target);

				return true;
			}
			catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
			{
				if (stopwatch.Elapsed >= wait)
					return false;

				Thread.Sleep(_retryInterval);
			}
		}
	}

	/// <summary>
	/// 	Deletes a folder that no program uses, or leaves it complete.
	/// </summary>
	/// <remarks>
	/// 	The move comes first, because a delete file by file leaves a broken folder when a program uses one file.
	/// </remarks>
	/// <param name="path">
	/// 	The folder.
	/// </param>
	/// <param name="wait">
	/// 	The time to try again.
	/// </param>
	/// <returns>
	/// 	False when a program uses the folder.
	/// </returns>
	public static bool TryDelete(string path, TimeSpan wait)
	{
		string moved = $"{path}.deleting-{Guid.NewGuid():N}";

		if (TryMove(path, moved, wait) is false)
			return false;

		DeleteUnused(moved);

		return true;
	}

	/// <summary>
	/// 	Deletes a folder that nothing needs any more. A file that a virus scan holds stays, and does no harm.
	/// </summary>
	/// <param name="path">
	/// 	The folder.
	/// </param>
	public static void DeleteUnused(string path)
	{
		try
		{
			Directory.Delete(path, recursive: true);
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			// The work is done. A failure here must not stop it or report it as failed.
		}
	}

	/// <summary>
	/// 	Tells if a path is a folder link, and not a folder.
	/// </summary>
	/// <param name="path">
	/// 	The path.
	/// </param>
	/// <returns>
	/// 	False also when nothing exists at the path.
	/// </returns>
	public static bool IsLink(string path) => new DirectoryInfo(path) is { Exists: true, LinkTarget: not null };

	/// <summary>
	/// 	Makes the new folder link beside the current one, which does not change. <see cref="ActivateLink"/> puts it in place.
	/// </summary>
	/// <remarks>
	/// 	A junction, because a symbolic link needs an administrator. .NET has no method for a junction.
	/// 	The command gets only names, so no character of a user name can change it.
	/// </remarks>
	/// <param name="root">
	/// 	The folder that holds the link.
	/// </param>
	/// <param name="name">
	/// 	The name of the link.
	/// </param>
	/// <param name="target">
	/// 	The path of the target in <paramref name="root"/>.
	/// </param>
	/// <exception cref="InvalidOperationException">
	/// 	The path of the link is a folder, or Windows did not make the link.
	/// </exception>
	public static void PrepareLink(string root, string name, string target)
	{
		string link = Path.Combine(root, name);
		string newLink = NewLink(link);

		if (Directory.Exists(link) && IsLink(link) is false)
			throw new InvalidOperationException($"'{link}' is a folder, not a link. Delete it, and run the command again.");

		if (Directory.Exists(newLink))
			Directory.Delete(newLink);

		ProcessStartInfo startInfo = new(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /c mklink /J \"{Path.GetFileName(newLink)}\" \"{target}\"")
		{
			UseShellExecute = false,
			CreateNoWindow = true,
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			WorkingDirectory = root
		};

		using Process process = Process.Start(startInfo) ?? throw new InvalidOperationException("Windows did not start cmd.exe.");
		Task<string> error = process.StandardError.ReadToEndAsync();
		_ = process.StandardOutput.ReadToEnd();
		process.WaitForExit();

		if (process.ExitCode != 0)
			throw new InvalidOperationException($"Windows did not make the folder link '{link}'. {error.GetAwaiter().GetResult().Trim()}");
	}

	/// <summary>
	/// 	Puts the link of <see cref="PrepareLink"/> in the place of the current one.
	/// </summary>
	/// <param name="link">
	/// 	The full path of the link.
	/// </param>
	public static void ActivateLink(string link)
	{
		if (Directory.Exists(link))
			Directory.Delete(link);

		Directory.Move(NewLink(link), link);
	}

	/// <summary>
	/// 	Deletes a link, and one that <see cref="PrepareLink"/> made and nothing activated. The target stays.
	/// </summary>
	/// <param name="link">
	/// 	The full path of the link.
	/// </param>
	public static void DeleteLink(string link)
	{
		foreach (string path in (string[])[link, NewLink(link)])
		{
			if (IsLink(path))
				Directory.Delete(path);
		}
	}

	/// <summary>
	/// 	Finds where Windows really puts a new folder.
	/// </summary>
	/// <remarks>
	/// 	An app from the Microsoft Store can get a private copy of the application data, and its terminal too.
	/// 	Inventor and the clients do not see that copy.
	/// </remarks>
	/// <param name="parent">
	/// 	The folder that gets the new folder. This makes it when it does not exist.
	/// </param>
	/// <returns>
	/// 	True when only the app that runs this process sees the new folder.
	/// </returns>
	public static bool IsPrivateToApp(string parent)
	{
		string probe = Path.Combine(parent, $"setup-{Guid.NewGuid():N}");
		string? highestNew = HighestMissing(parent);
		_ = Directory.CreateDirectory(probe);

		try
		{
			using SafeFileHandle handle = CreateFile(probe, 0, ShareAll, 0, OpenExisting, BackupSemantics, 0);
			char[] buffer = new char[32768];
			uint length = handle.IsInvalid ? 0 : GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Length, 0);

			return IsPrivatePath(new string(buffer, 0, (int)Math.Min(length, (uint)buffer.Length)));
		}
		finally
		{
			// A stopped setup leaves nothing.
			Directory.Delete(probe);

			if (highestNew is not null)
				Directory.Delete(highestNew, recursive: true);
		}
	}

	/// <summary>
	/// 	Tells if a path is in the private application data of a Microsoft Store app.
	/// </summary>
	/// <param name="path">
	/// 	The real path.
	/// </param>
	/// <returns>
	/// 	True for the private copy.
	/// </returns>
	internal static bool IsPrivatePath(string path) =>
		path.Contains(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase)
		&& path.Contains(@"\LocalCache\", StringComparison.OrdinalIgnoreCase);

	private static string NewLink(string link) => $"{link}.new";

	private static string? HighestMissing(string path)
	{
		string? missing = null;

		for (string? folder = path; folder is not null && Directory.Exists(folder) is false; folder = Path.GetDirectoryName(folder))
			missing = folder;

		return missing;
	}

	[DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern SafeFileHandle CreateFile(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

	[DllImport("kernel32.dll", EntryPoint = "GetFinalPathNameByHandleW", CharSet = CharSet.Unicode, SetLastError = true)]
	[DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
	private static extern uint GetFinalPathNameByHandle(SafeFileHandle file, [Out] char[] path, uint length, uint flags);
}
