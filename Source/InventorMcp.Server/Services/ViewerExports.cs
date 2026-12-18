using System.Text.RegularExpressions;

namespace InventorMcp.Server.Services;

/// <summary>
/// 	The SVF exports of the model viewer: one folder for each export, under <c>%LOCALAPPDATA%\InventorMcp\Viewer</c>.
/// </summary>
/// <remarks>
/// 	The export tool writes a folder, and the file tool reads from it. Claude Desktop can send the two calls to two
/// 	server processes, so the export is found again from its folder name, with no state in memory.
/// 	See <c>Docs/Tools.md</c>, "See a model in the viewer".
/// </remarks>
internal static partial class ViewerExports
{
	/// <summary>
	/// 	The time that an export stays on disk. Each new export deletes the older ones.
	/// </summary>
	public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

	/// <summary>
	/// 	The files of an export that the viewer does not read, so the file tool does not send them.
	/// </summary>
	private static readonly HashSet<string> _notForViewer = new(["properties.db", "lmv.log", "bubble.json"], StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 	The folder of all exports. Tests set another folder.
	/// </summary>
	public static string Root { get; set; } = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"InventorMcp",
		"Viewer");

	/// <summary>
	/// 	Makes the name and the folder of a new export.
	/// </summary>
	/// <returns>
	/// 	The export ID and its folder, which does not exist yet.
	/// </returns>
	public static (string ExportId, string Folder) NewExport()
	{
		string exportId = Guid.NewGuid().ToString("N");

		return (exportId, Path.Combine(Root, exportId));
	}

	/// <summary>
	/// 	Deletes the exports that are older than <see cref="Lifetime"/>.
	/// </summary>
	/// <param name="now">
	/// 	The current time.
	/// </param>
	public static void DeleteOld(DateTimeOffset now)
	{
		if (Directory.Exists(Root) is false)
			return;

		foreach (string folder in Directory.EnumerateDirectories(Root).Where(static folder => ExportIdPattern().IsMatch(Path.GetFileName(folder))))
		{
			try
			{
				if (now.UtcDateTime - Directory.GetLastWriteTimeUtc(folder) > Lifetime)
					Directory.Delete(folder, recursive: true);
			}
			catch (IOException)
			{
				// A panel still reads this export. The next export deletes it.
			}
			catch (UnauthorizedAccessException)
			{
				// A file of the export is in use. The next export deletes it.
			}
		}
	}

	/// <summary>
	/// 	Finds the model of an export: the folder of its SVF file, and the name of that file.
	/// </summary>
	/// <param name="exportId">
	/// 	The export ID from <see cref="NewExport"/>.
	/// </param>
	/// <returns>
	/// 	The model, or null when the ID is not valid or the export has no SVF file.
	/// </returns>
	public static ViewerModel? FindModel(string? exportId)
	{
		if (exportId is null || ExportIdPattern().IsMatch(exportId) is false)
			return null;

		string folder = Path.Combine(Root, exportId);

		if (Directory.Exists(folder) is false)
			return null;

		// The translator writes the model to output\1\. The search does not depend on that layout.
		string? svf = Directory.EnumerateFiles(folder, "*.svf", SearchOption.AllDirectories).Order(StringComparer.Ordinal).FirstOrDefault();

		if (svf is null)
			return null;

		string modelFolder = Path.GetDirectoryName(svf)!;
		ViewerFile[] files =
		[
			.. Directory.EnumerateFiles(modelFolder, "*", SearchOption.AllDirectories)
				.Where(static file => _notForViewer.Contains(Path.GetFileName(file)) is false)
				.Select(file => new ViewerFile(Path.GetRelativePath(modelFolder, file).Replace('\\', '/'), new FileInfo(file).Length))
				.OrderBy(static file => file.Path, StringComparer.Ordinal)
		];

		return new ViewerModel(exportId, modelFolder, Path.GetFileName(svf), files);
	}

	/// <summary>
	/// 	Finds the full path of one file of a model, only when the viewer can ask for it.
	/// </summary>
	/// <param name="model">
	/// 	The model from <see cref="FindModel"/>.
	/// </param>
	/// <param name="path">
	/// 	The path that the viewer asks for, relative to the folder of the SVF file.
	/// </param>
	/// <returns>
	/// 	The full path, or null when the path leaves the folder, names a file that the viewer does not read, or does not
	/// 	exist.
	/// </returns>
	public static string? ResolveFile(ViewerModel model, string? path)
	{
		if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path))
			return null;

		string full = Path.GetFullPath(Path.Combine(model.Folder, path));
		string relative = Path.GetRelativePath(model.Folder, full);

		if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative))
			return null;

		if (_notForViewer.Contains(Path.GetFileName(full)) || File.Exists(full) is false)
			return null;

		return full;
	}

	[GeneratedRegex("^[0-9a-f]{32}$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex ExportIdPattern();
}

/// <summary>
/// 	The model of one export.
/// </summary>
/// <param name="ExportId">
/// 	The export ID.
/// </param>
/// <param name="Folder">
/// 	The folder of the SVF file.
/// </param>
/// <param name="Entry">
/// 	The name of the SVF file, which the viewer loads first.
/// </param>
/// <param name="Files">
/// 	The files that the viewer can ask for.
/// </param>
internal sealed record ViewerModel(string ExportId, string Folder, string Entry, IReadOnlyList<ViewerFile> Files);

/// <summary>
/// 	One file of a model.
/// </summary>
/// <param name="Path">
/// 	The path relative to the folder of the SVF file, with forward slashes.
/// </param>
/// <param name="Bytes">
/// 	The size on disk.
/// </param>
internal sealed record ViewerFile(string Path, long Bytes);
