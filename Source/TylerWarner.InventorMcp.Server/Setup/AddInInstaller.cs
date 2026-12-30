using System.Text.Json;

namespace TylerWarner.InventorMcp.Server.Setup;

/// <summary>
/// 	What <see cref="AddInInstaller"/> wrote about its add-in folder.
/// </summary>
/// <param name="Version">
/// 	The version of the package.
/// </param>
/// <param name="Releases">
/// 	The releases that the user selected, or null for each installed one.
/// </param>
internal sealed record AddInRecord(string Version, IReadOnlyList<int>? Releases);

/// <summary>
/// 	Copies the add-in to the folder that Inventor searches, and removes it.
/// </summary>
/// <param name="locations">
/// 	The folders.
/// </param>
internal sealed class AddInInstaller(InstallLocations locations)
{
	/// <summary>
	/// 	Its presence says that this class made the folder. The MSI and a developer build do not write it.
	/// </summary>
	private const string RecordName = "install.json";

	private static readonly TimeSpan _lockLimit = TimeSpan.FromSeconds(3);

	private string RecordPath => Path.Combine(locations.AddInFolder, RecordName);

	/// <summary>
	/// 	Tells if an add-in folder exists that another installer or a build made.
	/// </summary>
	public bool HasOtherAddIn => Directory.Exists(locations.AddInFolder) && File.Exists(RecordPath) is false;

	/// <summary>
	/// 	Reads what the last install put there.
	/// </summary>
	/// <returns>
	/// 	The record, or null when there is none or it cannot be read.
	/// </returns>
	public AddInRecord? ReadRecord()
	{
		try
		{
			return File.Exists(RecordPath) ? JsonSerializer.Deserialize<AddInRecord>(File.ReadAllText(RecordPath)) : null;
		}
		catch (JsonException)
		{
			return null;
		}
	}

	/// <summary>
	/// 	Installs the add-in for the given releases only, in place of the installed one.
	/// </summary>
	/// <param name="releases">
	/// 	The release years.
	/// </param>
	/// <param name="record">
	/// 	What to write about the folder.
	/// </param>
	/// <exception cref="InvalidOperationException">
	/// 	A program uses the installed add-in. Nothing changed.
	/// </exception>
	/// <exception cref="IOException">
	/// 	A copy failed. The old add-in is back.
	/// </exception>
	public void Install(IReadOnlyList<int> releases, AddInRecord record)
	{
		RestoreInterrupted();
		bool isUpdate = Directory.Exists(locations.AddInFolder);

		if (isUpdate && SetupFolder.TryMove(locations.AddInFolder, locations.PreviousAddInFolder, _lockLimit) is false)
			throw new InvalidOperationException("A program uses the installed add-in. Close Inventor, and try again.");

		try
		{
			// First, so a later install knows the folder as its own when this one is interrupted.
			_ = Directory.CreateDirectory(locations.AddInFolder);
			File.WriteAllText(RecordPath, JsonSerializer.Serialize(record));

			foreach (int year in releases)
			{
				string contents = Path.Combine("Contents", $"{year}");
				SetupFolder.Copy(Path.Combine(locations.PackagedAddIn, contents), Path.Combine(locations.AddInFolder, contents));

				// Last, because Inventor loads an add-in only when it finds the manifest.
				string manifest = InstallLocations.ManifestName(year);
				File.Copy(Path.Combine(locations.PackagedAddIn, manifest), Path.Combine(locations.AddInFolder, manifest));
			}
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			if (Directory.Exists(locations.AddInFolder))
				Directory.Delete(locations.AddInFolder, recursive: true);

			if (isUpdate)
				Directory.Move(locations.PreviousAddInFolder, locations.AddInFolder);

			throw;
		}

		if (isUpdate)
			SetupFolder.DeleteUnused(locations.PreviousAddInFolder);
	}

	/// <summary>
	/// 	Removes the add-in that <see cref="Install"/> made.
	/// </summary>
	/// <returns>
	/// 	False when there is none.
	/// </returns>
	/// <exception cref="InvalidOperationException">
	/// 	A program uses the add-in. Nothing changed.
	/// </exception>
	public bool Remove()
	{
		RestoreInterrupted();

		if (File.Exists(RecordPath) is false)
			return false;

		// Not the folder of an update, or the next command would put back what a failed delete left.
		string removed = Path.Combine(locations.AutodeskFolder, $"{InstallLocations.RemovedAddInPrefix}{Guid.NewGuid():N}");

		if (SetupFolder.TryMove(locations.AddInFolder, removed, _lockLimit) is false)
			throw new InvalidOperationException("A program uses the installed add-in. Close Inventor, and try again.");

		SetupFolder.DeleteUnused(removed);

		return true;
	}

	/// <summary>
	/// 	Repairs what an interrupted update left, and deletes what an uninstall left.
	/// 	The old add-in returns only when there is no new one.
	/// </summary>
	private void RestoreInterrupted()
	{
		if (Directory.Exists(locations.AutodeskFolder))
		{
			foreach (string removed in Directory.GetDirectories(locations.AutodeskFolder, $"{InstallLocations.RemovedAddInPrefix}*"))
				SetupFolder.DeleteUnused(removed);
		}

		if (Directory.Exists(locations.PreviousAddInFolder) is false)
			return;

		if (Directory.Exists(locations.AddInFolder))
			Directory.Delete(locations.PreviousAddInFolder, recursive: true);
		else
			Directory.Move(locations.PreviousAddInFolder, locations.AddInFolder);
	}
}
