using InventorMcp.AddIn.Operations;

namespace InventorMcp.Server.Tests.Unit;

/// <summary>
/// 	The rule of the guard for unsaved changes: only changes that all came from bridge calls need no consent.
/// </summary>
[Trait("Level", "Unit")]
public sealed class UnsavedChangeLedgerTests
{
	private const string Part = @"C:\Work\Part1.ipt";

	[Fact]
	public void DocumentWithNoUnsavedChangesNeedsNoConsent() =>
		Assert.False(new UnsavedChangeLedger().NeedsConsent(Part, dirty: false));

	[Fact]
	public void UnsavedChangesWithNoRecordNeedConsent() =>
		Assert.True(new UnsavedChangeLedger().NeedsConsent(Part, dirty: true));

	[Fact]
	public void ChangesOfBridgeCallsNeedNoConsent()
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(Part, inBridgeCall: true);
		ledger.Changed(Part, inBridgeCall: true);

		Assert.False(ledger.NeedsConsent(Part, dirty: true));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ChangeOfAPersonNeedsConsentBeforeOrAfterABridgeCall(bool personFirst)
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(Part, inBridgeCall: personFirst is false);
		ledger.Changed(Part, inBridgeCall: personFirst);

		Assert.True(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void SaveForgetsTheChanges()
	{
		UnsavedChangeLedger ledger = new();
		ledger.Changed(Part, inBridgeCall: false);

		ledger.Forget(Part);
		Assert.False(ledger.NeedsConsent(Part, dirty: false));

		ledger.Changed(Part, inBridgeCall: true);
		Assert.False(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void KeyIsTheFileAndIgnoresCase()
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(UnsavedChangeLedger.KeyOf(Part, "Part1.ipt"), inBridgeCall: true);

		Assert.False(ledger.NeedsConsent(UnsavedChangeLedger.KeyOf(Part.ToUpperInvariant(), "Part1.ipt"), dirty: true));
	}

	[Fact]
	public void DocumentThatWasNeverSavedUsesItsDisplayName()
	{
		Assert.Equal("unsaved:Part2", UnsavedChangeLedger.KeyOf(null, "Part2"));
		Assert.Equal("unsaved:Part2", UnsavedChangeLedger.KeyOf("", "Part2"));
	}
}
