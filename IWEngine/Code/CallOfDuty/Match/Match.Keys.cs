namespace IWEngine.CallOfDuty;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class Match
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", StrikeKey, UseKey, CrouchKey, GrenadeKey, "run"];
	const string StrikeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu", GrenadeKey = "drop", LeftKey = "SpawnMenu", RightKey = "use", PlaceKey = "walk";

	Held _before, _current, _gunBefore;
	bool _crouches, _sprints;
	int _leans;

	/// <summary>In a match the game's own keys lean, which Sandbox has other uses for. Elsewhere it's one more key and those to the sides.</summary>
	internal static int LeanWanted => HasKeys ? Current._leans : Input.Down( PlaceKey ) ? -MathF.Sign( MathF.Round( Input.AnalogMove.y ) ) : 0;
	/// <summary>Those keys usually walk.</summary>
	internal static bool LeansInPlace => !HasKeys && Input.Down( PlaceKey ) && Input.AnalogMove.y != 0;

	/// <summary>Whether this player holds the key to run as fast as they can.</summary>
	internal static bool WantsSprint => HasKeys ? Current._sprints : Input.Down( "run" );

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
		if ( held is Gun ) _gunBefore = held;
		// The expansion has another use for this key
		_sprints = Expansion.IsOn && Input.Down( "run" );
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		_leans = SoldierSystem.MovesInMatch ? (Input.Down( RightKey ) ? 1 : 0) - (Input.Down( LeftKey ) ? 1 : 0) : 0;
		// In a vehicle everything stays put away
		if ( Vehicle.SeatOf( me ).IsValid() )
		{
			Silence();
			return;
		}

		Held next = null;
		for ( int i = 0; i <= GlassesSlot; i++ ) if ( Input.Pressed( Taken[i] ) ) next = items.FirstOrDefault( x => x.Slot == i );
		if ( Input.Pressed( GrenadeKey ) ) next = items.FirstOrDefault( x => x is Throwable && (held is not Throwable || x.Slot > held.Slot) ) ?? (_gunBefore.IsValid() ? _gunBefore : _before);
		if ( Input.Pressed( "invprev" ) && _before.IsValid() ) next = _before;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		if ( step != 0 && items.Length > 0 ) next = items[(Math.Max( 0, Array.IndexOf( items, held ) ) + step + items.Length) % items.Length];
		bool busy = held is { IsStriking: true } or Throwable { IsBusy: true };
		if ( next.IsValid() && next != held && !busy ) bag.Switch( next );
		if ( (Input.Pressed( StrikeKey ) || Input.Pressed( "run" ) && !Expansion.IsOn) && Phase == MatchPhase.Play ) held?.Strike();
		if ( Input.Pressed( UseKey ) && LootOf( me ) is { } loot ) PickUp( me, loot );
		Silence();
	}

	void Silence()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !HasKeys ) return;
		// Without the original movement, this key is one more for crouching like in Sandbox
		bool uses = Input.Down( UseKey ), ducks = !SoldierSystem.MovesInMatch && Input.Down( CrouchKey ), runs = !SoldierSystem.MovesInMatch && Input.Down( "run" );
		foreach ( var key in Taken ) Input.SetAction( key, false );
		if ( SoldierSystem.MovesInMatch ) foreach ( var key in new[] { LeftKey, RightKey } ) Input.SetAction( key, false );
		if ( uses ) Input.SetAction( "use", true );
		if ( ducks ) Input.SetAction( "duck", true );
		if ( runs ) Input.SetAction( "run", true );
	}
}
