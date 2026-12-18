using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace InventorMcp.Server.Services;

/// <summary>
/// 	The SVF exports of the model viewer: one folder for each model, under <c>%LOCALAPPDATA%\InventorMcp\Viewer</c>.
/// </summary>
/// <remarks>
/// 	<para>
/// 		The export tool writes a folder, and the file tool reads from it. Claude Desktop can send the two calls to two
/// 		server processes, so the export is found again from its folder name, with no state in memory.
/// 	</para>
/// 	<para>
/// 		The folder name comes from the document name, so a new export of a model replaces the earlier one, and the
/// 		folder keeps only the files that the viewer reads. The server start and each export delete the folders older
/// 		than <see cref="Lifetime"/>. See <c>Docs/Tools.md</c>, "See a model in the viewer".
/// 	</para>
/// </remarks>
internal static partial class ViewerExports
{
	/// <summary>
	/// 	The time that an export stays on disk.
	/// </summary>
	public static readonly TimeSpan Lifetime = TimeSpan.FromDays(1);

	/// <summary>
	/// 	The file of an export that lists the files of the model: the document and each file that it references.
	/// </summary>
	private const string FileList = "files.txt";

	/// <summary>
	/// 	The files of an export that the viewer does not read, so the file tool does not send them.
	/// </summary>
	private static readonly HashSet<string> _notForViewer = new(["properties.db", "lmv.log", "bubble.json", FileList], StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 	The folder of all exports. Tests set another folder.
	/// </summary>
	public static string Root { get; set; } = Path.Combine(
		Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
		"InventorMcp",
		"Viewer");

	/// <summary>
	/// 	Finds the export ID of a model: the same document name always gives the same ID.
	/// </summary>
	/// <param name="documentName">
	/// 	The full document name of the model.
	/// </param>
	/// <returns>
	/// 	32 lowercase hexadecimal characters.
	/// </returns>
	public static string ExportIdFor(string documentName) =>
		Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(documentName.ToUpperInvariant())))[..32];

	/// <summary>
	/// 	Finds the folder that the translator writes to. The export moves the model from it to the export folder only
	/// 	when the translator succeeds, so a failed export keeps the earlier one.
	/// </summary>
	/// <param name="exportId">
	/// 	The export ID from <see cref="ExportIdFor"/>.
	/// </param>
	/// <returns>
	/// 	The folder, which does not exist.
	/// </returns>
	public static string NewWorkFolder(string exportId)
	{
		string folder = Path.Combine(Root, exportId + ".new");

		if (Directory.Exists(folder))
			Directory.Delete(folder, recursive: true);

		return folder;
	}

	/// <summary>
	/// 	Replaces the export of a model with the model in a work folder, keeps only the files that the viewer reads, and
	/// 	saves the list of the files of the model.
	/// </summary>
	/// <param name="exportId">
	/// 	The export ID from <see cref="ExportIdFor"/>.
	/// </param>
	/// <param name="workFolder">
	/// 	The folder from <see cref="NewWorkFolder"/>, after the translator wrote to it.
	/// </param>
	/// <param name="modelFiles">
	/// 	The full paths of the document and of each file that it references.
	/// </param>
	/// <returns>
	/// 	The model, or null when the translator wrote no SVF file.
	/// </returns>
	public static ViewerModel? Replace(string exportId, string workFolder, IReadOnlyList<string> modelFiles)
	{
		try
		{
			// The translator writes the model to output\1\. The search does not depend on that layout.
			string? svf = Directory.Exists(workFolder)
				? Directory.EnumerateFiles(workFolder, "*.svf", SearchOption.AllDirectories).Order(StringComparer.Ordinal).FirstOrDefault()
				: null;

			if (svf is null)
				return null;

			string folder = Path.Combine(Root, exportId);

			if (Directory.Exists(folder))
				Directory.Delete(folder, recursive: true);

			Directory.Move(Path.GetDirectoryName(svf)!, folder);

			foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Where(static file => _notForViewer.Contains(Path.GetFileName(file))))
				File.Delete(file);

			ViewerModel? model = FindModel(exportId);

			// The list is written after the SVF file, so its time is not the time of the export.
			if (model is not null)
				File.WriteAllLines(Path.Combine(folder, FileList), modelFiles);

			return model;
		}
		finally
		{
			DeleteWorkFolder(workFolder);
		}
	}

	/// <summary>
	/// 	Deletes a work folder, after a failed export or after <see cref="Replace"/> moved the model out of it.
	/// </summary>
	/// <param name="workFolder">
	/// 	The folder from <see cref="NewWorkFolder"/>.
	/// </param>
	public static void DeleteWorkFolder(string workFolder)
	{
		if (Directory.Exists(workFolder))
			Directory.Delete(workFolder, recursive: true);
	}

	/// <summary>
	/// 	Finds the export of a model when no file of the model changed after the export: the document, and each file
	/// 	that it references. An assembly file does not change when one of its parts changes, so each file is checked.
	/// </summary>
	/// <param name="documentName">
	/// 	The full document name of the model.
	/// </param>
	/// <returns>
	/// 	The model, or null when there is no export, it has no list of files, or a file changed or does not exist.
	/// </returns>
	public static ViewerModel? FindUnchanged(string documentName)
	{
		if (FindModel(ExportIdFor(documentName)) is not { } model)
			return null;

		string list = Path.Combine(model.Folder, FileList);

		if (File.Exists(list) is false)
			return null;

		string[] files = File.ReadAllLines(list);
		bool unchanged = files.Length > 0
			&& files.All(file => File.Exists(file) && File.GetLastWriteTimeUtc(file) <= model.ExportedAt.UtcDateTime);

		return unchanged ? model : null;
	}

	/// <summary>
	/// 	Deletes the exports that are older than <see cref="Lifetime"/>, and the work folders that a stopped export left.
	/// </summary>
	/// <param name="now">
	/// 	The current time.
	/// </param>
	public static void DeleteOld(DateTimeOffset now)
	{
		if (Directory.Exists(Root) is false)
			return;

		foreach (string folder in Directory.EnumerateDirectories(Root).Where(static folder => FolderPattern().IsMatch(Path.GetFileName(folder))))
		{
			try
			{
				if (now.UtcDateTime - Directory.GetLastWriteTimeUtc(folder) > Lifetime)
					Directory.Delete(folder, recursive: true);
			}
			catch (IOException)
			{
				// A panel still reads this export. A later cleanup deletes it.
			}
			catch (UnauthorizedAccessException)
			{
				// A file of the export is in use. A later cleanup deletes it.
			}
		}
	}

	/// <summary>
	/// 	Finds the model of an export: the folder of its SVF file, and the name of that file.
	/// </summary>
	/// <param name="exportId">
	/// 	The export ID from <see cref="ExportIdFor"/>.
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

		return new ViewerModel(exportId, modelFolder, Path.GetFileName(svf), files, new DateTimeOffset(File.GetLastWriteTimeUtc(svf), TimeSpan.Zero));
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

	[GeneratedRegex(@"^[0-9a-f]{32}(?:\.new)?$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
	private static partial Regex FolderPattern();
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
/// <param name="ExportedAt">
/// 	The time of the export: the time that the translator wrote the SVF file.
/// </param>
internal sealed record ViewerModel(string ExportId, string Folder, string Entry, IReadOnlyList<ViewerFile> Files, DateTimeOffset ExportedAt);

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
