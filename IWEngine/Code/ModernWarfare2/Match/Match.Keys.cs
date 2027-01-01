namespace IWEngine.ModernWarfare2;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class Match
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", StrikeKey, UseKey, CrouchKey, GrenadeKey, SupportKey];
	const string StrikeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu", GrenadeKey = "drop";

	/// <summary>The game's own keys for grenades. Holding them holds on to the grenade.</summary>
	const string FragKey = "G", SpecialKey = "T";

	[ConVar( "mw2.my_grenade_switch", ConVarFlags.Saved, Help = "Grenades can be held like a gun, by their numbers and the mouse wheel. Without this, only their own keys throw them." )]
	public static bool HoldsGrenades { get; set; }

	/// <summary>Whether something can be in the hands without being used right away.</summary>
	static bool CanHold( Held what ) => what is not Throwable thrown || thrown.IsMarker || !thrown.IsDevice && (HoldsGrenades || thrown.IsCharge);

	const string PistolKey = "Slot2";
	const float DoubleTap = 0.3f;
	RealTimeSince _sinceUse = 10;

	[Rpc.Host]
	static void AskDetonate()
	{
		if ( Current is not { } match ) return;
		foreach ( var charge in Charge.Of( match.Scene, Rpc.Caller?.Id ?? MyId, GunKind.C4 ).ToArray() ) charge.Trigger( 0.1f );
	}

	Held _before, _current;
	bool _crouches;

	/// <summary>Whether the crouch key was pressed since the last time someone asked.</summary>
	internal bool TakeCrouch()
	{
		bool crouches = _crouches;
		_crouches = false;
		return crouches;
	}

	/// <summary>Goes before everything else that looks at the keys.</summary>
	void ReadKeys()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !HasKeys || Me is not { } me || BagOf( me ) is not { } bag ) return;
		var items = bag.Items.OfType<Held>().OrderBy( x => x.Slot ).ToArray();
		var held = bag.ActiveItem as Held;
		if ( _remote is not null )
		{
			Silence();
			return;
		}
		ReadSupport( me );
		if ( IsDown( me ) )
		{
			GiveUpWhenHeld();
			if ( Input.Pressed( StrikeKey ) && Phase == MatchPhase.Play ) held?.Swing();
			Silence();
			return;
		}
		// What was only thrown doesn't count
		if ( held.IsValid() && held != _current && CanHold( held ) && held is not Throwable { IsMarker: true } ) (_before, _current) = (_current.IsValid() ? _current : _before, held);
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		var ready = held as Throwable;
		bool busy = held is { IsKnifing: true } || ready is { IsBusy: true, CanCancel: false };

		Held next = null;
		for ( int i = 0; i < 3; i++ ) if ( Input.Pressed( Taken[i] ) ) next = items.FirstOrDefault( x => x.Slot == i && CanHold( x ) );
		foreach ( var (key, slot) in new[] { (FragKey, GrenadeSlot), (SpecialKey, SpecialSlot) } )
		{
			if ( !Input.Keyboard.Pressed( key ) || held is Throwable { IsCharge: false } || busy ) continue;
			if ( slot == GrenadeSlot && Has( MyId, Perks.BlastShield ) ) ToggleShield();
			if ( items.OfType<Throwable>().FirstOrDefault( x => x.Slot == slot && !x.IsDevice && !x.IsMarker ) is not { } thrown || thrown.Left <= 0 && thrown.GunName != GunKind.C4 ) continue;
			// Blocks of C4 that are out already only need the button
			if ( thrown.Left > 0 ) thrown.ThrowQuickly( held, key );
			next = thrown;
		}
		// Twice on the key to use sets off C4 without taking it out
		if ( Input.Pressed( UseKey ) )
		{
			if ( _sinceUse < DoubleTap && Charge.Of( Scene, MyId, GunKind.C4 ).Any() ) AskDetonate();
			_sinceUse = 0;
		}
		if ( Input.Pressed( PistolKey ) && Has( MyId, Perks.OneManArmy ) && CanSwap && _sinceSwap > SwapTimeOf( this, MyId ) )
		{
			_wantsSwap = true;
			Go( Page.Choose, 0, OpenClass );
		}
		if ( Input.Pressed( "invprev" ) && _before.IsValid() ) next = _before;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		// Without that, the wheel only goes between the two guns
		var wheel = HoldsGrenades ? items : items.Where( x => x.Slot is MainSlot or PistolSlot ).ToArray();
		if ( step != 0 && wheel.Length > 0 ) next = ready is { CanCancel: true, Back: { IsValid: true } back } ? back : Array.IndexOf( wheel, held ) is >= 0 and var at ? wheel[(at + step + wheel.Length) % wheel.Length] : wheel[0];
		if ( next.IsValid() && next != held && !busy ) bag.Switch( next );
		if ( Input.Pressed( StrikeKey ) && Phase == MatchPhase.Play ) held?.Swing();
		if ( !ReadGoal( me ) && !ReadSupply( me ) && Input.Pressed( UseKey ) && LootOf( me ) is { } loot ) PickUp( me, loot );
		Silence();
	}

	void Silence()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !HasKeys ) return;
		// Without the original movement, this key is one more for crouching like in Sandbox
		bool uses = Input.Down( UseKey ), ducks = !SoldierSystem.MovesInMatch && Input.Down( CrouchKey );
		foreach ( var key in Taken ) Input.SetAction( key, false );
		if ( uses ) Input.SetAction( "use", true );
		if ( ducks ) Input.SetAction( "duck", true );
	}
}
