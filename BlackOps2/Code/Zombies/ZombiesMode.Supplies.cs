namespace BlackOps2;

// Perks, grenades and knives from the spawn menu, which also work without rounds
public sealed partial class ZombiesMode
{
	const float TipTime = 6;

	/// <summary>Give someone a thing from the spawn menu, on the host.</summary>
	/// <returns>False when they have no use for it.</returns>
	internal bool Receive( PlayerController player, SupplyKind kind )
	{
		if ( IsDown( player ) ) return false;
		var id = IdOf( player );
		if ( kind.Perk != Perk.None )
		{
			if ( Has( player, kind.Perk ) || IsDrinking( player ) ) return false;
			StartDrinking( player, kind.Perk );
			return true;
		}
		if ( kind.Grenade is { } what )
		{
			if ( CountOf( player, what ) >= Throwables.MostOf( what ) ) return false;
			GiveAll( player, what );
		}
		if ( kind.Blade is { } blade )
		{
			if ( Blades.TryGetValue( id, out int own ) ? own == (int)blade : Restricts && blade == Blade.Knife ) return false;
			SellBlade( player, blade );
		}
		if ( player.Network.Owner is { } owner && owner != Connection.Local )
			using ( Rpc.FilterInclude( owner ) ) ShowTip( kind.Id );
		else Current?.Tell( kind.Id );
		return true;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowTip( string supply ) => Current?.Tell( supply );

	(SupplyKind Kind, RealTimeSince Since)? _tip;

	void Tell( string supply )
	{
		if ( SupplyKind.Find( supply ) is not { } kind ) return;
		_tip = (kind, 0);
		Mount?.Sounds?.PlayFlat( "zmb_weap_wall" );
	}

	bool HasLoose( PlayerController player ) => IdOf( player ) is var id && (Lethals.GetValueOrDefault( id ) > 0 || Monkeys.GetValueOrDefault( id ) > 0);

	/// <summary>Keys that are ours for now, outside of the original's rules.</summary>
	readonly HashSet<string> _borrowed = [];

	/// <summary>Without those rules only what someone has takes keys away from Sandbox.</summary>
	void ReadLooseKeys( PlayerController me )
	{
		_borrowed.Clear();
		bool armed = Blades.ContainsKey( IdOf( me ) ), throws = HasLoose( me ) || _throwing is not null || _lethalHeld || _tacticalHeld;
		if ( !armed && !throws ) return;
		Ready( me );
		var held = BagOf( me )?.ActiveItem as Gun;
		if ( throws )
		{
			if ( Lethals.GetValueOrDefault( IdOf( me ) ) > 0 || _lethalHeld || _throwing is not null and not Throwable.Monkey ) _borrowed.Add( LethalKey );
			if ( Monkeys.GetValueOrDefault( IdOf( me ) ) > 0 || _tacticalHeld || _throwing is Throwable.Monkey ) _borrowed.Add( TacticalKey );
			ReadThrow( me, held, false );
		}
		if ( armed && held.IsValid() )
		{
			_borrowed.Add( KnifeKey );
			if ( Input.Pressed( KnifeKey ) && _throwing is null && BladeOf( me ) is { } blade ) held.Swing( blade );
		}
		GiveBack();
	}

	void GiveBack()
	{
		foreach ( var key in _borrowed ) Input.SetAction( key, false );
	}

	/// <summary>Say how to use what someone just got.</summary>
	void DrawTip( Painter hud, GameMount mount, float unit )
	{
		if ( _tip is not { } tip || tip.Since > TipTime ) return;
		var (key, text) = tip.Kind.Grenade switch
		{
			Throwable.Monkey => (TacticalKey, " to throw a Monkey Bomb"),
			not null => (LethalKey, " to throw a grenade, hold it to wait"),
			_ => (KnifeKey, Restricts ? " to use your knife" : " to use your knife, with a Black Ops II gun in your hands")
		};
		Press( hud, mount, key, text, Screen.Height * 0.62f, unit );
	}
}
