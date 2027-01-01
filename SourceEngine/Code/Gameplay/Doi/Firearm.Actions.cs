namespace Source1.Doi;

public partial class Firearm
{
	const string CycleStart = "ACT_VM_PRIMARYATTACK_START", CycleEnd = "ACT_VM_PRIMARYATTACK_END";
	const string InsertActivity = "ACT_VM_RELOAD_INSERT";

	/// <summary>
	/// Day of Infamy splits a bolt or pump gun's shot from the working of its action, and a reload of single rounds into opening,
	/// one clip per round and closing. It names neither as the shared viewmodel does.
	/// </summary>
	internal override WeaponClips AdjustClips( Model model, WeaponClips clips )
	{
		var sequences = ModelSequences.Of( model );
		if ( sequences.FindActivity( CycleStart ) is { } shot && sequences.FindActivity( CycleEnd ) is { } cycle )
			// Follow-up shots play the same clip: the shared recoil clips were resolved from a shot these models don't name.
			clips = clips with { Fire = shot, Pump = cycle, Recoil = [] };
		if ( sequences.FindActivity( InsertActivity ) is { } insert )
			clips = clips with
			{
				Incremental = true,
				Reload = sequences.FindActivity( "ACT_VM_RELOAD_START" ) ?? clips.Reload,
				EmptyReload = sequences.FindActivity( "ACT_VM_RELOAD_START_EMPTY" ) ?? clips.EmptyReload,
				ReloadInsert = insert,
				ReloadEnd = sequences.FindActivity( "ACT_VM_RELOAD_END" )
			};
		return clips;
	}

	// The shot that empties the gun leaves its action to the reload.
	internal override bool PumpsAfterShot => !UsesPrimaryClip || Clip1 != 0;

	// The bolt and pump animations carry their own sounds.
	internal override string PumpSoundRole => null;

	// Loading from empty opens the action with a clip of its own.
	internal override bool TimesEmptyReloadAsOpening => true;

	float ViewDuration( string activity ) => ViewSequence( activity ) is { } clip ? WeaponClips.Duration( ViewModelMesh, clip ) : 0;

	/// <summary>Seconds into a clip at which its animation says the weapon is ready again, or its whole length.</summary>
	float ReadyAfter( string activity ) => ViewSequence( activity ) is not { } clip ? 0 : WeaponClips.Duration( ViewModelMesh, clip )
		* (ModelSequences.Of( ViewModelMesh ).Get( clip )?.Events.FirstOrDefault( x => x.Name == "AE_WPN_READY" )?.Cycle ?? 1);

	public override void PrimaryAttack()
	{
		base.PrimaryAttack();
		// NPCs keep to the shared rate of fire.
		if ( !HasOwner ) return;
		// An automatic reload waits for the last shot's animation rather than cutting it off.
		if ( UsesPrimaryClip && Clip1 == 0 )
		{
			var length = ViewDuration( LastShotActivity );
			_lastShotEnds = length;
			DelayPrimaryFire( length );
		}
		// A bolt or pump gun fires again once its action has been worked far enough.
		else if ( ViewSequence( CycleEnd ) is not null ) SetNextPrimaryFire( ViewDuration( CycleStart ) + ReadyAfter( CycleEnd ) );
	}

	TimeUntil _lastShotEnds;

	// Held automatic fire resets the cooldown after each shot it makes up, so the last shot's animation is waited for here too.
	protected override bool WantsReload() => (Clip1 != 0 || _lastShotEnds <= 0) && base.WantsReload();

	protected override void OnReloadStarted()
	{
		// Loading single rounds, the first goes in once the action is open, which takes longer from empty. The time
		// per round is the insert's, whatever the shared code would time an empty magazine reload at.
		if ( ViewDuration( InsertActivity ) is > 0 and var insert )
		{
			Setup.MagazineReloadTimes = null;
			ReloadTime = insert;
			var empty = Clip1 == 0 ? ViewDuration( "ACT_VM_RELOAD_START_EMPTY" ) is > 0 and var bolt ? bolt : ViewDuration( "ACT_VM_RELOADEMPTY" ) : 0;
			ReloadStartTime = empty > 0 ? empty : ViewDuration( "ACT_VM_RELOAD_START" ) is > 0 and var open ? open : ViewDuration( "ACT_VM_RELOAD" );
			_chamberingFromEmpty = Clip1 == 0 && LoadsInOpening();
		}
		base.OnReloadStarted();
	}
}
