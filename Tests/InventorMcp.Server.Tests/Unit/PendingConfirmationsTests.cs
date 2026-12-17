using System.Text.Json;

using InventorMcp.Server.Services;

using Microsoft.Extensions.Time.Testing;

namespace InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The pending write calls of the confirmation panel, which two server processes share through files.
/// </summary>
[Trait("Level", "Unit")]
public sealed class PendingConfirmationsTests : IDisposable
{
	private readonly string _folder = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", Guid.NewGuid().ToString("N"));

	private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

	private static readonly Dictionary<string, JsonElement> _arguments = new(StringComparer.Ordinal)
	{
		["under"] = JsonSerializer.SerializeToElement(@"C:\Work"),
		["allowUnsavedChanges"] = JsonSerializer.SerializeToElement(true)
	};

	public void Dispose()
	{
		if (Directory.Exists(_folder))
			Directory.Delete(_folder, recursive: true);
	}

	[Fact]
	public void TokenGivesTheCallOneTime()
	{
		PendingConfirmations confirmations = new(_folder, _time);

		string token = confirmations.Add("inventor_close_documents", _arguments, releaseYear: 2027, processId: 4242);

		PendingCall call = Assert.IsType<PendingCall>(confirmations.Take(token));

		Assert.Equal("inventor_close_documents", call.Tool);
		Assert.Equal(@"C:\Work", call.Arguments["under"].GetString());
		Assert.True(call.Arguments["allowUnsavedChanges"].GetBoolean());
		Assert.Equal(2027, call.ReleaseYear);
		Assert.Equal(4242, call.ProcessId);
		Assert.Null(confirmations.Take(token));
	}

	[Fact]
	public void AnotherProcessSeesTheToken()
	{
		// Claude Desktop sends the write call to one server process and the answer of the panel to another.
		string token = new PendingConfirmations(_folder, _time).Add("inventor_stop", null, releaseYear: null, processId: null);

		PendingCall call = Assert.IsType<PendingCall>(new PendingConfirmations(_folder, _time).Take(token));

		Assert.Equal("inventor_stop", call.Tool);
		Assert.Empty(call.Arguments);
		Assert.Null(call.ReleaseYear);
	}

	[Fact]
	public void ExpiredTokenIsRefused()
	{
		PendingConfirmations confirmations = new(_folder, _time);

		string token = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);
		_time.Advance(PendingConfirmations.Lifetime + TimeSpan.FromSeconds(1));

		Assert.Null(confirmations.Take(token));
		Assert.Empty(Directory.EnumerateFiles(_folder));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("not-a-token")]
	[InlineData(@"..\..\ToolSettings")]
	[InlineData("00000000-0000-0000-0000-000000000000")]
	public void TokenThatIsNotAPendingCallIsRefused(string? token)
	{
		PendingConfirmations confirmations = new(_folder, _time);
		_ = confirmations.Add("inventor_stop", null, releaseYear: null, processId: null);

		Assert.Null(confirmations.Take(token));
		_ = Assert.Single(Directory.EnumerateFiles(_folder));
	}
}
