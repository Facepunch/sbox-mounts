namespace Source1.Doi;

public partial class Firearm
{
	bool _chamberingFromEmpty;

	bool Chambers => (Setup.Data as WeaponData)?.Chambers == true;
	bool ChambersFromEmpty => (Setup.Data as WeaponData)?.ChambersFromEmpty == true;

	/// <summary>A closed-bolt gun reloaded with a round still chambered ends up with that one besides a full magazine.</summary>
	protected override int ReloadFillTarget => ClipMaxSize + (Chambers && (Clip1 > 0 || ChambersFromEmpty) ? 1 : 0);

	// A dropped gun keeps its chambered round. A new one has a full magazine, and a chambered round too if every reload leaves one.
	internal override int MostLoaded => PrimaryClipSize + (Chambers && (WasDropped || ChambersFromEmpty) ? 1 : 0);

	/// <summary>Whether the viewmodel's opening of a reload from empty puts a round in by itself.</summary>
	bool LoadsInOpening() => ChambersFromEmpty && (ViewSequence( "ACT_VM_RELOAD_START_EMPTY" ) ?? ViewSequence( "ACT_VM_RELOADEMPTY" )) is { } opening
		&& ModelSequences.Of( ViewModelMesh ).Get( opening )?.Events.Any( x => x.Id == LoadEvent ) == true;
}
