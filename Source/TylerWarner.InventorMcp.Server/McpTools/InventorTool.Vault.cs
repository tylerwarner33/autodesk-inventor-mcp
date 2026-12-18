using System.ComponentModel;
using System.Globalization;
using System.Text.Json;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;

using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

/// <remarks>
/// 	The Vault tool only reads. No tool checks a file in or out: see <c>Docs/Research/Vault-Check-In.md</c>.
/// </remarks>
internal static partial class InventorTool
{
	/// <summary>
	/// 	Reads the Vault status of files through the COM object of the Inventor Vault add-in.
	/// </summary>
	/// <remarks>
	/// 	Late binding on the COM object fails, because its type library is not registered, so the snippet calls it
	/// 	through the interop assembly in Inventor's Bin folder.
	/// </remarks>
	private const string VaultStatusSnippet = """
		ScriptDeadline deadline = StartDeadline(8);
		if (files.Count == 0)
			files = Application.Documents.OfType<Document>()
				.Select(document => document.FullFileName)
				.Where(name => name.Length > 0)
				.Distinct(StringComparer.OrdinalIgnoreCase)
				.OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
				.ToList();

		ApplicationAddIn? addIn = Application.ApplicationAddIns.OfType<ApplicationAddIn>()
			.FirstOrDefault(candidate => string.Equals(candidate.ClassIdString, "{48B682BC-42E6-4953-84C5-3D253B52E77B}", StringComparison.OrdinalIgnoreCase));
		string interop = System.IO.Path.Combine(Application.InstallPath, "Bin", "interop.vaultaddinlib.dll");
		if (addIn is null || !addIn.Activated || !System.IO.File.Exists(interop))
			return System.Text.Json.JsonSerializer.Serialize(new { error = "vault-add-in-not-loaded", message = "The Inventor Vault add-in is not installed or not loaded, so the Vault status is not known. Tell the user." });

		System.Reflection.Assembly library = System.Reflection.Assembly.LoadFrom(interop);
		object utility = library.GetType("VaultAddInLib.IVaultApplication", true)!.GetMethod("get_FileUtility")!.Invoke(addIn.Automation, null)!;
		System.Reflection.MethodInfo check = library.GetType("VaultAddInLib.IFileUtility", true)!.GetMethod("CheckFileStatus")!;
		Type statusType = check.GetParameters()[1].ParameterType.GetElementType()!;
		List<object> results = new();
		bool signedIn = true;
		int read = 0;

		foreach (string file in files.Skip(first).Take(limit))
		{
			if (read > 0 && deadline.Passed)
				break;

			read++;
			object?[] arguments = { file, Activator.CreateInstance(statusType) };
			string? status = null;
			string? problem = null;
			try
			{
				check.Invoke(utility, arguments);
				status = arguments[1]?.ToString();
			}
			catch (System.Reflection.TargetInvocationException exception) { problem = exception.GetBaseException().Message; }

			// Every other file has the same answer, so stop.
			if (status == "kStatusNotLoggedIn")
			{
				signedIn = false;
				results.Clear();
				break;
			}

			System.IO.FileInfo disk = new(file);
			results.Add(new { file, status, readOnlyFile = disk.Exists ? disk.IsReadOnly : (bool?)null, error = problem });
		}

		DesignProject project = Application.DesignProjectManager.ActiveDesignProject;
		return System.Text.Json.JsonSerializer.Serialize(new
		{
			signedIn = read == 0 ? (bool?)null : signedIn,
			read,
			total = files.Count,
			results,
			project = project.FullFileName,
			vaultProject = project.ProjectType == MultiUserModeEnum.kVaultMode
		});
		""";

	[McpServerTool(Name = "inventor_vault_status", Title = "Read the Vault status of files", ReadOnly = true, OpenWorld = false)]
	[Description("""
		Reads the Vault status of files, through the Inventor Vault add-in and the vault that the user is signed in to:
		checked in, checked out to this user, checked out to a different user, or not in the vault. Call it when a file
		is not modifiable, to learn if Vault is the cause. Without paths, it reads every open document that has a file.

		It only reads: it never signs in, and it never checks a file in or out. With signedIn false, no status is known:
		tell the user, who signs in on the Vault tab. When a file must be checked out, ask the user to do it.

		Vault finds a file through the workspace of the active project. So "not in the vault" can also mean that the
		file is in the workspace of a different project. Never change the active project for the user.

		Pages over the files: a call stops before about 8 s, and nextOffset says where the next call starts.
		""")]
	public static Task<object> VaultStatusAsync(
		BridgeClient bridge,
		[Description("Full paths of local files. Omit for every open document, also the files that an open assembly or drawing references.")] string[]? paths = null,
		[Description("The first file to read, from 0. Pass nextOffset from the previous call.")] int offset = 0,
		[Description("The most files to read in this call. Default 100.")] int limit = 100,
		CancellationToken cancellationToken = default)
	{
		if (paths?.FirstOrDefault(static path => Path.IsPathFullyQualified(path) is false) is string relative)
			return Task.FromResult<object>(new { error = "invalid-arguments", message = $"Each path must be the full path of a file, not '{relative}'." });

		int first = Math.Max(offset, 0);
		string files = string.Join(", ", (paths ?? []).Select(CSharpLiteral.String));

		return SafeAsync(async () =>
		{
			JsonElement result = await RunJsonSnippetAsync(bridge, $$"""
				List<string> files = new(new string[] { {{files}} });
				int first = {{first.ToString(CultureInfo.InvariantCulture)}};
				int limit = {{(limit <= 0 ? 100 : limit).ToString(CultureInfo.InvariantCulture)}};
				{{VaultStatusSnippet}}
				""", cancellationToken).ConfigureAwait(false);

			return DescribeVaultStatus(result, first);
		});
	}

	/// <summary>
	/// 	Turns the result of the snippet into the result of the tool.
	/// </summary>
	/// <param name="result">
	/// 	The snippet's result, or its error.
	/// </param>
	/// <param name="first">
	/// 	The index of the first file that was read.
	/// </param>
	internal static object DescribeVaultStatus(JsonElement result, int first)
	{
		if (result.TryGetProperty("signedIn", out JsonElement signedIn) is false)
			return result;

		if (signedIn.ValueKind is JsonValueKind.False)
		{
			return new
			{
				signedIn = false,
				message = "Inventor is not signed in to a vault, so no status is known. Ask the user to sign in on the Vault tab. Never sign in for the user."
			};
		}

		int total = result.GetProperty("total").GetInt32();
		int next = first + result.GetProperty("read").GetInt32();

		bool vaultProject = result.GetProperty("vaultProject").GetBoolean();

		return new
		{
			signedIn,
			activeProject = result.GetProperty("project").GetString(),
			activeProjectIsVaultProject = vaultProject,
			note = vaultProject ? null : "The active project is not a Vault project, so 'not in the vault' can be wrong.",
			files = result.GetProperty("results").EnumerateArray().Select(static file => new
			{
				file = file.GetProperty("file").GetString(),
				status = VaultStatusName(file.GetProperty("status").GetString()),
				readOnlyFile = file.GetProperty("readOnlyFile"),
				error = file.GetProperty("error").GetString()
			}).ToList(),
			offset = first,
			nextOffset = next < total ? next : (int?)null,
			total
		};
	}

	/// <summary>
	/// 	Names a <c>FileStatus</c> of the add-in in the words that the Vault user interface uses.
	/// </summary>
	/// <param name="status">
	/// 	The name of the enum member, ex. <c>kStatusNotCheckedOut</c>, or null when the read failed.
	/// </param>
	internal static string VaultStatusName(string? status) => status switch
	{
		"kStatusNotInVault" => "not in the vault",
		"kStatusNotCheckedOut" => "checked in",
		"kStatusCheckedOutToCurrentUser" => "checked out to this user",
		"kStatusCheckedOutToOtherUser" => "checked out to a different user",
		"kStatusPermissionDenied" => "permission denied",
		_ => "unknown"
	};
}
