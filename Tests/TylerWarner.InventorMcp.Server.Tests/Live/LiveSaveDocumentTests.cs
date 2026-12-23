using System.Text.Json;

using TylerWarner.InventorMcp.Contracts.Models;
using TylerWarner.InventorMcp.Server.Bridge;
using TylerWarner.InventorMcp.Server.Services;
using TylerWarner.InventorMcp.Server.Tests.Desktop;

namespace TylerWarner.InventorMcp.Server.Tests.Live;

/// <summary>
/// 	The snippet helper <c>SaveDocument</c>, in a live Inventor.
/// </summary>
/// <remarks>
/// 	Needs Inventor with the add-in loaded. Each test saves its own files in a new folder under the temporary folder,
/// 	closes them, and deletes the folder.
/// </remarks>
[Trait("Level", "Live")]
[Collection(DesktopCollection.Name)]
public sealed class LiveSaveDocumentTests
{
	/// <summary>
	/// 	Declares <c>path</c>, <c>NewPart</c>, <c>Change</c> and <c>Refusal</c> for the snippets of these tests.
	/// </summary>
	private const string Helpers = """
		string path(string name) => System.IO.Path.Combine(folder, name);
		PartDocument NewPart()
		{
			PartDocument part = (PartDocument)Application.Documents.Add(DocumentTypeEnum.kPartDocumentObject, Application.FileManager.GetTemplateFile(DocumentTypeEnum.kPartDocumentObject), true);
			part.ComponentDefinition.Parameters.UserParameters.AddByExpression("Width", "10 mm", "mm");
			return part;
		}
		void Change(PartDocument part, string width) => part.ComponentDefinition.Parameters.UserParameters["Width"].Expression = width;
		string Refusal(Action save)
		{
			try { save(); return "saved"; }
			catch (InvalidOperationException exception) { return exception.Message; }
		}

		""";

	private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

	[Fact]
	public async Task APartWithNoPathIsRefusedAndAfterSaveAsAChangeIsSaved()
	{
		LiveInventor.Require();

		await RunAsync("""
			PartDocument part = NewPart();
			string refusal = Refusal(() => SaveDocument(part));
			part.SaveAs(path("New_Part.ipt"), false);
			Change(part, "20 mm");
			SaveDocument(part);
			bool dirty = part.Dirty;
			part.Close(true);
			PartDocument again = (PartDocument)Application.Documents.Open(path("New_Part.ipt"), true);
			return new { refusal, dirty, width = again.ComponentDefinition.Parameters.UserParameters["Width"].Expression };
			""",
			static result =>
			{
				Assert.Contains("was never saved", result.GetProperty("refusal").GetString(), StringComparison.Ordinal);
				Assert.False(result.GetProperty("dirty").GetBoolean());
				Assert.Equal("20 mm", result.GetProperty("width").GetString());
			});
	}

	/// <summary>
	/// 	The part has two model states, so the assembly references a member that never says that it has changes.
	/// </summary>
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task AnAssemblyWithAChangedPartIsRefusedAndSavesBothFilesWhenAsked(bool modelStates)
	{
		LiveInventor.Require();

		await RunAsync($$"""
			PartDocument part = NewPart();
			if ({{(modelStates ? "true" : "false")}})
				part.ComponentDefinition.ModelStates.Add("State2");
			part.SaveAs(path("Child.ipt"), false);
			part.Close(true);
			AssemblyDocument assembly = (AssemblyDocument)Application.Documents.Add(DocumentTypeEnum.kAssemblyDocumentObject, Application.FileManager.GetTemplateFile(DocumentTypeEnum.kAssemblyDocumentObject), true);
			assembly.ComponentDefinition.Occurrences.Add(path("Child.ipt"), Application.TransientGeometry.CreateMatrix());
			if ({{(modelStates ? "true" : "false")}})
				assembly.ComponentDefinition.Occurrences.Add(path("Child.ipt"), Application.TransientGeometry.CreateMatrix()).ActiveModelState = "State2";
			assembly.SaveAs(path("Parent.iam"), false);
			Change((PartDocument)FindOpenDocument(Application.Documents.Cast<Document>().Any(document => document.FullDocumentName.EndsWith("<State2>")) ? path("Child.ipt") + "<State2>" : path("Child.ipt")), "30 mm");
			assembly.ComponentDefinition.Parameters.UserParameters.AddByExpression("Height", "10 mm", "mm");
			DateTime parentBefore = System.IO.File.GetLastWriteTimeUtc(path("Parent.iam"));
			DateTime childBefore = System.IO.File.GetLastWriteTimeUtc(path("Child.ipt"));
			string refusal = Refusal(() => SaveDocument(assembly));
			bool wroteOnRefusal = parentBefore != System.IO.File.GetLastWriteTimeUtc(path("Parent.iam")) || childBefore != System.IO.File.GetLastWriteTimeUtc(path("Child.ipt"));
			SaveDocument(assembly, includeReferenced: true);
			return new
			{
				refusal,
				wroteOnRefusal,
				parentWritten = parentBefore != System.IO.File.GetLastWriteTimeUtc(path("Parent.iam")),
				childWritten = childBefore != System.IO.File.GetLastWriteTimeUtc(path("Child.ipt")),
				stillDirty = Application.Documents.Cast<Document>().Where(document => document.FullFileName.StartsWith(folder) && document.Dirty).Select(document => document.FullDocumentName).ToList()
			};
			""",
			static result =>
			{
				Assert.Contains("Child.ipt", result.GetProperty("refusal").GetString(), StringComparison.Ordinal);
				Assert.Contains("includeReferenced", result.GetProperty("refusal").GetString(), StringComparison.Ordinal);
				Assert.False(result.GetProperty("wroteOnRefusal").GetBoolean());
				Assert.True(result.GetProperty("parentWritten").GetBoolean());
				Assert.True(result.GetProperty("childWritten").GetBoolean());
				Assert.Equal(0, result.GetProperty("stillDirty").GetArrayLength());
			});
	}

	/// <summary>
	/// 	<c>Save2</c> on a member of a model state part fails with E_FAIL, so the helper saves its factory.
	/// </summary>
	[Fact]
	public async Task AMemberOfAModelStatePartSavesItsFactory()
	{
		LiveInventor.Require();

		await RunAsync("""
			PartDocument part = NewPart();
			part.ComponentDefinition.ModelStates.Add("State2");
			part.SaveAs(path("States.ipt"), false);
			part.Close(true);
			AssemblyDocument assembly = (AssemblyDocument)Application.Documents.Add(DocumentTypeEnum.kAssemblyDocumentObject, Application.FileManager.GetTemplateFile(DocumentTypeEnum.kAssemblyDocumentObject), true);
			assembly.ComponentDefinition.Occurrences.Add(path("States.ipt"), Application.TransientGeometry.CreateMatrix()).ActiveModelState = "State2";
			assembly.SaveAs(path("Holder.iam"), false);
			List<PartDocument> open = Application.Documents.Cast<Document>().OfType<PartDocument>().Where(document => document.FullFileName == path("States.ipt")).ToList();
			PartDocument member = open.First(document => document.ComponentDefinition.IsModelStateMember);
			PartDocument factory = open.First(document => document.ComponentDefinition.IsModelStateFactory);
			Change(factory, "40 mm");
			SaveDocument(member);
			return new { factoryDirty = factory.Dirty };
			""",
			static result => Assert.False(result.GetProperty("factoryDirty").GetBoolean()));
	}

	[Fact]
	public async Task AReadOnlyFileIsRefused()
	{
		LiveInventor.Require();

		await RunAsync("""
			PartDocument part = NewPart();
			part.SaveAs(path("Locked.ipt"), false);
			Change(part, "20 mm");
			System.IO.File.SetAttributes(path("Locked.ipt"), System.IO.FileAttributes.ReadOnly);
			string refusal = Refusal(() => SaveDocument(part));
			System.IO.File.SetAttributes(path("Locked.ipt"), System.IO.FileAttributes.Normal);
			return new { refusal, part.Dirty };
			""",
			static result =>
			{
				Assert.Contains("cannot be written", result.GetProperty("refusal").GetString(), StringComparison.Ordinal);
				Assert.True(result.GetProperty("Dirty").GetBoolean());
			});
	}

	[Fact]
	public async Task AFileOfAnOlderReleaseIsSavedOnlyWithAllowReleaseChange()
	{
		LiveInventor.Require();

		string copy = LiveInventor.CopyOldReleasePart();
		File.SetAttributes(copy, FileAttributes.Normal);

		await RunAsync($$"""
			string old = {{JsonSerializer.Serialize(copy)}};
			PartDocument part = (PartDocument)Application.Documents.Open(old, true);
			part.ComponentDefinition.Parameters.UserParameters.AddByExpression("McpSaveTest", "1 in", "in");
			DateTime before = System.IO.File.GetLastWriteTimeUtc(old);
			string refusal = Refusal(() => SaveDocument(part));
			bool wroteOnRefusal = before != System.IO.File.GetLastWriteTimeUtc(old);
			SaveDocument(part, allowReleaseChange: true);
			SoftwareVersion saved = Application.FileManager.SoftwareVersionSaved(old);
			bool current = saved.Major == Application.SoftwareVersion.Major && saved.Minor == Application.SoftwareVersion.Minor;
			return new { refusal, wroteOnRefusal, current };
			""",
			static result =>
			{
				Assert.Contains("allowReleaseChange", result.GetProperty("refusal").GetString(), StringComparison.Ordinal);
				Assert.False(result.GetProperty("wroteOnRefusal").GetBoolean());
				Assert.True(result.GetProperty("current").GetBoolean());
			},
			Path.GetDirectoryName(copy));
	}

	private static async Task RunAsync(string snippet, Action<JsonElement> check, string? existingFolder = null)
	{
		await using BridgeClient client = LiveInventor.CreateClient();
		string folder = existingFolder ?? Path.Combine(Path.GetTempPath(), LiveInventor.UniqueName("McpSave"));
		_ = Directory.CreateDirectory(folder);

		try
		{
			ExecutionResult result = await LiveInventor.EvalAsync(
				client,
				ScriptPrelude.Apply($"string folder = {JsonSerializer.Serialize(folder)};\n{Helpers}{snippet}"),
				Cancellation);

			Assert.True(result.Succeeded, LiveInventor.Describe(result));
			check(JsonDocument.Parse(result.ReturnValue!).RootElement);
		}
		finally
		{
			// The assemblies first: a part that an open assembly references does not close.
			_ = await LiveInventor.EvalAsync(client, $$"""
				foreach (Document document in Application.Documents.VisibleDocuments.OfType<Document>().OrderByDescending(document => document.DocumentType == DocumentTypeEnum.kAssemblyDocumentObject).ToList())
				{
					if (string.IsNullOrEmpty(document.FullFileName) is false && document.FullFileName.StartsWith({{JsonSerializer.Serialize(folder)}}, StringComparison.OrdinalIgnoreCase))
						document.Close(true);
				}
				return "closed";
				""", Cancellation);

			Directory.Delete(folder, recursive: true);
		}
	}
}
