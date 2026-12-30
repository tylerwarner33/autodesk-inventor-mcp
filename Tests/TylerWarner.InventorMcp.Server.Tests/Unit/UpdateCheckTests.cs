using System.Net;

using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Setup;

using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	When the server asks nuget.org for a newer version, and when the user hears about it. No test uses the internet.
/// </summary>
[Trait("Level", "Unit")]
public sealed class UpdateCheckTests : IDisposable
{
	private readonly string _folder = Directory.CreateTempSubdirectory("InventorMcp.Tests.").FullName;

	private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero));

	private readonly FakeNuGet _nuget = new();

	private string StateFile => Path.Combine(_folder, "UpdateCheck.json");

	/// <inheritdoc/>
	public void Dispose()
	{
		_nuget.Dispose();
		Directory.Delete(_folder, recursive: true);
	}

	[Fact]
	public async Task UserHearsAboutANewerReleaseOneTime()
	{
		_nuget.Answer = Registration(("5.1.0", true), ("5.2.0", true), ("5.3.0-preview.1", true));
		using UpdateCheck check = Create("5.1.0");

		// The first call starts the check, and does not wait for it.
		Assert.Null(check.TakeNotice());
		await check.LastCheck;

		UpdateNotice notice = Assert.IsType<UpdateNotice>(check.TakeNotice());
		Assert.Equal("5.1.0", notice.Running);
		Assert.Equal("5.2.0", notice.Available);
		Assert.Equal("dotnet tool exec TylerWarner.Inventor.Mcp@5.2.0 install", notice.Command);
		Assert.EndsWith("/releases/tag/v5.2.0", notice.ReleaseNotes, StringComparison.Ordinal);

		Assert.Null(check.TakeNotice());
	}

	[Theory]
	[InlineData("5.1.0-preview.1", "5.3.0-preview.2")]
	[InlineData("5.1.0", "5.2.0")]
	[InlineData("5.2.0", null)]
	[InlineData("6.0.0", null)]
	public async Task OnlyAUserOfAPreviewHearsAboutAPreview(string current, string? expected)
	{
		_nuget.Answer = Registration(("5.2.0", true), ("5.3.0-preview.2", true));

		Assert.Equal(expected, (await CheckAndTakeAsync(current))?.Available);
	}

	[Fact]
	public async Task UnlistedVersionIsNotOffered()
	{
		_nuget.Answer = Registration(("5.1.0-preview.1", false), ("5.1.0-preview.2", true), ("5.1.0-preview.3", false));

		Assert.Equal("5.1.0-preview.2", (await CheckAndTakeAsync("5.1.0-preview.1"))?.Available);
	}

	[Fact]
	public async Task PageWithOnlyAnAddressIsRead()
	{
		_nuget.Answer = """{ "items": [ { "@id": "https://api.nuget.org/page-1.json" }, { "@id": "https://example.com/page-2.json" } ] }""";
		_nuget.Pages["https://api.nuget.org/page-1.json"] = """{ "items": [ { "catalogEntry": { "version": "5.2.0" } } ] }""";
		_nuget.Pages["https://example.com/page-2.json"] = """{ "items": [ { "catalogEntry": { "version": "9.0.0" } } ] }""";

		Assert.Equal("5.2.0", (await CheckAndTakeAsync("5.1.0"))?.Available);
		Assert.DoesNotContain(_nuget.Requests, static request => request.Contains("example.com", StringComparison.Ordinal));
	}

	[Fact]
	public async Task ServersOfOneUserAskOneTimeEachDay()
	{
		_nuget.Answer = Registration(("5.1.0", true));

		using UpdateCheck first = Create("5.1.0");
		_ = first.TakeNotice();
		await first.LastCheck;

		using UpdateCheck second = Create("5.1.0");
		_ = second.TakeNotice();
		await second.LastCheck;
		_ = Assert.Single(_nuget.Requests);

		// A server that runs for a long time asks again, with no restart.
		_time.Advance(UpdateCheck.CheckInterval);
		_ = first.TakeNotice();
		await first.LastCheck;
		Assert.Equal(2, _nuget.Requests.Count);
	}

	[Fact]
	public async Task SameVersionIsToldAgainOnlyAfterAWeekAndANewOneAtOnce()
	{
		_nuget.Answer = Registration(("5.2.0", true));
		Assert.NotNull(await CheckAndTakeAsync("5.1.0"));

		_time.Advance(UpdateCheck.RepeatInterval - TimeSpan.FromHours(2));
		Assert.Null(await CheckAndTakeAsync("5.1.0"));

		_time.Advance(TimeSpan.FromHours(2));
		Assert.Equal("5.2.0", (await CheckAndTakeAsync("5.1.0"))?.Available);

		_time.Advance(UpdateCheck.CheckInterval);
		_nuget.Answer = Registration(("5.2.0", true), ("5.2.1", true));
		Assert.Equal("5.2.1", (await CheckAndTakeAsync("5.1.0"))?.Available);
	}

	[Fact]
	public async Task InstalledUpdateIsNotOfferedToAServerThatStillRuns()
	{
		_nuget.Answer = Registration(("5.2.0", true));
		using UpdateCheck check = Create("5.1.0", installed: "5.2.0");

		_ = check.TakeNotice();
		await check.LastCheck;

		Assert.Null(check.TakeNotice());
	}

	[Theory]
	[InlineData(null)]
	[InlineData("not JSON")]
	[InlineData("{}")]
	[InlineData("""{ "items": [ { "items": [ { "catalogEntry": { "version": 5 } } ] } ] }""")]
	[InlineData("""{ "items": 5 }""")]
	public async Task WrongAnswerGivesNoMessageAndNoSecondRequestThatDay(string? answer)
	{
		_nuget.Answer = answer;

		Assert.Null(await CheckAndTakeAsync("5.1.0"));
		Assert.Null(await CheckAndTakeAsync("5.1.0"));
		_ = Assert.Single(_nuget.Requests);
	}

	[Theory]
	[InlineData("not JSON")]
	[InlineData("""{ "checkedAt": "2099-01-01T00:00:00Z" }""")]
	public async Task WrongStateFileDoesNotStopTheCheck(string state)
	{
		await File.WriteAllTextAsync(StateFile, state, TestContext.Current.CancellationToken);
		_nuget.Answer = Registration(("5.2.0", true));

		Assert.Equal("5.2.0", (await CheckAndTakeAsync("5.1.0"))?.Available);
	}

	[Theory]
	[InlineData(true, "5.4.0")]
	[InlineData(false, null)]
	public async Task OldAnswerIsNotOfferedWhenACheckIsDue(bool internet, string? expected)
	{
		await File.WriteAllTextAsync(
			StateFile,
			"""{ "checkedAt": "2026-11-20T12:00:00Z", "latestStable": "5.3.0", "latest": "5.3.0", "notifiedVersion": "5.3.0", "notifiedAt": "2026-11-20T12:00:00Z" }""",
			TestContext.Current.CancellationToken);
		_nuget.Answer = internet ? Registration(("5.3.0", false), ("5.4.0", true)) : null;
		using UpdateCheck check = Create("5.2.0");

		Assert.Null(check.TakeNotice());
		await check.LastCheck;
		_time.Advance(UpdateCheck.LookInterval);

		Assert.Equal(expected, check.TakeNotice()?.Available);
	}

	[Fact]
	public async Task StateFileThatCannotBeReadStaysAsItIs()
	{
		_nuget.Answer = Registration(("5.2.0", true));
		Assert.NotNull(await CheckAndTakeAsync("5.1.0"));
		string state = await File.ReadAllTextAsync(StateFile, TestContext.Current.CancellationToken);

		await using (FileStream locked = new(StateFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
			Assert.Null(await CheckAndTakeAsync("5.1.0"));

		_ = Assert.Single(_nuget.Requests);
		Assert.Equal(state, await File.ReadAllTextAsync(StateFile, TestContext.Current.CancellationToken));
	}

	[Fact]
	public async Task ServersAtTheSameMomentAskAndTellOneTime()
	{
		_nuget.Answer = Registration(("5.2.0", true));
		UpdateCheck[] servers = [.. Enumerable.Range(0, 8).Select(_ => Create("5.1.0"))];

		// The check can end while the other servers still look, so the message can be in each of the two rounds.
		UpdateNotice?[] first = await TakeAllAsync();
		await Task.WhenAll(servers.Select(static server => server.LastCheck));
		_ = Assert.Single(_nuget.Requests);

		_time.Advance(UpdateCheck.LookInterval);
		UpdateNotice?[] second = await TakeAllAsync();
		_ = Assert.Single(first.Concat(second), static notice => notice is not null);
		Assert.Equal([StateFile], Directory.GetFiles(_folder));

		foreach (UpdateCheck server in servers)
			server.Dispose();

		async Task<UpdateNotice?[]> TakeAllAsync() => await Task.WhenAll(servers.Select(static server => Task.Run(server.TakeNotice)));
	}

	[Fact]
	public async Task StateFileThatCannotBeWrittenGivesNoRequestAndNoMessage()
	{
		_nuget.Answer = Registration(("5.2.0", true));
		_ = Directory.CreateDirectory(StateFile);

		Assert.Null(await CheckAndTakeAsync("5.1.0"));
		Assert.Empty(_nuget.Requests);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("unknown")]
	public async Task ServerWithNoVersionDoesNothing(string? current)
	{
		_nuget.Answer = Registration(("5.2.0", true));

		Assert.Null(await CheckAndTakeAsync(current));
		Assert.Empty(_nuget.Requests);
		Assert.False(File.Exists(StateFile));
	}

	[Theory]
	[InlineData(@"C:\Apps\InventorMcp\Current", true)]
	[InlineData(@"C:\Apps\InventorMcp\Versions\5.1.0", true)]
	[InlineData(@"C:\Apps\InventorMcp\Server", false)]
	[InlineData(@"C:\Users\Name\.nuget\packages\tylerwarner.inventor.mcp\5.1.0\tools\net10.0\any", false)]
	public void OnlyTheCopyOfTheInstallCommandIsAnInstalledCopy(string folder, bool expected) =>
		Assert.Equal(expected, new InstallLocations(folder, @"C:\Apps\InventorMcp", @"C:\Data\Autodesk").IsInstalledCopy(folder));

	[Fact]
	public void InstalledVersionIsTheTargetOfTheLink()
	{
		InstallLocations locations = new(_folder, _folder, _folder);
		Assert.Null(locations.InstalledVersion());

		_ = Directory.CreateDirectory(Path.Combine(locations.VersionsFolder, "5.2.0"));
		ServerInstaller installer = new(locations);
		installer.Prepare("5.2.0");
		installer.Activate();

		Assert.Equal("5.2.0", locations.InstalledVersion());

		// A recursive delete of the test folder refuses a junction.
		Directory.Delete(locations.CurrentLink);
	}

	private async Task<UpdateNotice?> CheckAndTakeAsync(string? current)
	{
		using UpdateCheck check = Create(current);
		UpdateNotice? notice = check.TakeNotice();
		await check.LastCheck;

		return notice ?? check.TakeNotice();
	}

	private UpdateCheck Create(string? current, string? installed = null) =>
		new(current, () => installed ?? current, StateFile, _time, _nuget, NullLogger.Instance);

	private static string Registration(params (string Version, bool Listed)[] versions) =>
		$$"""{ "items": [ { "items": [ {{string.Join(',', versions.Select(static entry => $$"""{ "catalogEntry": { "version": "{{entry.Version}}", "listed": {{(entry.Listed ? "true" : "false")}} } }"""))}} ] } ] }""";

	/// <summary>
	/// 	Answers in place of nuget.org.
	/// </summary>
	private sealed class FakeNuGet : HttpMessageHandler
	{
		public string? Answer { get; set; }

		public Dictionary<string, string> Pages { get; } = new(StringComparer.Ordinal);

		public List<string> Requests { get; } = [];

		protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
		{
			string address = request.RequestUri!.AbsoluteUri;

			lock (Requests)
				Requests.Add(address);

			return (Pages.GetValueOrDefault(address) ?? Answer) is { } answer
				? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer) })
				: throw new HttpRequestException("No internet.");
		}
	}
}
