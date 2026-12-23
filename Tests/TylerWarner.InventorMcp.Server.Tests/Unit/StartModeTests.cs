using TylerWarner.InventorMcp.Server.McpTools;
using TylerWarner.InventorMcp.Server.Services;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The setting <c>startMode</c>: its layers, the file that is read again before each start, and "Remember my choice".
/// </summary>
[Trait("Level", "Unit")]
public sealed class StartModeTests : IDisposable
{
	private readonly string _file = Path.Combine(Path.GetTempPath(), "InventorMcp.Tests", $"{Guid.NewGuid():N}.ToolSettings.json");

	public void Dispose()
	{
		// File.Delete throws when the folder does not exist, which is so on a clean PC until another test makes it.
		if (File.Exists(_file))
			File.Delete(_file);
	}

	private static SafetySettings Create(string? local = null, string? variable = null) =>
		SafetySettings.Create(
			EmbeddedDefault(),
			local,
			null,
			name => name == SafetySettings.StartModeVariable ? variable : null,
			SafetyPolicy.None);

	private static string EmbeddedDefault() =>
		new StreamReader(typeof(SafetySettings).Assembly.GetManifestResourceStream("TylerWarner.InventorMcp.Server.ToolSettings.json")!).ReadToEnd();

	[Fact]
	public void TheDefaultAsks()
	{
		SafetySettings settings = Create();

		Assert.Equal(StartMode.Ask, settings.StartMode);
		Assert.Equal(StartMode.Ask, settings.DefaultStartMode);
		Assert.Null(settings.VariableStartMode);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void TheUserFileSetsTheMode()
	{
		SafetySettings settings = Create(local: """{ "startMode": "Hidden" }""");

		Assert.Equal(StartMode.Hidden, settings.StartMode);
		Assert.Equal(StartMode.Ask, settings.DefaultStartMode);
		Assert.Empty(settings.Problems);
	}

	[Fact]
	public void TheVariableWinsOverTheFile()
	{
		SafetySettings settings = Create(local: """{ "startMode": "hidden" }""", variable: " visible ");

		Assert.Equal(StartMode.Visible, settings.StartMode);
		Assert.Equal(StartMode.Visible, settings.VariableStartMode);
	}

	[Theory]
	[InlineData("""{ "startMode": "fast" }""", null)]
	[InlineData("""{ "startMode": true }""", null)]
	[InlineData(null, "fast")]
	public void AWrongValueIsAProblemAndKeepsTheLayerBelow(string? local, string? variable)
	{
		SafetySettings settings = Create(local, variable);

		Assert.Equal(StartMode.Ask, settings.StartMode);
		Assert.Null(settings.VariableStartMode);
		Assert.Contains(settings.Problems, static problem => problem.Contains("\"visible\", \"hidden\" and \"ask\"", StringComparison.Ordinal));
	}

	[Fact]
	public void TheFileIsReadAgainBeforeEachStart()
	{
		SafetySettings settings = Create();
		_ = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);

		Assert.Equal(new StartModeSetting(StartMode.Ask, "the default"), StartMode.Current(settings, _file));

		File.WriteAllText(_file, """{ "startMode": "hidden" }""");
		Assert.Equal(StartMode.Hidden, StartMode.Current(settings, _file).Mode);

		File.WriteAllText(_file, """{ "tools": "all" }""");
		Assert.Equal(new StartModeSetting(StartMode.Ask, "the default"), StartMode.Current(settings, _file));

		// A file that is not correct now keeps the mode from start.
		File.WriteAllText(_file, """{ "startMode": """);
		Assert.Equal(new StartModeSetting(StartMode.Ask, "the settings at start"), StartMode.Current(settings, _file));
	}

	[Fact]
	public void TheVariableWinsOverAFileThatChanges()
	{
		SafetySettings settings = Create(variable: "visible");
		_ = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
		File.WriteAllText(_file, """{ "startMode": "hidden" }""");

		StartModeSetting current = StartMode.Current(settings, _file);

		Assert.Equal(StartMode.Visible, current.Mode);
		Assert.Contains(SafetySettings.StartModeVariable, current.Source, StringComparison.Ordinal);
	}

	[Fact]
	public void RememberWritesTheKeyAndKeepsTheFile()
	{
		SafetySettings settings = Create();
		_ = Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
		File.WriteAllText(_file, "// Mine.\n{\n\t\"confirmWriteTools\": true\n}\n");
		AlwaysAllowList list = new(_file, settings);

		Assert.Null(list.SaveStartMode(StartMode.Hidden));

		string text = File.ReadAllText(_file);
		Assert.Contains("// Mine.", text, StringComparison.Ordinal);
		Assert.Contains("\"confirmWriteTools\": true", text, StringComparison.Ordinal);
		Assert.Equal(StartMode.Hidden, StartMode.Current(settings, _file).Mode);

		Assert.Null(list.SaveStartMode(StartMode.Visible));
		Assert.Equal(StartMode.Visible, StartMode.Current(settings, _file).Mode);
	}

	[Fact]
	public void RememberMakesTheFile()
	{
		AlwaysAllowList list = new(_file, Create());

		Assert.Null(list.SaveStartMode(StartMode.Hidden));
		Assert.Equal(StartMode.Hidden, StartMode.Current(Create(), _file).Mode);
	}

	[Fact]
	public void AskIsNotAChoiceToRemember()
	{
		AlwaysAllowList list = new(_file, Create());

		Assert.NotNull(list.SaveStartMode(StartMode.Ask));
		Assert.False(File.Exists(_file));
	}

	[Theory]
	[InlineData(null, false, false)]
	[InlineData(0, true, false)]
	[InlineData(1, true, true)]
	public void StartedMessageNamesAnotherInventorOnlyWhenOneRan(int? ranBefore, bool namesProcess, bool namesOther)
	{
		string message = InventorTool.StartedMessage(4242, ranBefore);

		Assert.StartsWith("Inventor started", message, StringComparison.Ordinal);
		Assert.Equal(namesProcess, message.Contains("4242", StringComparison.Ordinal));
		Assert.Equal(namesOther, message.Contains("already ran", StringComparison.Ordinal));
	}
}
