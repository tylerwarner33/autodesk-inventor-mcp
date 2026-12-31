using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

using TylerWarner.InventorMcp.Contracts;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Setup;

using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.McpTools;

internal static partial class InventorTool
{
	/// <summary>
	/// 	The field in the form that asks for a release.
	/// </summary>
	private const string ReleaseField = "release";

	/// <summary>
	/// 	How long the start waits for the add-in to open the pipe.
	/// </summary>
	/// <remarks>
	/// 	Stays under what clients wait for one call. Progress resets a client's timeout only where the client supports it.
	/// </remarks>
	private static readonly SemaphoreSlim _startGate = new(1, 1);

	private static readonly TimeSpan _startWaitLimit = TimeSpan.FromSeconds(45);

	/// <summary>
	/// 	Pause between connection attempts. Each failed attempt also waits for the bridge's connect timeout.
	/// </summary>
	private static readonly TimeSpan _startPollInterval = TimeSpan.FromSeconds(2);

	[McpServerTool(Name = "inventor_start", Title = "Start Inventor", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
	[Description("""
		Starts one Autodesk Inventor release when its bridge is not running, and waits for the bridge add-in to load.
		Several releases can run at the same time, each with its own bridge. This session then uses the release it
		started, and no other.

		Call this only when the user asks to start Inventor, or after you ask them and they agree. Never call it only
		because another tool returned inventor-not-running.

		If the release already hosts the bridge, nothing starts, and this session uses that release. If a process of the
		release runs without the bridge, nothing starts either, and the result lists the processes. A different release
		that runs does not stop the start. If more than one release has the add-in deployed and no version is given,
		the user is asked to choose. When the client cannot ask, the result is version-required with the release names:
		ask the user, then call again with version.

		Set newInstance only when the user asks for one more Inventor of a release that already runs (ex. a second
		Inventor 2026). It always starts a new process, and this session then uses that process only. The Inventor
		processes of the user and of other sessions do not change.

		A session uses one Inventor. When this call moves the session to another one, it closes the hidden Inventor that
		this session started before, and previousInventors tells the result. One with unsaved changes stays open: ask the
		user. Set keepPrevious only when the user wants to work with both, and then on each switch between them.

		Leave hidden out unless the user says how Inventor must start. The user's setting then decides, and can ask the user.
		Set hidden to true when the user wants Inventor in the background, with no window and no Vault sign-in prompt, and
		to false when the user wants to see Inventor or work in it with you. A hidden Inventor is always a separate process,
		next to an Inventor that the user has open, and only this session uses it. A dialog still opens on the user's
		screen. Show the window with inventor_window, and close the process with inventor_stop when the work is done. It
		closes by itself when this server ends and no document has unsaved changes.

		On waiting-for-user with a panel, the user chooses the window in the panel under the call: stop, and wait for the
		message from the panel. On start-mode-required, ask the user if Inventor starts with its window or hidden, then
		call again with hidden.

		In a run with no person to ask (ex. claude -p), a new Inventor starts hidden, and with no version it is the
		release that ran last, or else the newest one. An older release cannot open a file saved in a newer one, so give version
		when the task or its files need one.

		An Inventor that this tool starts, with or without a window, ends at once when the MCP client crashes or is ended by
		force, and unsaved changes are lost. Save often. For important work, the user can open Inventor themselves.

		On success, call inventor_session to confirm the session. Inventor can still be at a sign-in or recovery dialog.
		On inventor-taken, call inventor_start again as the message says.
		On session-moved, the new Inventor runs, but this session uses another one. Follow the message.
		On still-starting or inventor-starting-or-no-bridge, wait with inventor_session and waitSeconds. On
		waiting-for-user, a dialog holds the start (ex. a Vault sign-in): tell the user, never answer it for them, and
		then wait with inventor_session and waitSeconds.
		""")]
	public static async Task<object> StartAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		StartedInventors started,
		HiddenInventorJobs jobs,
		PreviousInventorBridge previous,
		SafetySettings settings,
		ClientSession session,
		RequestContext<CallToolRequestParams> context,
		IProgress<ProgressNotificationValue> progress,
		[Description("Release year to start, ex. 2025. Omit to start the release this session uses, or the only release with the add-in deployed, or to let the user choose.")] int? version = null,
		[Description("True to start one more Inventor process even when the release already runs. Only when the user asks for it. Default false.")] bool newInstance = false,
		[Description("True to start a separate Inventor with no window, for this session only. A hidden Inventor that this server started and that still runs is used again. False to start Inventor with its window. Omit it to let the user's setting decide.")] bool? hidden = null,
		[Description(KeepPreviousDescription)] bool keepPrevious = false,
		CancellationToken cancellationToken = default)
	{
		object result = await StartOrUseAsync(bridge, selection, installations, started, jobs, settings, session, context, progress, version, newInstance, hidden, cancellationToken).ConfigureAwait(false);

		await _switchGate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			return await ClosePreviousAsync(result, bridge, selection, started, previous, keepPrevious, cancellationToken).ConfigureAwait(false);
		}
		finally
		{
			_ = _switchGate.Release();
		}
	}

	/// <summary>
	/// 	Starts an Inventor, or uses one that runs. It closes nothing.
	/// </summary>
	private static async Task<object> StartOrUseAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		StartedInventors started,
		HiddenInventorJobs jobs,
		SafetySettings settings,
		ClientSession session,
		RequestContext<CallToolRequestParams> context,
		IProgress<ProgressNotificationValue> progress,
		int? version,
		bool newInstance,
		bool? hidden,
		CancellationToken cancellationToken)
	{
		// A release that is named, or already chosen, is the one that this call is about.
		int? requested = version ?? selection.Chosen;

		// A new instance skips this check, because one more process of a release that runs is what the user asked for.
		if (newInstance is false && await ReportRunningAsync(bridge, selection, installations, started, jobs, requested, hidden, cancellationToken).ConfigureAwait(false) is object runs)
			return runs;

		IReadOnlyList<InventorRelease> installed = installations.FindInstalled();

		if (installed.Count == 0)
		{
			return new
			{
				error = "inventor-not-installed",
				message = "No supported Inventor release is installed. The add-in supports Autodesk Inventor 2025, 2026 and 2027."
			};
		}

		// With no release named or chosen, the list of the variable limits the releases that this call can start.
		if (requested is null && selection.EnvironmentReleases is { } listed)
		{
			installed = [.. installed.Where(release => listed.Contains(release.Year))];

			if (installed.Count == 0)
			{
				return new
				{
					error = "version-not-installed",
					message = $"No release that {ReleaseSelection.EnvironmentVariable} lists is installed. Nothing was started. Tell the user.",
					listed
				};
			}
		}

		List<InventorRelease> deployed = [.. installed.Where(static release => release.AddInDeployed)];
		string[] notDeployed = [.. installed.Where(static release => release.AddInDeployed is false).Select(static release => release.DisplayName)];

		InventorRelease release;
		string? releaseNote = null;

		if (requested is int year)
		{
			if (installed.FirstOrDefault(candidate => candidate.Year == year) is not InventorRelease named)
			{
				return new
				{
					error = "version-not-installed",
					message = $"Autodesk Inventor {year} is not installed. Nothing was started.",
					installed = installed.Select(static candidate => candidate.DisplayName)
				};
			}

			if (named.AddInDeployed is false)
				return AddInNotDeployed([named], installed);

			release = named;
		}
		else if (deployed.Count == 0)
		{
			return AddInNotDeployed(installed, installed);
		}
		else if (deployed.Count == 1)
		{
			release = deployed[0];
		}
		else if (session.IsPrintMode)
		{
			(release, releaseNote) = ChooseReleaseWithNoPerson(deployed, installations.DefaultYear());
		}
		else
		{
			if (await AskReleaseAsync(context.Server, deployed, cancellationToken).ConfigureAwait(false) is not { } answer)
			{
				return new
				{
					error = "version-required",
					message = "More than one Inventor release has the MCP bridge add-in, and this client cannot show a choice. " +
						"Ask the user which release to start, then call inventor_start again with version set to its year.",
					releases = deployed.Select(static candidate => candidate.DisplayName),
					notDeployed
				};
			}

			if (answer.IsAccepted is false)
				return new { status = "canceled", message = "The user did not choose a release. Nothing was started." };

			if (ReadChosenYear(answer) is not int chosenYear || deployed.Find(candidate => candidate.Year == chosenYear) is not InventorRelease chosen)
			{
				return new
				{
					error = "version-not-offered",
					message = "The answer names a release that was not offered. Nothing was started.",
					releases = deployed.Select(static candidate => candidate.DisplayName)
				};
			}

			// An Inventor can start while the question is open.
			if (newInstance is false && await ReportRunningAsync(bridge, selection, installations, started, jobs, chosen.Year, hidden, cancellationToken).ConfigureAwait(false) is object startedMeanwhile)
				return startedMeanwhile;

			release = chosen;
		}

		string modeSource = StartMode.FromArgument;
		string? saved = null;

		// The question comes last, so the user is not asked about a start that cannot happen.
		if (hidden is null)
		{
			StartModeSetting setting = CurrentStartMode(context, settings);

			// A run with no person starts a separate hidden Inventor, so the one that the user opens does not stop it.
			if (setting.Mode is StartMode.Ask && session.IsPrintMode is false && newInstance is false && OtherInventors(installations, release.Year) is { Count: > 0 } withoutBridge)
				return StartingOrNoBridge(release, withoutBridge);

			StartChoice choice = await ChooseStartModeAsync(context, settings, setting, cancellationToken).ConfigureAwait(false);

			if (choice.Result is { } instead)
				return instead;

			hidden = choice.Hidden;
			modeSource = choice.Source;
			saved = choice.Saved;

			// An Inventor can start while the question is open.
			if (newInstance is false && await ReportRunningAsync(bridge, selection, installations, started, jobs, release.Year, hidden, cancellationToken).ConfigureAwait(false) is object startedDuringQuestion)
				return startedDuringQuestion;
		}

		bool startHidden = hidden is true;
		HashSet<int> existing;
		Process process;

		// One start at a time, from the last check to the record of the new process. Else two calls at the same moment
		// both find nothing, and both start an Inventor.
		await _startGate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			if (startHidden && newInstance is false
				&& await ReportOwnHiddenAsync(bridge, selection, installations, started, jobs, release.Year, onlyProcess: null, cancellationToken).ConfigureAwait(false) is object startedByOtherCall)
			{
				return startedByOtherCall;
			}

			IReadOnlyList<RunningInventor> others = OtherInventors(installations, release.Year);

			// A hidden Inventor is always its own process, so it never takes the one that the user works in.
			newInstance |= startHidden;

			if (others.Count > 0 && newInstance is false)
				return StartingOrNoBridge(release, others);

			// The processes that ran before the start. They are never the new instance, and the session never moves to one.
			existing = newInstance ? [.. others.Select(static inventor => inventor.ProcessId)] : [];
			process = startHidden ? InventorLauncher.StartHidden(release.ExecutablePath) : InventorLauncher.Start(release.ExecutablePath);

			// Only a process that this server started can be closed with inventor_stop.
			started.Add(process.Id);
		}
		catch (Win32Exception exception)
		{
			return new
			{
				error = "start-failed",
				message = $"{release.DisplayName} could not be started. Nothing is running.",
				detail = $"{exception.Message} (Win32 error {exception.NativeErrorCode})"
			};
		}
		finally
		{
			_ = _startGate.Release();
		}

		if (startHidden)
		{
			_ = InventorLauncher.DisablePowerThrottling(process);

			// No user can see a hidden Inventor, so it ends with the server, also when the server is ended by force.
			_ = jobs.Add(process);
		}

		// The session uses the release that it started, so the wait and every later call reach its pipe only.
		// A new instance locks the session to its process at once, so the wait never takes the pipe of an Inventor that
		// ran before.
		if (newInstance)
			selection.ChooseProcess(release.Year, process.Id);
		else
			selection.Choose(release.Year);

		using (process)
		{
			return await WaitForBridgeAsync(bridge, selection, installations, started, jobs, release, process, newInstance ? existing : null, WindowNote(startHidden, modeSource, saved, releaseNote), progress, cancellationToken).ConfigureAwait(false);
		}
	}

	/// <summary>
	/// 	Chooses the release in a run where no person can answer: the one that ran last, or else the newest.
	/// </summary>
	/// <remarks>
	/// 	The release that ran last is the default of Windows for Inventor files. It comes first, because the newest
	/// 	release can save a file that the user's own release cannot open.
	/// </remarks>
	/// <param name="deployed">
	/// 	The releases that can start, at least one.
	/// </param>
	/// <param name="defaultYear">
	/// 	The release that ran last, or null.
	/// </param>
	/// <returns>
	/// 	The release, and the text for the result.
	/// </returns>
	private static (InventorRelease Release, string Note) ChooseReleaseWithNoPerson(List<InventorRelease> deployed, int? defaultYear)
	{
		InventorRelease? preferred = deployed.Find(candidate => candidate.Year == defaultYear);
		InventorRelease release = preferred ?? deployed.MaxBy(static candidate => candidate.Year)!;
		string reason = preferred is null ? "the newest release with the add-in" : "the release that ran last";

		return (release, $"No version was given, so {release.DisplayName} started: {reason}. To use another release, call inventor_start with version.");
	}

	/// <summary>
	/// 	Lists the Inventor processes of a release that can be the one that still starts, or that has no bridge.
	/// </summary>
	/// <remarks>
	/// 	A process that a program started through COM belongs to that program, so it does not count as the release running.
	/// </remarks>
	private static IReadOnlyList<RunningInventor> OtherInventors(InventorInstallations installations, int releaseYear) =>
		[.. installations.Running(releaseYear).Where(static inventor => inventor.IsAutomation is false)];

	private static object StartingOrNoBridge(InventorRelease release, IReadOnlyList<RunningInventor> processes) => new
	{
		error = "inventor-starting-or-no-bridge",
		message = $"{release.DisplayName} is running, but it does not host the MCP bridge. Either it is still starting, " +
			"or the add-in did not load. Nothing was started, because a second Inventor of the same release is seldom what the user wants. It would get its own bridge." +
			" When the user asks for one more Inventor of this release, call inventor_start with newInstance." +
			" A different release can be started with version. A process with no main window is a hidden " +
			$"instance, ex. one started through COM. See the logs in %LOCALAPPDATA%\\TylerWarner\\InventorMcp\\{release.Year}.",
		processes
	};

	/// <summary>
	/// 	Reports the Inventor that this call can use in place of a new one, so that nothing starts.
	/// </summary>
	/// <remarks>
	/// 	The list of running releases leaves out each automation process, so it never has a hidden Inventor of this
	/// 	server. That Inventor is examined on its own.
	/// </remarks>
	/// <returns>
	/// 	The result of the call, or null when nothing that fits runs.
	/// </returns>
	private static async Task<object?> ReportRunningAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		StartedInventors started,
		HiddenInventorJobs jobs,
		int? requested,
		bool? hidden,
		CancellationToken cancellationToken)
	{
		if (hidden is true)
			return await ReportOwnHiddenAsync(bridge, selection, installations, started, jobs, requested, onlyProcess: null, cancellationToken).ConfigureAwait(false);

		// The hidden Inventor that this session uses now comes before an Inventor that the user opened.
		if (hidden is null
			&& selection.ChosenProcessId is int current
			&& await ReportOwnHiddenAsync(bridge, selection, installations, started, jobs, requested, current, cancellationToken).ConfigureAwait(false) is object own)
		{
			return own;
		}

		if (await ReportRunningBridgeAsync(bridge, selection, requested, cancellationToken).ConfigureAwait(false) is object bridgeRuns)
			return bridgeRuns;

		return hidden is null
			? await ReportOwnHiddenAsync(bridge, selection, installations, started, jobs, requested, onlyProcess: null, cancellationToken).ConfigureAwait(false)
			: null;
	}

	/// <summary>
	/// 	Reports a hidden Inventor that this server started, and makes this session use it.
	/// </summary>
	/// <remarks>
	/// 	An Inventor that still loads has no pipe, so it comes from the process list. Without that check, a second call
	/// 	during the start opens a second Inventor.
	/// </remarks>
	/// <returns>
	/// 	The result of the call, or null when this server has no such Inventor.
	/// </returns>
	private static async Task<object?> ReportOwnHiddenAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		StartedInventors started,
		HiddenInventorJobs jobs,
		int? requested,
		int? onlyProcess,
		CancellationToken cancellationToken)
	{
		// Else a switch that runs in parallel can close this Inventor just after the choice.
		await _switchGate.WaitAsync(cancellationToken).ConfigureAwait(false);

		try
		{
			if (FindHidden(selection, started, requested, onlyProcess, skipClosing: true) is { } running)
			{
				selection.ChooseProcess(running.ReleaseYear, running.ProcessId);

				try
				{
					object own = await AlreadyRunningAsync(bridge, cancellationToken).ConfigureAwait(false);

					// The start that returned still-starting did not reach the shield.
					return await ShieldHiddenAsync(bridge, selection, started, jobs, cancellationToken).ConfigureAwait(false) ?? own;
				}
				catch (InventorBridgeException exception) when (exception.Code == BridgeErrorCodes.NotRunning)
				{
					// The process ended since the pipe check, or its pipe is gone. The process list tells which.
				}
				catch (InventorBridgeException exception)
				{
					return new { error = exception.Code, message = exception.Message, detail = exception.Detail };
				}
			}

			RunningInventor? loading = installations.Running(requested).FirstOrDefault(inventor =>
				inventor.IsAutomation
				&& (onlyProcess is null || inventor.ProcessId == onlyProcess)
				&& started.Contains(inventor.ProcessId)
				&& started.IsClosing(inventor.ProcessId) is false);

			if (loading is null)
				return null;

			if ((loading.ReleaseYear ?? requested) is int year)
				selection.ChooseProcess(year, loading.ProcessId);

			return new
			{
				status = "still-starting",
				processId = loading.ProcessId,
				message = $"The hidden Inventor process {loading.ProcessId}, which this server started before, still loads. Nothing more was started. " +
					"Call inventor_session with waitSeconds to wait for it. If it never answers, tell the user. Only when the user then " +
					"asks for one more Inventor, call inventor_start with newInstance."
			};
		}
		finally
		{
			_ = _switchGate.Release();
		}
	}

	/// <summary>
	/// 	Reports the bridge of the release that this call is about, when one runs, so that nothing starts.
	/// </summary>
	/// <remarks>
	/// 	A retry after the form runs this check again, because the state can change while the form is open.
	/// </remarks>
	/// <returns>
	/// 	The result of the call, or null when the release must start.
	/// </returns>
	private static async Task<object?> ReportRunningBridgeAsync(BridgeClient bridge, ReleaseSelection selection, int? requested, CancellationToken cancellationToken)
	{
		if (requested is int requestedYear)
		{
			// Only the pipe of that release counts. A different release that runs is not "already running".
			if (selection.RunningReleases().Contains(requestedYear) is false)
				return null;

			selection.Choose(requestedYear);

			try
			{
				return await AlreadyRunningAsync(bridge, cancellationToken).ConfigureAwait(false);
			}
			catch (InventorBridgeException exception) when (exception.Code == BridgeErrorCodes.NotRunning)
			{
				// The release stopped since the pipe check, so it is started.
				return null;
			}
			catch (InventorBridgeException exception)
			{
				return new { error = exception.Code, message = exception.Message, detail = exception.Detail };
			}
		}

		try
		{
			return await AlreadyRunningAsync(bridge, cancellationToken).ConfigureAwait(false);
		}
		catch (InventorBridgeException exception) when (exception.Code == BridgeErrorCodes.NotRunning)
		{
			// No session runs, so one is started.
			return null;
		}
		catch (InventorBridgeException exception)
		{
			// Any other failure came from a session that is running, so starting a second Inventor cannot help.
			return new
			{
				error = exception.Code,
				message = exception.Code == BridgeErrorCodes.ReleaseRequired
					? exception.Message + " To start a release that is not running, call inventor_start with version."
					: exception.Message,
				detail = exception.Detail
			};
		}
	}

	/// <summary>
	/// 	Calls the bridge of the selected release, and reports that nothing needs to start.
	/// </summary>
	private static async Task<object> AlreadyRunningAsync(BridgeClient bridge, CancellationToken cancellationToken)
	{
		Contracts.Models.SessionInfo session = await bridge
			.InvokeAsync<Contracts.Models.SessionInfo>(BridgeOperations.Session, null, cancellationToken)
			.ConfigureAwait(false);

		return new
		{
			status = "already-running",
			message = $"Autodesk Inventor {session.ReleaseYear} already hosts the MCP bridge. Nothing was started. " +
				"This session uses that release.",
			session
		};
	}

	/// <summary>
	/// 	Waits for the started Inventor to host the bridge, and reports the result.
	/// </summary>
	/// <remarks>
	/// 	The wait does not hold other calls, so one can move the session (ex. inventor_use_release). The bridge then
	/// 	reaches that other Inventor. So the wait follows its own process, never the choice of the session, and it stops
	/// 	when the choice changes.
	/// </remarks>
	/// <param name="existing">
	/// 	For a new instance, the Inventor processes of the release that ran before the start, else null.
	/// </param>
	/// <param name="windowNote">
	/// 	What the result says about the window, and where the choice came from (see <see cref="WindowNote"/>).
	/// </param>
	internal static async Task<object> WaitForBridgeAsync(
		BridgeClient bridge,
		ReleaseSelection selection,
		InventorInstallations installations,
		StartedInventors started,
		HiddenInventorJobs jobs,
		InventorRelease release,
		Process process,
		HashSet<int>? existing,
		string windowNote,
		IProgress<ProgressNotificationValue> progress,
		CancellationToken cancellationToken)
	{
		Stopwatch stopwatch = Stopwatch.StartNew();

		// The process that this start reports.
		int processId = process.Id;

		// The choice of this start. A different count means that another call made a choice since.
		int generation = selection.Generation;

		while (true)
		{
			// A launcher can hand the start over to a different process. The start then follows the one new process.
			if (existing is not null && processId == process.Id && process.HasExited && OwnProcesses() is [int handedOver])
			{
				processId = handedOver;
				started.Add(handedOver);

				if (selection.Generation == generation)
				{
					selection.ChooseProcess(release.Year, handedOver);
					generation = selection.Generation;
				}
			}

			progress.Report(new ProgressNotificationValue
			{
				Progress = (float)stopwatch.Elapsed.TotalSeconds,
				Total = (float)_startWaitLimit.TotalSeconds,
				Message = $"Waiting for {release.DisplayName} to load the MCP bridge add-in."
			});

			if (Moved() is { } movedBefore)
				return movedBefore;

			bool answered;

			try
			{
				answered = await bridge.TryConnectAsync(cancellationToken).ConfigureAwait(false);
			}
			catch (InventorBridgeException exception)
			{
				// A wait cannot change this (ex. every connection in use, or a pipe of a different Windows user), and a
				// thrown exception would reach the client as an opaque protocol error.
				return Moved() ?? new { error = exception.Code, message = exception.Message, detail = exception.Detail };
			}

			// The connect follows the choice of the session, so it can have reached a different Inventor.
			if (Moved() is { } movedDuringConnect)
				return movedDuringConnect;

			if (answered)
			{
				// After a launcher hand-over, the process that hosts the bridge is not the one that was started. It counts as
				// started only when the started process exited. Else it can be an Inventor that the user opened meanwhile.
				if (bridge.InventorProcessId is int hosting && hosting != processId)
				{
					if (process.HasExited is false || existing?.Contains(hosting) is true)
						return SessionMoved(release, processId, selection.Chosen, hosting, windowNote);

					processId = hosting;
					started.Add(hosting);
				}

				bool hidden = AutomationProcess.IsAutomation(processId);

				if (hidden && await ShieldHiddenAsync(bridge, selection, started, jobs, cancellationToken).ConfigureAwait(false) is { } taken)
					return taken;

				if (Moved() is { } movedDuringShield)
					return movedDuringShield;

				return new
				{
					status = "started",
					release = release.DisplayName,
					processId,
					newInstance = existing is not null,
					hidden,
					window = windowNote,
					message = StartedMessage(processId, existing?.Count)
				};
			}

			// A dialog before the add-in loads (ex. the Vault "Log In") needs a person, so a longer wait cannot help.
			BlockState? block = await bridge.GetStartingBlockStateAsync(cancellationToken).ConfigureAwait(false);

			// The examined process also comes from the choice of the session.
			if (Moved() is { } movedDuringCheck)
				return movedDuringCheck;

			if (block is { Blocked: true, Dialogs.Count: > 0 } blocked)
			{
				return new
				{
					status = "waiting-for-user",
					release = release.DisplayName,
					processId,
					message = $"{release.DisplayName} is running, but a dialog waits for the user before the MCP bridge add-in can " +
						"load. Tell the user, and never answer the dialog for them. Then call inventor_session with waitSeconds. " +
						"Do not call inventor_start again.",
					blockedByDialog = blocked.Summary,
					dialogs = blocked.Dialogs.Select(dialog => DescribeDialog(dialog, bridge.DialogSettings))
				};
			}

			// A launcher that hands over to another Inventor process would look like an exit, so only an exit with no
			// Inventor left is a failure. For a new instance, an Inventor that ran before the start does not count.
			if (Exited() is { } exited)
				return exited;

			if (stopwatch.Elapsed >= _startWaitLimit)
			{
				return new
				{
					status = "still-starting",
					release = release.DisplayName,
					processId,
					message = $"{release.DisplayName} is running, but the MCP bridge did not answer within " +
						$"{_startWaitLimit.TotalSeconds:0} s. Inventor may be waiting for the user at a sign-in or recovery dialog. " +
						"Call inventor_session with waitSeconds to wait longer. Do not call inventor_start again."
				};
			}

			await Task.Delay(_startPollInterval, cancellationToken).ConfigureAwait(false);
		}

		// The processes that can belong to this start. Another process that this server started belongs to a different start.
		int[] OwnProcesses() =>
			[.. NewInventorProcesses(installations, release.Year, existing).Where(id => id == processId || started.Contains(id) is false)];

		object? Exited() => process.HasExited && OwnProcesses().Length == 0
			? new
			{
				error = "inventor-exited",
				message = $"{release.DisplayName} started and then exited before the MCP bridge answered. " +
					$"See addin-startup.log and addin.log in %LOCALAPPDATA%\\TylerWarner\\InventorMcp\\{release.Year}.",
				exitCode = process.ExitCode
			}
			: null;

		object? Moved() => selection.Generation == generation
			? null
			: Exited() ?? SessionMoved(release, processId, selection.Chosen, selection.ChosenProcessId, windowNote);
	}

	/// <summary>
	/// 	The result of a start whose session no longer uses the Inventor that it started.
	/// </summary>
	/// <param name="release">
	/// 	The release that was started.
	/// </param>
	/// <param name="processId">
	/// 	The process that was started, or that took over from it.
	/// </param>
	/// <param name="sessionRelease">
	/// 	The release that the session uses now, or null.
	/// </param>
	/// <param name="sessionProcessId">
	/// 	The process that the session uses now, or null when it chose none.
	/// </param>
	/// <param name="windowNote">
	/// 	What the result says about the window.
	/// </param>
	/// <returns>
	/// 	The result.
	/// </returns>
	private static object SessionMoved(InventorRelease release, int processId, int? sessionRelease, int? sessionProcessId, string windowNote) => new
	{
		status = SessionMovedStatus,
		release = release.DisplayName,
		processId,
		sessionRelease,
		sessionProcessId,
		window = windowNote,
		message = $"{release.DisplayName} was started as process {processId}, but this session does not use it: " +
			"another call changed the Inventor that the session uses, or another Inventor answered first. " +
			$"It can still be loading. To use it, call inventor_use_release with version {release.Year} and processId {processId}. " +
			"A not-found result means that it has not loaded yet, so call it again later. Do not call inventor_start again."
	};

	/// <summary>
	/// 	The message of a start that worked.
	/// </summary>
	/// <param name="processId">
	/// 	The process that this session uses.
	/// </param>
	/// <param name="ranBefore">
	/// 	For a new instance, how many Inventor processes of the release ran before the start, else null.
	/// </param>
	/// <returns>
	/// 	The message. It names the other processes only when some ran.
	/// </returns>
	internal static string StartedMessage(int processId, int? ranBefore)
	{
		string instance = ranBefore switch
		{
			null => string.Empty,
			0 => $"This session uses only the new Inventor process {processId}. ",
			_ => $"This session uses only the new Inventor process {processId}. The Inventor that already ran did not change. "
		};

		return "Inventor started and the MCP bridge add-in answered. " + instance + "Call inventor_session to confirm the session. " +
			"Inventor can still be finishing its start, or waiting for the user at a sign-in or recovery dialog.";
	}

	/// <summary>
	/// 	Lists the Inventor processes of the release that did not run before the start.
	/// </summary>
	/// <param name="installations">
	/// 	Gives the Inventor processes.
	/// </param>
	/// <param name="releaseYear">
	/// 	The release that was started.
	/// </param>
	/// <param name="existing">
	/// 	The processes that ran before the start, or null to count every process.
	/// </param>
	/// <returns>
	/// 	The process ids.
	/// </returns>
	private static int[] NewInventorProcesses(InventorInstallations installations, int releaseYear, HashSet<int>? existing) =>
		[.. OtherInventors(installations, releaseYear)
			.Select(static inventor => inventor.ProcessId)
			.Where(processId => existing?.Contains(processId) is not true)];

	/// <summary>
	/// 	Asks the user which release to start, the same way as the other questions of the server.
	/// </summary>
	/// <remarks>
	/// 	The server must be the server of the request. On 2026-07-28 the client declares its capabilities with each
	/// 	request, and the capabilities of the root server are null.
	/// </remarks>
	/// <returns>
	/// 	The answer, or null when the client cannot show the question.
	/// </returns>
	private static async Task<ElicitResult?> AskReleaseAsync(McpServer server, IReadOnlyList<InventorRelease> releases, CancellationToken cancellationToken)
	{
		if (ToolPipeline.CanAskUser(server) is false)
			return null;

		try
		{
			return await server.ElicitAsync(ChooseReleaseForm(releases), cancellationToken).ConfigureAwait(false);
		}
		catch (McpException)
		{
			return null;
		}
	}

	private static ElicitRequestParams ChooseReleaseForm(IReadOnlyList<InventorRelease> releases) => new()
	{
		Message = "More than one Inventor release can host the MCP bridge. Which release should start?",
		RequestedSchema = new ElicitRequestParams.RequestSchema
		{
			Properties = new Dictionary<string, ElicitRequestParams.PrimitiveSchemaDefinition>(StringComparer.Ordinal)
			{
				[ReleaseField] = new ElicitRequestParams.TitledSingleSelectEnumSchema
				{
					Title = "Inventor release",
					OneOf =
					[
						.. releases.Select(static release => new ElicitRequestParams.EnumSchemaOption
						{
							Const = release.Year.ToString(CultureInfo.InvariantCulture),
							Title = release.DisplayName
						})
					]
				}
			},
			Required = [ReleaseField]
		}
	};

	private static int? ReadChosenYear(ElicitResult answer)
	{
		if (answer.Content?.TryGetValue(ReleaseField, out JsonElement value) is not true)
			return null;

		string? text = value.ValueKind switch
		{
			JsonValueKind.String => value.GetString(),
			JsonValueKind.Number => value.GetRawText(),
			_ => null
		};

		return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int year) ? year : null;
	}

	private static object AddInNotDeployed(IReadOnlyList<InventorRelease> releases, IReadOnlyList<InventorRelease> installed) => new
	{
		error = "addin-not-deployed",
		message = "The MCP bridge add-in is not deployed for the release, so Inventor would start without the bridge. " +
			"Nothing was started. Tell the user, and stop. The user decides if the add-in is deployed: do not build or deploy it unless the user asks. " +
			"The user can run the install command, change the MSI install, or build it from the source, the same way that the server was installed. Each one needs Inventor closed.",
		installCommand = SetupCommand.InstallCommandFor(releases, installed),
		releases = releases.Select(static release => new
		{
			release = release.DisplayName,
			installer = $"Run the MSI of the installed version again, choose Change, and select 'Add-in for Inventor {release.Year}'.",
			developmentDeploy = $"dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -p:AutodeskVersion={release.Year} -p:DeployAddIn=true",
			bundleDeploy = $"dotnet build Source/TylerWarner.InventorMcp.AddIn/TylerWarner.InventorMcp.AddIn.csproj -c Release -p:AutodeskVersion={release.Year} -p:DeployBundle=true"
		})
	};
}
