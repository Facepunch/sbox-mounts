namespace IWEngine.WorldAtWar;

// The keys of the original game, on the computer of whoever presses them
public sealed partial class ZombiesMode
{
	/// <summary>Keys that Sandbox has other plans for.</summary>
	static string[] Taken => ["Slot1", "Slot2", "Slot3", "Slot4", "Slot5", "Slot6", "Slot7", "Slot8", "Slot9", "SlotNext", "SlotPrev", "invprev", KnifeKey, UseKey, CrouchKey, LethalKey];
	internal const string KnifeKey = "noclip", UseKey = "Flashlight", CrouchKey = "InspectMenu", LethalKey = "drop", TacticalKey = "Slot4", MineKey = "Slot5";

	Held _before, _current;
	bool _buys, _crouches;
	string _throwKey;
	RealTimeUntil _nextBoard;

	/// <summary>Whether the key that started a throw is still down.</summary>
	bool _holdsThrow;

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
			// Sandbox's own key does the rest
			if ( Input.Pressed( "use" ) && ShopOf( me ) is { } near and not BarredWindow ) Ask( me, near );
			ReadBoards( me, "use" );
			return;
		}
		bool down = IsDown( me ), helps = ReadHelp( me );
		var guns = GunsOf( me ).OrderBy( x => x.Slot ).ToArray();
		var held = bag.ActiveItem as Held;
		if ( held != _current )
		{
			if ( _current is Gun or Knife ) _before = _current;
			_current = held;
		}

		if ( Input.Pressed( CrouchKey ) && !down ) _crouches = true;
		Gun next = null;
		for ( int i = 0; i < MostGuns; i++ )
			if ( Input.Pressed( Taken[i] ) ) next = guns.FirstOrDefault( x => x.Slot == i );
		if ( Input.Pressed( "invprev" ) ) next = guns.FirstOrDefault( x => x == _before );
		int step = (Input.Pressed( "SlotNext" ) ? 1 : 0) - (Input.Pressed( "SlotPrev" ) ? 1 : 0);
		if ( step != 0 && guns.Length > 0 ) next = guns[(Math.Max( 0, Array.IndexOf( guns, held ) ) + step + guns.Length) % guns.Length];
		_holdsThrow = _throwKey is not null && Input.Down( _throwKey );
		bool handles = IsHandling( me ), busy = handles || held is { IsKnifing: true } or Throwable { IsBusy: true };
		if ( next.IsValid() && next != held && !down && !busy ) bag.Switch( next );

		if ( !down && !busy && held is not Throwable )
		{
			foreach ( var (key, gear) in new[] { (LethalKey, LethalOf( me )), (TacticalKey, Monkeys), (MineKey, Mines) } )
			{
				if ( !Input.Pressed( key ) || FindItem<Throwable>( me, gear ) is not { } thrown || SpareAmmo( me, thrown ) <= 0 ) continue;
				(_throwKey, _holdsThrow) = (key, true);
				thrown.Hurry( () => _holdsThrow, held );
				bag.Switch( thrown );
				break;
			}
			if ( Input.Pressed( KnifeKey ) ) held?.QuickKnife();
		}
		if ( Input.Pressed( UseKey ) )
		{
			var shop = helps || handles ? null : ShopOf( me );
			_buys = helps || shop?.Offer( me ) is not null;
			if ( shop is not null and not BarredWindow ) Ask( me, shop );
		}
		if ( !helps ) ReadBoards( me, UseKey );
		Silence();
	}

	/// <summary>Whichever kind of grenade someone has.</summary>
	static string LethalOf( PlayerController player ) => new[] { "molotov", "fraggrenade", Grenades }.FirstOrDefault( x => SpareAmmo( player, FindItem<Throwable>( player, x ) ) > 0 ) ?? Grenades;

	/// <summary>Boards go up one after another for as long as the key is held.</summary>
	void ReadBoards( PlayerController me, string key )
	{
		if ( !_nextBoard || !Input.Down( key ) || ShopOf( me ) is not BarredWindow window || ((IShop)window).Offer( me ) is null ) return;
		_nextBoard = BoardTimeOf( me );
		Trade( me, window.Plan.Id );
	}

	/// <summary>How far from the middle of something its buyers can stand, and how much they have to look at it.</summary>
	const float BuyReach = 100, BuyHeight = 80, BuyFacing = 0.5f, OnTop = 20;

	/// <summary>What a player could buy where they stand. They don't have to aim at it.</summary>
	IShop ShopOf( PlayerController me )
	{
		if ( IsDown( me ) ) return null;
		var facing = me.EyeTransform.Forward.WithZ( 0 ).Normal;
		// Secrets don't get in the way of anything else
		IShop best = null, hidden = null;
		float least = BuyReach, leastHidden = BuyReach;
		foreach ( var shop in Scene.GetAllComponents<IShop>() )
			foreach ( var counter in shop.Counters )
			{
				var way = counter - me.WorldPosition;
				float distance = way.WithZ( 0 ).Length;
				if ( distance >= (shop.IsHidden ? leastHidden : least) || MathF.Abs( way.z ) > BuyHeight || distance > OnTop && Vector3.Dot( way.WithZ( 0 ).Normal, facing ) < BuyFacing || shop.Offer( me ) is null ) continue;
				if ( shop.IsHidden ) (hidden, leastHidden) = (shop, distance);
				else (best, least) = (shop, distance);
			}
		return best ?? hidden;
	}

	void Silence()
	{
		if ( Scene.IsEditor || Application.IsDedicatedServer || !Restricts ) return;
		// Without the original movement, this key is one more for crouching like in Sandbox
		bool uses = Input.Down( UseKey ) && !_buys, ducks = !SprintSystem.IsOn && Input.Down( CrouchKey );
		foreach ( var key in Taken ) Input.SetAction( key, false );
		if ( uses ) Input.SetAction( "use", true );
		if ( ducks ) Input.SetAction( "duck", true );
	}
}
