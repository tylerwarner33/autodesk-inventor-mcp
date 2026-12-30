using System.IO.Pipelines;

using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The end of the server when the client is gone and a tool call still runs.
/// </summary>
/// <remarks>
/// 	The real host and the real MCP session, over streams in place of stdin and stdout, with fake time.
/// </remarks>
[Trait("Level", "Unit")]
public sealed class HungCallWatchTests
{
	private static readonly TimeSpan _stopWait = TimeSpan.FromSeconds(10);
	private static readonly TimeSpan _work = ProcessorIdleTime.SampleInterval * ProcessorIdleTime.WorkShare;

	/// <summary>
	/// 	A call can also ignore the cancel, ex. one that turns the iLogic rules on again.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ServerEndsWhenACallNeverReturns(bool ignoresCancel)
	{
		await using HungServer server = await HungServer.StartAsync(ignoresCancel);

		await server.LeaveAsync();
		await server.AdvanceAsync(HungCallWatch.HungAfter - HungCallWatch.CheckInterval);
		Assert.False(server.IsStopping);

		await server.AdvanceAsync(HungCallWatch.CheckInterval);
		await server.WaitForStopAsync(_stopWait);
		Assert.True(server.Started.IsHung(Environment.ProcessId));
	}

	[Fact]
	public async Task ServerWaitsWhileInventorWorks()
	{
		await using HungServer server = await HungServer.StartAsync();
		server.WorksInInterval = _work;

		await server.LeaveAsync();
		await server.AdvanceAsync(HungCallWatch.HungAfter * 3);
		Assert.False(server.IsStopping);

		server.WorksInInterval = _work / 10;
		await server.AdvanceAsync(HungCallWatch.HungAfter);
		await server.WaitForStopAsync(_stopWait);
	}

	[Fact]
	public async Task ServerWaitsWhileADialogIsOpen()
	{
		await using HungServer server = await HungServer.StartAsync();
		server.Bridge.Dialogs.Dialogs = [new DialogSnapshot(0x1234, "Save", "#32770", "Win32", "Save changes?", [])];

		await server.LeaveAsync();
		await server.AdvanceAsync(HungCallWatch.HungAfter * 2);

		Assert.False(server.IsStopping);
	}

	[Fact]
	public async Task ServerEndsAtOnceWhenTheCallReturns()
	{
		await using HungServer server = await HungServer.StartAsync();
		await server.LeaveAsync();

		server.Finish();

		await server.WaitForStopAsync(_stopWait);
		Assert.False(server.Started.IsHung(Environment.ProcessId));
	}

	/// <summary>
	/// 	With the client there, a call can take any time.
	/// </summary>
	[Fact]
	public async Task ServerStaysWhileTheClientIsConnected()
	{
		await using HungServer server = await HungServer.StartAsync();

		await server.AdvanceAsync(HungCallWatch.HungAfter * 2);

		Assert.False(server.IsStopping);
	}

	/// <summary>
	/// 	A server with one call that runs until the test finishes it.
	/// </summary>
	private sealed class HungServer : IAsyncDisposable
	{
		private readonly Pipe _toServer = new();
		private readonly Pipe _toClient = new();
		private readonly TaskCompletionSource _entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private readonly TaskCompletionSource _finish = new(TaskCreationOptions.RunContinuationsAsynchronously);
		private IHost _host = null!;
		private McpClient _client = null!;
		private TimeSpan _used;
		private int _reads;

		public TestBridge Bridge { get; } = new();

		public StartedInventors Started { get; } = new();

		public TimeSpan WorksInInterval { get; set; }

		public bool IsStopping => _host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping.IsCancellationRequested;

		public static async Task<HungServer> StartAsync(bool ignoresCancel = false)
		{
			HungServer server = new();
			(Task<string> call, TestConnection connection, TestRequest request) = await server.Bridge.StartCallAsync();
			await connection.RespondAsync(request.Id, "connected");
			_ = await call;

			HostApplicationBuilder builder = Host.CreateApplicationBuilder();
			_ = builder.Logging.ClearProviders();
			_ = builder.Services
				.Configure<HostOptions>(static options => options.ShutdownTimeout = TimeSpan.FromSeconds(1))
				.AddSingleton<TimeProvider>(server.Bridge.Time)
				.AddSingleton<IBlockingDialogs>(server.Bridge.Dialogs)
				.AddSingleton(server.Bridge.Client)
				.AddSingleton(server.Started)
				.AddSingleton<Func<int, TimeSpan?>>(server.ReadProcessorTime)
				.AddMcpServer()
				.WithStreamServerTransport(server._toServer.Reader.AsStream(), server._toClient.Writer.AsStream())
				.WithHungCallWatch()
				.WithTools([McpServerTool.Create(
					(CancellationToken cancellationToken) => server.HangAsync(ignoresCancel ? CancellationToken.None : cancellationToken),
					new McpServerToolCreateOptions { Name = "hang" })]);

			server._host = builder.Build();
			await server._host.StartAsync(TestContext.Current.CancellationToken);
			server._client = await McpClient.CreateAsync(
				new StreamClientTransport(server._toServer.Writer.AsStream(), server._toClient.Reader.AsStream()),
				cancellationToken: TestContext.Current.CancellationToken);

			// Its answer never comes, or comes after the client left.
			_ = server._client.CallToolAsync("hang", cancellationToken: TestContext.Current.CancellationToken).AsTask()
				.ContinueWith(static abandoned => _ = abandoned.Exception, TaskScheduler.Default);
			await server._entered.Task.WaitAsync(_stopWait, TestContext.Current.CancellationToken);

			return server;
		}

		public void Finish() => _finish.SetResult();

		/// <summary>
		/// 	Closes the input of the server, as Windows does when the client process ends.
		/// </summary>
		public async Task LeaveAsync()
		{
			await _toServer.Writer.CompleteAsync();

			// The first read of the processor time shows that the watch runs, so the fake time moves only after it.
			await TestBridge.WaitUntilAsync(() => Volatile.Read(ref _reads) > 0);
			await Task.Delay(50, TestContext.Current.CancellationToken);
		}

		public async Task AdvanceAsync(TimeSpan total)
		{
			for (TimeSpan moved = TimeSpan.Zero; moved < total; moved += HungCallWatch.CheckInterval)
			{
				int reads = Volatile.Read(ref _reads);
				Bridge.Time.Advance(HungCallWatch.CheckInterval);

				// With the client there, the watch does not read.
				if (reads > 0)
					await TestBridge.WaitUntilAsync(() => Volatile.Read(ref _reads) > reads);

				await Task.Delay(5, TestContext.Current.CancellationToken);
			}
		}

		public Task WaitForStopAsync(TimeSpan limit) =>
			_host.WaitForShutdownAsync(TestContext.Current.CancellationToken).WaitAsync(limit, TestContext.Current.CancellationToken);

		public async ValueTask DisposeAsync()
		{
			_ = _finish.TrySetResult();
			await _host.StopAsync(CancellationToken.None);
			_host.Dispose();
			await _client.DisposeAsync();
			await Bridge.DisposeAsync();
		}

		private async Task HangAsync(CancellationToken cancellationToken)
		{
			_entered.SetResult();
			await _finish.Task.WaitAsync(cancellationToken);
		}

		private TimeSpan? ReadProcessorTime(int processId)
		{
			_used += WorksInInterval;
			_ = Interlocked.Increment(ref _reads);

			return _used;
		}
	}
}
