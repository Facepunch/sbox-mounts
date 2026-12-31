namespace IWEngine.CallOfDuty4;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class Match
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", StrikeKey, UseKey, CrouchKey, GrenadeKey, SupportKey];
	const string StrikeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu", GrenadeKey = "drop";

	/// <summary>The game's own keys for grenades. Holding them holds on to the grenade.</summary>
	const string FragKey = "G", SpecialKey = "T";

	[ConVar( "cod4.my_grenade_switch", ConVarFlags.Saved, Help = "Grenades can be held like a gun, by their numbers and the mouse wheel. Without this, only their own keys throw them." )]
	public static bool HoldsGrenades { get; set; }

	/// <summary>Whether something can be in the hands without being used right away.</summary>
	static bool CanHold( Held what ) => HoldsGrenades || what is not Throwable { IsCharge: false };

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
		ReadSupport( me );
		if ( IsDown( me ) )
		{
			GiveUpWhenHeld();
			if ( Input.Pressed( StrikeKey ) && Phase == MatchPhase.Play ) held?.Swing();
			Silence();
			return;
		}
		// What was only thrown doesn't count
		if ( held.IsValid() && held != _current && CanHold( held ) ) (_before, _current) = (_current.IsValid() ? _current : _before, held);
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		var ready = held as Throwable;
		bool busy = held is { IsKnifing: true } || ready is { IsBusy: true, CanCancel: false };

		Held next = null;
		for ( int i = 0; i <= ItemSlot; i++ ) if ( Input.Pressed( Taken[i] ) ) next = items.FirstOrDefault( x => x.Slot == i && CanHold( x ) );
		foreach ( var (key, frag) in new[] { (FragKey, true), (SpecialKey, false) } )
		{
			if ( !Input.Keyboard.Pressed( key ) || held is Throwable { IsCharge: false } || busy || items.OfType<Throwable>().FirstOrDefault( x => !x.IsCharge && (x.GunName == GunKind.Frag) == frag ) is not { } thrown ) continue;
			thrown.ThrowQuickly( held, key );
			next = thrown;
		}
		if ( Input.Pressed( "invprev" ) && _before.IsValid() ) next = _before;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		// Without that, the wheel only goes between the two guns
		var wheel = HoldsGrenades ? items : items.Where( x => x.Slot is MainSlot or PistolSlot ).ToArray();
		if ( step != 0 && wheel.Length > 0 ) next = ready is { CanCancel: true, Back: { IsValid: true } back } ? back : Array.IndexOf( wheel, held ) is >= 0 and var at ? wheel[(at + step + wheel.Length) % wheel.Length] : wheel[0];
		if ( next.IsValid() && next != held && !busy ) bag.Switch( next );
		if ( Input.Pressed( StrikeKey ) && Phase == MatchPhase.Play ) held?.Swing();
		if ( !ReadGoal( me ) && Input.Pressed( UseKey ) && LootOf( me ) is { } loot ) PickUp( me, loot );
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
