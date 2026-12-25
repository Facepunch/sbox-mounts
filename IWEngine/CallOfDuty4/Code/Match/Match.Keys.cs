namespace ModernWarfare;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class Match
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", StrikeKey, UseKey, CrouchKey, GrenadeKey];
	const string StrikeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu", GrenadeKey = "drop";

	/// <summary>The game's own keys for grenades. Holding them holds on to the grenade.</summary>
	const string FragKey = "G", SpecialKey = "T";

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
		if ( held != _current ) (_before, _current) = (_current, held);
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		bool busy = held is { IsKnifing: true } or Throwable { IsBusy: true };

		Held next = null;
		for ( int i = 0; i < 4; i++ ) if ( Input.Pressed( Taken[i] ) ) next = items.FirstOrDefault( x => x.Slot == i );
		foreach ( var (key, frag) in new[] { (FragKey, true), (SpecialKey, false) } )
		{
			if ( !Input.Keyboard.Pressed( key ) || held is Throwable || busy || items.OfType<Throwable>().FirstOrDefault( x => (x.GunName == GunKind.Frag) == frag ) is not { } thrown ) continue;
			thrown.ThrowQuickly( held, key );
			next = thrown;
		}
		if ( Input.Pressed( "invprev" ) && _before.IsValid() ) next = _before;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		if ( step != 0 && items.Length > 0 ) next = items[(Math.Max( 0, Array.IndexOf( items, held ) ) + step + items.Length) % items.Length];
		if ( next.IsValid() && next != held && !busy ) bag.Switch( next );
		if ( Input.Pressed( StrikeKey ) && Phase == MatchPhase.Play ) held?.Swing();
		if ( Input.Pressed( UseKey ) && LootOf( me ) is { } loot ) PickUp( me, loot );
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
