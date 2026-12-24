namespace BlackOps2;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class ZombiesMode
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", KnifeKey, UseKey, CrouchKey, LethalKey];
	internal const string KnifeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu";

	Gun _before, _current;
	bool _crouches, _buys;
	(object Mount, Blade Blade) _readied;

	internal PlayerController Me => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => !x.IsProxy );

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
		if ( Scene.IsEditor || Application.IsDedicatedServer || Me is not { } me || BagOf( me ) is not { } bag ) return;
		if ( !Restricts )
		{
			ReadHalf( me );
			ReadBoards( me );
			ReadLooseKeys( me );
			ReadWork( me );
			ShowShields();
			return;
		}
		Ready( me );
		if ( ReadGhost( me ) ) return;
		bool down = IsDown( me ), helps = ReadHelp( me ) | ReadHalf( me );
		var guns = GunsOf( me ).OrderBy( x => x.Slot ).ToArray();
		var held = bag.ActiveItem as Gun;
		if ( held != _current )
		{
			if ( _current.IsValid() ) _before = _current;
			_current = held;
		}

		Gun next = null;
		for ( int i = 0; i < MostGunsWithPerk; i++ )
			if ( Input.Pressed( Taken[i] ) ) next = guns.FirstOrDefault( x => x.Slot == i );
		if ( Input.Pressed( "invprev" ) ) next = guns.Contains( _before ) ? _before : null;
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		if ( step != 0 && guns.Length > 0 ) next = guns[(Math.Max( 0, Array.IndexOf( guns, held ) ) + step + guns.Length) % guns.Length];
		ReadMine( me, held, down, next.IsValid() || Input.Pressed( KnifeKey ) || Input.Pressed( LethalKey ) || Input.Pressed( TacticalKey ) || Input.Pressed( GearKey ) );
		ReadGear( me, held, down, next.IsValid() || Input.Pressed( LethalKey ) || Input.Pressed( TacticalKey ) || Input.Pressed( MineKey ) );
		ShowShields();
		if ( next.IsValid() && next != held && !down && !HandsView.IsBusy( me ) && held is not { IsKnifing: true } ) bag.Switch( next );

		ReadThrow( me, held, down );
		if ( Input.Pressed( KnifeKey ) && !down && _throwing is null && !_shield.IsValid() && BladeOf( me ) is { } blade ) held?.Swing( blade );
		if ( Input.Pressed( CrouchKey ) ) _crouches = true;
		if ( Input.Pressed( UseKey ) ) _buys = helps || ShopOf( me )?.Offer( me ) is not null;
		if ( Input.Pressed( UseKey ) && _buys && !helps ) ShopOf( me )?.Buy( me );
		if ( !helps ) ReadBoards( me );
		ReadWork( me );
		Silence();
	}

	/// <summary>How far from the middle of something its buyers can stand, and how much they have to look at it.</summary>
	const float BuyReach = 100, BuyHeight = 80, BuyFacing = 0.5f, OnTop = 20;

	/// <summary>What a player could buy where they stand. They don't have to aim at it.</summary>
	IShop ShopOf( PlayerController me )
	{
		if ( IsDown( me ) || IsDrinking( me ) || IsAboard( me ) || IsSitting( me ) ) return null;
		bool ghost = IsGhost( me );
		if ( !ghost && me.Hovered is { IsValid: true } thing && thing.GetComponentInParent<IShop>() is { } aimed ) return aimed;
		var facing = me.EyeTransform.Forward.WithZ( 0 ).Normal;
		IShop best = null;
		float least = BuyReach;
		foreach ( var shop in Scene.GetAllComponents<IShop>() )
		{
			if ( ghost != (shop is ShockBox or NumberTube) ) continue;
			// Without the original's rules people have to aim at the rest
			if ( !Restricts && shop is not (Claymore or BarredWindow or Contraption or LoosePart or WorkBench) ) continue;
			foreach ( var counter in shop.Counters )
			{
				var way = counter - me.WorldPosition;
				float distance = way.WithZ( 0 ).Length;
				if ( distance >= least || MathF.Abs( way.z ) > BuyHeight || distance > OnTop && Vector3.Dot( way.WithZ( 0 ).Normal, facing ) < BuyFacing ) continue;
				(best, least) = (shop, distance);
			}
		}
		return best;
	}

	void Silence()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer ) return;
		if ( !Restricts )
		{
			GiveBack();
			return;
		}
		bool uses = Input.Down( UseKey ) && !_buys;
		foreach ( var key in Taken ) Input.SetAction( key, false );
		if ( uses ) Input.SetAction( "use", true );
	}

	/// <summary>Load the knife ahead of time, so that it's there at once.</summary>
	void Ready( PlayerController me )
	{
		if ( _nextPour )
		{
			_nextPour = PourStep;
			if ( !_filling ) _ = Fill();
		}
		var wanted = ((object)Mount, (Blade)Blades.GetValueOrDefault( IdOf( me ) ));
		if ( wanted == _readied || BladeOf( me ) is not { } blade ) return;
		_readied = wanted;
		_ = Keep( blade );
	}

	const float PourStep = 1;
	RealTimeUntil _nextPour;
	bool _filling;
	readonly Dictionary<GunKind, object> _poured = [];

	/// <summary>Load what the machines here sell and what it takes to help someone, one after the other, so that it's in the hand at once.</summary>
	async Task Fill()
	{
		_filling = true;
		try
		{
			var wanted = Scene.GetAllComponents<Machine>().Where( x => x.Kind is { Perk: not Perk.None } ).Select( x => BottleOf( x.Kind.Perk ) ).Append( Syringe ).Append( ShieldName ).Append( HasAfterlife ? GhostHands : null ).Concat( Throwables.All.Select( Throwables.NameOf ) ).Distinct()
				.Select( x => Mount?.GetBlade( x ) ).Where( x => x is not null ).ToArray();
			foreach ( var what in Throwables.All ) await Ready( what );
			// Those of before the game was mounted again
			foreach ( var old in _poured.Keys.Except( wanted ).ToArray() ) _poured.Remove( old );
			foreach ( var bottle in wanted )
				if ( !_poured.ContainsKey( bottle ) ) _poured[bottle] = await bottle.LoadViewAsync();
		}
		finally
		{
			_filling = false;
		}
	}

	readonly Dictionary<Throwable, (GunKind Kind, Model Model)> _flying = [];

	/// <summary>Have what flies ready as well.</summary>
	async Task Ready( Throwable what )
	{
		if ( Mount?.GetBlade( Throwables.NameOf( what ) ) is not { } kind || _flying.GetValueOrDefault( what ).Kind == kind ) return;
		Grenade.Prepare( kind );
		_flying[what] = (kind, Mount.FindModel( kind.Weapon.ProjectileModel ) is { } path ? await ModelLoader.LoadPreparedAsync( path ) : null);
	}

	/// <summary>Kept, or the engine would throw it away again.</summary>
	object _kept;
	async Task Keep( GunKind blade ) => _kept = await blade.LoadViewAsync();
}
