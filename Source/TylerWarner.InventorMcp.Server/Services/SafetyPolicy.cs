using System.Security;

using Microsoft.Win32;

namespace TylerWarner.InventorMcp.Server.Services;

/// <summary>
/// 	The safety settings that an IT department locks with a policy registry key.
/// </summary>
/// <remarks>
/// 	A policy value can only make the settings stricter. A standard user cannot write the key in <c>HKLM</c>, so a user
/// 	cannot remove that lock. A user can delete a value in <c>HKCU</c> until Group Policy writes it again.
/// 	See <c>Docs/Tool-Settings.md</c>, "Where the settings come from".
/// </remarks>
/// <param name="LocksReadOnly">
/// 	True when a policy value selects <c>read-only</c>.
/// </param>
/// <param name="LocksConfirm">
/// 	True when a policy value turns the confirmation of write tools on.
/// </param>
/// <param name="Problem">
/// 	What is wrong with a policy value, or null. A problem selects the strictest settings.
/// </param>
internal sealed record SafetyPolicy(bool LocksReadOnly, bool LocksConfirm, string? Problem = null)
{
	/// <summary>
	/// 	The key below <c>HKEY_LOCAL_MACHINE</c> and <c>HKEY_CURRENT_USER</c> that holds the policy values.
	/// </summary>
	public const string KeyPath = @"SOFTWARE\Policies\TylerWarner\InventorMcp";

	/// <summary>
	/// 	The string value that selects the tools: <c>all</c> or <c>read-only</c>.
	/// </summary>
	public const string ToolsValueName = "Tools";

	/// <summary>
	/// 	The DWORD value that turns the confirmation of write tools on with 1.
	/// </summary>
	public const string ConfirmValueName = "ConfirmWriteTools";

	/// <summary>
	/// 	No policy.
	/// </summary>
	public static SafetyPolicy None { get; } = new(LocksReadOnly: false, LocksConfirm: false);

	/// <summary>
	/// 	Reads the policy values of the machine and of the user.
	/// </summary>
	/// <returns>
	/// 	The policy. A key that does not exist adds nothing. On a system other than Windows, no policy:
	/// 	the registry fields are null there (ex. the telemetry stack runs the server on Linux).
	/// </returns>
	public static SafetyPolicy Read()
	{
		if (OperatingSystem.IsWindows() is false)
		{
			return None;
		}

		List<PolicyValues> values = [];

		try
		{
			values.Add(ReadKey(Registry.LocalMachine, "HKLM"));
			values.Add(ReadKey(Registry.CurrentUser, "HKCU"));
		}
		catch (Exception exception) when (exception is SecurityException or UnauthorizedAccessException or IOException)
		{
			return new SafetyPolicy(LocksReadOnly: true, LocksConfirm: true, $"The policy key {KeyPath} could not be read: {exception.Message}");
		}

		return Create(values);
	}

	/// <summary>
	/// 	Combines the values of each policy key. The stricter value wins.
	/// </summary>
	/// <param name="values">
	/// 	The values of each key, as the registry gives them: a string, an integer, another type, or null.
	/// </param>
	/// <returns>
	/// 	The policy.
	/// </returns>
	internal static SafetyPolicy Create(IEnumerable<PolicyValues> values)
	{
		bool readOnly = false;
		bool confirm = false;
		List<string> problems = [];

		foreach (PolicyValues key in values)
		{
			string location = $@"{key.Hive}\{KeyPath}";

			switch (key.Tools)
			{
				case null:
					break;
				case string text when SafetySettings.IsAllTools(text):
					break;
				case string text when SafetySettings.IsReadOnly(text):
					readOnly = true;
					break;
				default:
					problems.Add($"The policy value {ToolsValueName} in {location} must be the string \"{SafetySettings.AllTools}\" or \"{SafetySettings.ReadOnly}\".");
					break;
			}

			switch (key.Confirm)
			{
				case null:
				case 0:
					break;
				case 1:
					confirm = true;
					break;
				default:
					problems.Add($"The policy value {ConfirmValueName} in {location} must be the DWORD 0 or 1.");
					break;
			}
		}

		return problems.Count > 0
			? new SafetyPolicy(LocksReadOnly: true, LocksConfirm: true, string.Join(" ", problems))
			: new SafetyPolicy(readOnly, confirm);
	}

	private static PolicyValues ReadKey(RegistryKey hive, string hiveName)
	{
		using RegistryKey? key = hive.OpenSubKey(KeyPath);

		return key is null
			? new PolicyValues(hiveName, Tools: null, Confirm: null)
			: new PolicyValues(hiveName, key.GetValue(ToolsValueName), key.GetValue(ConfirmValueName));
	}
}

/// <summary>
/// 	The values of one policy key.
/// </summary>
/// <param name="Hive">
/// 	<c>HKLM</c> or <c>HKCU</c>, for the message.
/// </param>
/// <param name="Tools">
/// 	The <c>Tools</c> value, or null.
/// </param>
/// <param name="Confirm">
/// 	The <c>ConfirmWriteTools</c> value, or null.
/// </param>
internal sealed record PolicyValues(string Hive, object? Tools, object? Confirm);
