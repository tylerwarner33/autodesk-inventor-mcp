using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Bridge;

/// <summary>
/// 	What <see cref="ReleaseSelection.Resolve"/> found.
/// </summary>
/// <param name="PipeName">
/// 	The pipe to connect to, or null when <paramref name="ErrorCode"/> is set.
/// </param>
/// <param name="ReleaseYear">
/// 	The release the pipe belongs to, or null when no release is known.
/// </param>
/// <param name="ErrorCode">
/// 	A value from <see cref="BridgeErrorCodes"/>, or null when a pipe was found.
/// </param>
/// <param name="Message">
/// 	What the model must do next, or null when a pipe was found. Null with <see cref="BridgeErrorCodes.NotRunning"/> means
/// 	that the client examines the machine for the message.
/// </param>
/// <param name="ProcessId">
/// 	The id of the Inventor process that hosts the pipe, or null when no pipe was found.
/// </param>
internal sealed record PipeResolution(string? PipeName, int? ReleaseYear, string? ErrorCode, string? Message, int? ProcessId = null);

/// <summary>
/// 	The pipe of one Inventor process that hosts the bridge.
/// </summary>
/// <param name="PipeName">
/// 	The name in the pipe list.
/// </param>
/// <param name="ReleaseYear">
/// 	The release of the process, from the name.
/// </param>
/// <param name="ProcessId">
/// 	The id of the process, from the name.
/// </param>
/// <param name="IsAutomation">
/// 	True when a program started the process through COM. A session uses it only when a tool chooses its process.
/// </param>
internal sealed record PipeInstance(string PipeName, int ReleaseYear, int ProcessId, bool IsAutomation = false);

/// <summary>
/// 	The Inventor release, and the Inventor process, that this server talks to.
/// </summary>
/// <remarks>
/// 	The order is: the process or release a tool chose, then the releases that <c>INVENTORMCP_RELEASE</c> lists, then
/// 	the pipes that exist now. The variable is a strong preference, not a hard pin: a listed release that runs is used,
/// 	and when none runs but another release does, the session asks the user and connects to nothing.
/// 	A chosen release never falls back to another release, and a session never moves to another process unasked.
/// 	Each pipe name has the protocol version, the release and the process id, so the pipe list tells all three with no
/// 	connect. Each Claude session has its own server process, so one session cannot change the release of another.
/// 	See <c>Docs/Architecture.md</c>, "A named pipe rather than a local HTTP port".
/// </remarks>
internal sealed class ReleaseSelection
{
	/// <summary>
	/// 	The variable that names the release, or a list of releases (ex. <c>2025,2027</c>), for a project, in the
	/// 	<c>env</c> of the MCP entry.
	/// </summary>
	public const string EnvironmentVariable = "INVENTORMCP_RELEASE";

	/// <summary>
	/// 	The error code when no listed release has the add-in. <c>inventor_start</c> returns the same code.
	/// </summary>
	public const string AddInNotDeployedCode = "addin-not-deployed";

	private const string PipeDirectory = @"\\.\pipe\";

	private readonly string _pipePrefix;
	private readonly string? _environmentValue;
	private readonly Func<IReadOnlyCollection<string>> _listPipes;
	private readonly Func<int, bool> _inSession;
	private readonly Func<PipeInstance, string> _describe;
	private readonly Func<int, bool> _isAutomation;
	private readonly Func<int, bool> _isAddInDeployed;
	private int? _chosen;
	private int? _chosenProcess;
	private List<int>? _lastListed;

	/// <summary>
	/// 	Creates the selection.
	/// </summary>
	/// <param name="pipePrefix">
	/// 	The start of every bridge pipe name. Only a test passes it.
	/// </param>
	/// <param name="environmentValue">
	/// 	The value of <see cref="EnvironmentVariable"/>. Null reads the process environment.
	/// </param>
	/// <param name="listPipes">
	/// 	Lists the pipe names that exist. Null reads <c>\\.\pipe\</c>. Only a test passes it.
	/// </param>
	/// <param name="inSession">
	/// 	Tells if a process runs in the Windows session of this server. Null asks Windows. Only a test passes it.
	/// </param>
	/// <param name="describe">
	/// 	Describes a process for the user in an error message. Null asks Windows (<see cref="DescribeProcess"/>). Only a
	/// 	test passes it.
	/// </param>
	/// <param name="isAutomation">
	/// 	Tells if a program started a process through COM. Null reads its command line
	/// 	(<see cref="AutomationProcess.IsAutomation"/>). Only a test passes it.
	/// </param>
	/// <param name="isAddInDeployed">
	/// 	Tells if the add-in is deployed for a release. A listed release without the add-in is dropped. Null reads the
	/// 	manifests (<see cref="InventorInstallations.IsAddInDeployed(int)"/>). Only a test passes it.
	/// </param>
	public ReleaseSelection(
		string pipePrefix = BridgeProtocol.PipeNamePrefix,
		string? environmentValue = null,
		Func<IReadOnlyCollection<string>>? listPipes = null,
		Func<int, bool>? inSession = null,
		Func<PipeInstance, string>? describe = null,
		Func<int, bool>? isAutomation = null,
		Func<int, bool>? isAddInDeployed = null)
	{
		_pipePrefix = pipePrefix;
		_environmentValue = environmentValue ?? Environment.GetEnvironmentVariable(EnvironmentVariable);
		_listPipes = listPipes ?? ListSystemPipes;
		_inSession = inSession ?? ProcessInSession;
		_describe = describe ?? DescribeProcess;
		_isAutomation = isAutomation ?? AutomationProcess.IsAutomation;
		_isAddInDeployed = isAddInDeployed ?? InventorInstallations.IsAddInDeployed;
		EnvironmentReleases = ParseReleases(_environmentValue);
	}

	/// <summary>
	/// 	Counts each change of the release or the process, so a client knows that its connection is stale.
	/// </summary>
	public int Generation { get; private set; }

	/// <summary>
	/// 	The release from a tool, or the one release that the environment lists. Null when the selection is automatic,
	/// 	or when the environment lists more than one release.
	/// </summary>
	public int? Chosen => _chosen ?? (ListedReleases() is [int only] ? only : null);

	/// <summary>
	/// 	The process that a tool chose, or null.
	/// </summary>
	public int? ChosenProcessId => _chosenProcess;

	/// <summary>
	/// 	Where <see cref="Chosen"/> comes from: <c>chosen</c>, <c>environment</c> or <c>automatic</c>.
	/// </summary>
	public string Source => _chosen is not null ? "chosen" : EnvironmentReleases is not null ? "environment" : "automatic";

	/// <summary>
	/// 	The releases that the environment lists, in its order, or null when the variable is empty or not valid.
	/// </summary>
	/// <remarks>
	/// 	One value that is not a supported release makes the whole value not valid, so a typo never narrows the list.
	/// </remarks>
	public IReadOnlyList<int>? EnvironmentReleases { get; }

	private static List<int>? ParseReleases(string? value)
	{
		if (string.IsNullOrWhiteSpace(value))
			return null;

		List<int> years = [];

		foreach (string part in value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
		{
			if (int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int year) is false
				|| InventorReleases.TryGetSoftwareVersion(year, out _) is false)
			{
				return null;
			}

			if (years.Contains(year) is false)
				years.Add(year);
		}

		return years.Count == 0 ? null : years;
	}

	/// <summary>
	/// 	Lists the listed releases that have the add-in. A release without it can never host the bridge.
	/// </summary>
	/// <returns>
	/// 	The releases, in the order of the variable.
	/// </returns>
	private List<int> ListedReleases()
	{
		List<int> listed = [.. (EnvironmentReleases ?? []).Where(_isAddInDeployed)];

		// An add-in that is deployed or removed while the server runs can change Chosen, so a connection becomes stale.
		if (_lastListed is not null && listed.SequenceEqual(_lastListed) is false)
			Generation++;

		_lastListed = listed;

		return listed;
	}

	/// <summary>
	/// 	Sets the release of this session, or clears it. A change also clears the chosen process.
	/// </summary>
	/// <param name="releaseYear">
	/// 	A supported release year, or null to go back to the environment or to automatic.
	/// </param>
	public void Choose(int? releaseYear)
	{
		int? before = Chosen;
		int? processBefore = _chosenProcess;

		_chosen = releaseYear;
		_chosenProcess = null;

		if (Chosen != before || processBefore is not null)
			Generation++;
	}

	/// <summary>
	/// 	Sets the release and the Inventor process of this session, ex. when two Inventor processes of one release run.
	/// </summary>
	/// <param name="releaseYear">
	/// 	The release of the process.
	/// </param>
	/// <param name="processId">
	/// 	The id of the process, from <see cref="RunningInstances"/>.
	/// </param>
	public void ChooseProcess(int releaseYear, int processId)
	{
		if (_chosen != releaseYear || _chosenProcess != processId)
			Generation++;

		_chosen = releaseYear;
		_chosenProcess = processId;
	}

	/// <summary>
	/// 	Lists the Inventor processes that host a bridge of this protocol version in the session of this server.
	/// </summary>
	/// <remarks>
	/// 	The list includes the processes that a program started through COM, with <see cref="PipeInstance.IsAutomation"/>.
	/// 	The automatic choice leaves them out. See <see cref="Resolve"/>.
	/// </remarks>
	/// <param name="releaseYear">
	/// 	Keeps only the processes of this release, or null for every release.
	/// </param>
	/// <returns>
	/// 	The processes, oldest release first, and the lowest process id first within a release.
	/// </returns>
	public IReadOnlyList<PipeInstance> RunningInstances(int? releaseYear = null) =>
		[.. _listPipes()
			.Select(name => BridgeProtocol.ParsePipeName(name, _pipePrefix, out int version, out int year, out int processId) is PipeNameKind.Instance
				&& version == BridgeProtocol.Version
				&& (releaseYear is null || year == releaseYear)
				&& _inSession(processId)
				? new PipeInstance(name, year, processId, _isAutomation(processId))
				: null)
			.OfType<PipeInstance>()
			.OrderBy(static instance => instance.ReleaseYear)
			.ThenBy(static instance => instance.ProcessId)];

	/// <summary>
	/// 	Lists the releases that have a bridge in a process that a session can use unasked, oldest first.
	/// </summary>
	/// <remarks>
	/// 	A release that runs only in a process that a program started through COM is not in the list.
	/// </remarks>
	/// <returns>
	/// 	The release years.
	/// </returns>
	public IReadOnlyList<int> RunningReleases() =>
		[.. RunningInstances().Where(static instance => instance.IsAutomation is false).Select(static instance => instance.ReleaseYear).Distinct()];

	/// <summary>
	/// 	Describes a process for the user, with its start time and main window title.
	/// </summary>
	/// <param name="instance">
	/// 	The process, from <see cref="RunningInstances"/>.
	/// </param>
	/// <returns>
	/// 	One line of text.
	/// </returns>
	public string Describe(PipeInstance instance) => _describe(instance);

	/// <summary>
	/// 	Tells if a pipe exists now.
	/// </summary>
	/// <remarks>
	/// 	It reads the pipe list and opens no instance. A check that connects, ex. <see cref="File.Exists(string?)"/> on the
	/// 	pipe name, would use an instance of a pipe that can be full.
	/// </remarks>
	/// <param name="pipeName">
	/// 	The name of the pipe.
	/// </param>
	/// <returns>
	/// 	True when the name is in the pipe list.
	/// </returns>
	public bool PipeExists(string pipeName) => _listPipes().Contains(pipeName, StringComparer.OrdinalIgnoreCase);

	/// <summary>
	/// 	Picks the pipe to connect to.
	/// </summary>
	/// <param name="lockedProcessId">
	/// 	The process that this session connected to before, or null. When it still hosts a bridge, the session stays on it.
	/// </param>
	/// <param name="retry">
	/// 	True for the resend of a request after a dropped pipe. It goes to <paramref name="lockedProcessId"/> only, because
	/// 	a write sent again must not reach a different Inventor. A new call goes on to the one process that is left, ex.
	/// 	after the user restarted Inventor.
	/// </param>
	/// <returns>
	/// 	The pipe, or the error that tells the model what to do.
	/// </returns>
	public PipeResolution Resolve(int? lockedProcessId = null, bool retry = false)
	{
		if (_chosen is null && string.IsNullOrWhiteSpace(_environmentValue) is false && EnvironmentReleases is null)
		{
			return new PipeResolution(
				null,
				null,
				BridgeErrorCodes.ReleaseRequired,
				$"The variable {EnvironmentVariable} holds '{_environmentValue}', which is not a supported release " +
				$"({string.Join(", ", InventorReleases.Years)}). It holds one release or a list (ex. 2025,2027). Ask the user to fix " +
				"the MCP entry, or call inventor_use_release.");
		}

		if (_chosen is null && EnvironmentReleases is { } listedYears && ListedReleases().Count == 0)
		{
			return new PipeResolution(
				null,
				listedYears.Count == 1 ? listedYears[0] : null,
				AddInNotDeployedCode,
				$"The variable {EnvironmentVariable} lists {string.Join(", ", listedYears)}, but the TylerWarner Inventor MCP Bridge add-in is " +
				"not deployed for any of them, so no bridge can exist. Tell the user to deploy the add-in for the release (see the " +
				"README), or to fix the MCP entry. Or call inventor_use_release to use a different release.");
		}

		if (_chosenProcess is int chosenProcess)
		{
			IReadOnlyList<PipeInstance> hosting = RunningInstances();

			return hosting.FirstOrDefault(instance => instance.ProcessId == chosenProcess) is { } picked
				? Found(picked)
				: new PipeResolution(null, Chosen, BridgeErrorCodes.NotRunning, DescribeMissingProcess(chosenProcess, hosting));
		}

		int? year = _chosen;

		if (year is null && ListedReleases().Count > 0)
		{
			PipeResolution? preference = ResolveListed(out year);

			if (preference is not null)
				return preference;
		}
		else if (year is null)
		{
			IReadOnlyList<int> running = RunningReleases();

			if (running.Count > 1)
			{
				return new PipeResolution(
					null,
					null,
					BridgeErrorCodes.ReleaseRequired,
					$"More than one Inventor release hosts the MCP bridge ({string.Join(", ", running)}), and this session has not chosen one. " +
					"Ask the user which release to use, then call inventor_use_release with its year.");
			}

			year = running.Count == 1 ? running[0] : null;
		}

		IReadOnlyList<PipeInstance> hostingAll = RunningInstances(year);

		if (hostingAll.Count == 0)
			return Outdated(year) ?? new PipeResolution(null, year, BridgeErrorCodes.NotRunning, null);

		// A process that this session used before stays in use, also when a program started it (a tool chose it).
		if (lockedProcessId is int locked && hostingAll.FirstOrDefault(instance => instance.ProcessId == locked) is { } same)
			return Found(same);

		// A program that started Inventor through COM owns it, so the automatic choice leaves it out.
		IReadOnlyList<PipeInstance> instances = [.. hostingAll.Where(static instance => instance.IsAutomation is false)];

		if (instances.Count == 0)
		{
			string automation = string.Join(", ", hostingAll.Select(_describe));

			return new PipeResolution(
				null,
				year,
				BridgeErrorCodes.NotRunning,
				$"Inventor {(year is int runningYear ? runningYear.ToString(CultureInfo.InvariantCulture) + " " : string.Empty)}" +
				$"runs only in a process that a program started through COM: {automation}. That program owns it, so this session " +
				"does not use it unasked. Ask the user whether to start Inventor with inventor_start, or to use that process with " +
				"inventor_use_release and its processId.");
		}

		if (instances.Count == 1 && (lockedProcessId is null || retry is false))
			return Found(instances[0]);

		string list = string.Join(", ", instances.Select(_describe));

		return new PipeResolution(
			null,
			year,
			BridgeErrorCodes.InstanceRequired,
			lockedProcessId is int gone
				? $"The Inventor process {gone}, which this session used, no longer hosts the MCP bridge, and this session does not " +
					$"send a request again to another Inventor, because the documents differ. Inventor {year} runs in: {list}. " +
					$"Ask the user which one to use, then call inventor_use_release with the release {year} and that processId, " +
					"or call the tool again to use the only one that is left."
				: $"More than one Inventor {year} hosts the MCP bridge: {list}. " +
					$"Ask the user which one to use, then call inventor_use_release with the release {year} and its processId. " +
					"Do not call inventor_start.");
	}

	/// <summary>
	/// 	Applies the releases that the environment lists, when no tool chose a release.
	/// </summary>
	/// <param name="year">
	/// 	The release to look in, or null for none (ex. nothing runs and more than one release is listed).
	/// </param>
	/// <returns>
	/// 	The error that tells the model what to do, or null to go on with <paramref name="year"/>.
	/// </returns>
	private PipeResolution? ResolveListed(out int? year)
	{
		List<int> listed = ListedReleases();
		IReadOnlyList<int> running = RunningReleases();
		List<int> listedRunning = [.. running.Where(listed.Contains)];

		if (listedRunning.Count > 1)
		{
			year = null;

			return new PipeResolution(
				null,
				null,
				BridgeErrorCodes.ReleaseRequired,
				$"More than one release that {EnvironmentVariable} lists hosts the MCP bridge ({string.Join(", ", listedRunning)}), " +
				"and this session has not chosen one. Ask the user which release to use, then call inventor_use_release with its year.");
		}

		if (listedRunning.Count == 1)
		{
			year = listedRunning[0];
			return null;
		}

		// A listed release that runs only in a process that a program started through COM gives its own message below.
		if (RunningInstances().FirstOrDefault(instance => listed.Contains(instance.ReleaseYear)) is { } automationOnly)
		{
			year = automationOnly.ReleaseYear;
			return null;
		}

		if (running.Count > 0)
		{
			year = null;
			string names = listed.Count == 1 ? $"release {listed[0]}" : $"releases {string.Join(", ", listed)}";

			return new PipeResolution(
				null,
				null,
				BridgeErrorCodes.ReleaseRequired,
				$"The variable {EnvironmentVariable} prefers the {names}, which is not running. Inventor {string.Join(", ", running)} " +
				"runs. This session does not use a release that the variable does not list unasked. Ask the user, then call " +
				$"inventor_start to start {(listed.Count == 1 ? listed[0].ToString(CultureInfo.InvariantCulture) : "a listed release")}, " +
				"or call inventor_use_release to use a different release.");
		}

		year = listed.Count == 1 ? listed[0] : null;
		return null;
	}

	/// <summary>
	/// 	Describes one process for the user, who chooses by the window title and the start time and not by the id.
	/// </summary>
	/// <param name="instance">
	/// 	The process.
	/// </param>
	/// <returns>
	/// 	The id, the start time and the main window title, as far as Windows gives them.
	/// </returns>
	internal static string DescribeProcess(PipeInstance instance)
	{
		try
		{
			using Process process = Process.GetProcessById(instance.ProcessId);
			string started = process.StartTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
			string title = process.MainWindowTitle;

			string automation = instance.IsAutomation ? ", started by a program through COM" : string.Empty;

			return string.IsNullOrWhiteSpace(title)
				? string.Create(CultureInfo.InvariantCulture, $"process {instance.ProcessId} (started {started}{automation})")
				: string.Create(CultureInfo.InvariantCulture, $"process {instance.ProcessId} (started {started}, window '{title}'{automation})");
		}
		catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
		{
			// The process ended, or this account cannot read it: the id is enough to choose.
			return string.Create(CultureInfo.InvariantCulture, $"process {instance.ProcessId}");
		}
	}

	/// <summary>
	/// 	Tells the model what to do when the process that this session chose hosts no bridge.
	/// </summary>
	/// <remarks>
	/// 	Only a process that still runs can still be loading the add-in.
	/// 	For a process that closed, the message lists the processes that host a bridge, because inventor_session returns
	/// 	this same message and cannot list them.
	/// </remarks>
	/// <param name="processId">
	/// 	The process that this session chose.
	/// </param>
	/// <param name="hosting">
	/// 	The processes that host a bridge now, from <see cref="RunningInstances"/>.
	/// </param>
	/// <returns>
	/// 	The message.
	/// </returns>
	private string DescribeMissingProcess(int processId, IReadOnlyList<PipeInstance> hosting)
	{
		if (_inSession(processId))
		{
			return $"The Inventor process {processId}, which this session chose, runs but does not host the MCP bridge yet. " +
				"It can still be loading: wait with inventor_session and waitSeconds. If the wait ends with no bridge, tell the user " +
				"that the add-in did not load in that Inventor. Do not call inventor_start.";
		}

		string others = hosting.Count == 0
			? "No other Inventor hosts the MCP bridge now. Ask the user whether to start Inventor, then call inventor_start."
			: $"The Inventor processes that host the MCP bridge now: {string.Join(", ", hosting.Select(instance => $"Inventor {instance.ReleaseYear} {_describe(instance)}"))}. " +
				"Ask the user which one to use, then call inventor_use_release with its release and processId. " +
				"Or, when the user asks for a new Inventor, call inventor_start.";

		return $"The Inventor process {processId}, which this session chose, has closed. This session does not move to another " +
			$"Inventor unasked, because the documents differ. {others}";
	}

	private static PipeResolution Found(PipeInstance instance) => new(instance.PipeName, instance.ReleaseYear, null, null, instance.ProcessId);

	/// <summary>
	/// 	Finds a bridge of another protocol version, which this server does not use.
	/// </summary>
	/// <param name="year">
	/// 	The release that the session needs, or null for any release.
	/// </param>
	/// <returns>
	/// 	The error that tells the model what to do, or null when no such bridge exists.
	/// </returns>
	private PipeResolution? Outdated(int? year)
	{
		bool older = false;
		bool newer = false;

		foreach (string name in _listPipes())
		{
			PipeNameKind kind = BridgeProtocol.ParsePipeName(name, _pipePrefix, out int version, out int pipeYear, out _);
			bool wanted = year is null || pipeYear == year;

			// A protocol 1 pipe has no release in its name, so it counts for every release.
			older |= kind is PipeNameKind.Legacy || (kind is PipeNameKind.ReleasePipe && wanted);
			newer |= kind is PipeNameKind.Instance && version > BridgeProtocol.Version && wanted;
		}

		if (older)
		{
			return new PipeResolution(
				null,
				year,
				BridgeErrorCodes.BridgeOutdated,
				"An Inventor session hosts an outdated MCP bridge, which uses a pipe name of protocol version 2 or older. " +
				"Ask the user to close Inventor and redeploy the add-in for each release (see the README), then start Inventor again. " +
				"Do not call inventor_start.");
		}

		return newer
			? new PipeResolution(
				null,
				year,
				BridgeErrorCodes.VersionMismatch,
				"An Inventor session hosts an MCP bridge of a newer protocol version than this server. " +
				"Ask the user to restart the MCP client, so it starts the new server. Do not call inventor_start.")
			: null;
	}

	private static bool ProcessInSession(int processId)
	{
		try
		{
			using Process process = Process.GetProcessById(processId);
			using Process current = Process.GetCurrentProcess();

			return process.SessionId == current.SessionId;
		}
		catch (ArgumentException)
		{
			// No process has this id, so its pipe is gone or about to be.
			return false;
		}
		catch (InvalidOperationException)
		{
			// The process ended while it was read.
			return false;
		}
	}

	private IReadOnlyCollection<string> ListSystemPipes()
	{
		try
		{
			return [.. Directory.EnumerateFiles(PipeDirectory, $"{_pipePrefix}*").Select(Path.GetFileName)!];
		}
		catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
		{
			return [];
		}
	}
}
