using TylerWarner.InventorMcp.AddIn.Operations;

namespace TylerWarner.InventorMcp.Server.Tests.Unit;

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

		ledger.Changed(Part, inBridgeCall: true, wasDirty: false);
		ledger.Changed(Part, inBridgeCall: true, wasDirty: true);

		Assert.False(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void BridgeChangeToADirtyDocumentWithNoRecordStillNeedsConsent()
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(Part, inBridgeCall: true, wasDirty: true);
		ledger.Changed(Part, inBridgeCall: true, wasDirty: true);

		Assert.True(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void CanceledSaveKeepsTheRecord()
	{
		UnsavedChangeLedger ledger = new();
		ledger.Changed(Part, inBridgeCall: false, wasDirty: false);

		// A save that does not complete never calls Forget, and the document stays dirty.
		Assert.True(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void ForgetAfterACompletedSaveStartsANewRecord()
	{
		UnsavedChangeLedger ledger = new();
		ledger.Changed(Part, inBridgeCall: false, wasDirty: false);

		ledger.Forget(Part);

		ledger.Changed(Part, inBridgeCall: true, wasDirty: false);
		Assert.False(ledger.NeedsConsent(Part, dirty: true));
	}

	[Theory]
	[InlineData(true)]
	[InlineData(false)]
	public void ChangeOfAPersonNeedsConsentBeforeOrAfterABridgeCall(bool personFirst)
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(Part, inBridgeCall: personFirst is false, wasDirty: false);
		ledger.Changed(Part, inBridgeCall: personFirst, wasDirty: true);

		Assert.True(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void SaveForgetsTheChanges()
	{
		UnsavedChangeLedger ledger = new();
		ledger.Changed(Part, inBridgeCall: false, wasDirty: false);

		ledger.Forget(Part);
		Assert.False(ledger.NeedsConsent(Part, dirty: false));

		ledger.Changed(Part, inBridgeCall: true, wasDirty: false);
		Assert.False(ledger.NeedsConsent(Part, dirty: true));
	}

	[Fact]
	public void KeyIsTheFileAndIgnoresCase()
	{
		UnsavedChangeLedger ledger = new();

		ledger.Changed(UnsavedChangeLedger.KeyOf(Part, "Part1.ipt"), inBridgeCall: true, wasDirty: false);

		Assert.False(ledger.NeedsConsent(UnsavedChangeLedger.KeyOf(Part.ToUpperInvariant(), "Part1.ipt"), dirty: true));
	}

	[Fact]
	public void DocumentThatWasNeverSavedUsesItsDisplayName()
	{
		Assert.Equal("unsaved:Part2", UnsavedChangeLedger.KeyOf(null, "Part2"));
		Assert.Equal("unsaved:Part2", UnsavedChangeLedger.KeyOf("", "Part2"));
	}
}
