using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// Opening crates, moving sentry guns, and what comes of shooting down what others called
public sealed partial class Match
{
	/// <summary>For how long the sentry guns still work that someone carries, on the host.</summary>
	readonly Dictionary<Guid, float> _carried = [];
	SupplyCrate _opening;
	float _opened;

	SupplyCrate CrateAt( PlayerController me ) => Scene.GetAllComponents<SupplyCrate>().Where( x => x.IsDown && x.WorldPosition.Distance( me.WorldPosition ) < SupplyCrate.Reach ).MinBy( x => x.WorldPosition.Distance( me.WorldPosition ) );
	Sentry SentryAt( PlayerController me ) => IsPlacing ? null : Scene.GetAllComponents<Sentry>().FirstOrDefault( x => x.IsUp && x.Owner == MyId && x.WorldPosition.Distance( me.WorldPosition ) < Sentry.CarryReach );

	/// <returns>Whether the key was for that.</returns>
	bool ReadSupply( PlayerController me )
	{
		var crate = Phase == MatchPhase.Play && !IsDown( me ) ? CrateAt( me ) : null;
		if ( crate is null || !Input.Down( UseKey ) && !Input.Down( "use" ) )
		{
			(_opening, _opened) = (null, 0);
			if ( crate is not null ) return true;
			if ( Phase != MatchPhase.Play || IsDown( me ) || !Input.Pressed( UseKey ) || SentryAt( me ) is not { } gun ) return false;
			AskLift( gun );
			return true;
		}
		if ( _opening != crate ) (_opening, _opened) = (crate, 0);
		_opened += Time.Delta;
		if ( _opened < crate.TimeFor( MyId ) ) return true;
		_opened = -5;
		AskOpen( crate );
		return true;
	}

	[Rpc.Host]
	static void AskOpen( SupplyCrate crate )
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is { Phase: MatchPhase.Play } match && crate.IsValid() && match.BodyOf( who, true ) is { } body && body.WorldPosition.Distance( crate.WorldPosition ) < SupplyCrate.Reach + 40 ) crate.Open( who );
	}

	/// <summary>Someone has what was in a crate now.</summary>
	internal void Opened( Guid who, SupplyCrate crate, string kind )
	{
		if ( crate.What == SupplyCrate.Ammo ) Refill( who );
		else Find( who, crate.What );
		if ( crate.Owner == who || !Teams.ContainsKey( crate.Owner ) ) return;
		if ( AreFoes( crate.Owner, who ) )
		{
			Did( who, "ch_hijacker" );
			Splash( who, "HIJACKER", 100 );
			TellTaken( crate.Owner, who, kind == Streak.Sentry ? "SPLASHES_HIJACKED_SENTRY" : kind == Streak.MegaAirdrop ? "SPLASHES_HIJACKED_EMERGENCY_AIRDROP" : "SPLASHES_HIJACKED_AIRDROP" );
		}
		else Splash( crate.Owner, "SHAREPACKAGE", kind == Streak.MegaAirdrop ? 40 : 100 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellTaken( Guid owner, Guid by, string text )
	{
		if ( owner == MyId && Current is { } match ) match._called = (by, Words( text, "Took Your Crate!" ), 0);
	}

	/// <summary>Everything is full again, grenades too.</summary>
	void Refill( Guid who )
	{
		if ( PlayerOf( who ) is not { } player || BagOf( player ) is not { } bag ) return;
		foreach ( var gun in bag.Items.OfType<Gun>().ToArray() )
			if ( gun.Kind is { } kind && gun.PrimaryAmmoType is { } ammo ) bag.SetAmmo( ammo, kind.Weapon.MaxAmmo );
		if ( Kits.GetValueOrDefault( who ) is { } text ) GiveGrenades( player, Kit.Read( text ) );
		TellFull( who );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellFull( Guid who )
	{
		if ( who == MyId ) Mount?.Sounds?.PlayFlat( "ammo_crate_use" );
	}

	// Sentry guns

	[Rpc.Host]
	static void AskLift( Sentry gun )
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is not { Phase: MatchPhase.Play } match || !gun.IsValid() || gun.Owner != who || gun.Lift() is not { } left ) return;
		match._carried[who] = left;
		match.Support[who] = string.Join( '+', [SentryItem + FromCrate, .. match.SupportOf( who )] );
		TellLifted( who );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellLifted( Guid who )
	{
		if ( who != MyId || Current is not { } match ) return;
		Mount?.Sounds?.PlayFlat( "sentry_pickup" );
		(match._calling, match.IsPlacing) = (SentryItem + FromCrate, true);
	}

	/// <summary>Someone puts down a gun that they had somewhere else before.</summary>
	internal float? TakeCarried( Guid who ) => _carried.Remove( who, out var left ) ? left : null;

	internal void Announce( string what ) => Speak( NationOf( MyId ), what );
	internal bool IsPerson( Guid who ) => who != Guid.Empty && !Bots.ContainsKey( who );
	/// <summary>How much more someone's bullets do to what's made of metal.</summary>
	internal float BulletsOn( GameObject attacker ) => Has( FighterOf( attacker ), Perks.ArmorPiercing ) ? 1.4f : 1;
	/// <summary>The sound of someone in the crew of a plane.</summary>
	internal string CrewLine( string name ) => Mount?.Sounds?.FirstOf( $"{SoldierKind.VoiceOf( NationOf( MyId ) )}_{name}", $"US_{name}" );

	/// <summary>Someone shot down what someone else called.</summary>
	internal void Downed( GameObject by, string kind, string text, int points )
	{
		var who = FighterOf( by );
		if ( who == Guid.Empty ) return;
		Reward( who, points );
		TellDowned( who, text, points );
		if ( kind is Streak.Heli or Streak.PaveLow or Streak.Gunner ) Did( who, "ch_flyswatter" );
		if ( Has( who, Perks.ColdBlooded ) ) Did( who, "ch_coldblooded_pro" );
	}

	/// <summary>What the player could do right here, under the middle of the screen.</summary>
	void DrawSupply( Painter hud, GameMount mount, PlayerController me )
	{
		var key = Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F";
		void hint( Painter hud, string text ) => Write( hud, mount, text, Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White, 0.5f );
		if ( IsPlacing ) hint( hud, "Attack puts it down, aim keeps it for later" );
		else if ( CrateAt( me ) is { } crate )
		{
			if ( _opening == crate && _opened > 0 )
			{
				hint( hud, Words( "MP_CAPTURING_CRATE", "Capturing..." ) );
				DrawGauge( hud, _opened / crate.TimeFor( MyId ), 356 );
			}
			else hint( hud, $"Press and hold [{key}] for {crate.Title}" );
		}
		else if ( SentryAt( me ) is not null ) hint( hud, $"Press [{key}] to pick up the sentry gun" );
		// What's in them can be seen from far away
		foreach ( var other in Scene.GetAllComponents<SupplyCrate>().Where( x => x.IsDown ) )
		{
			var at = other.WorldPosition + Vector3.Up * 34;
			if ( Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) < 10 ) continue;
			var spot = Scene.Camera.PointToScreenPixels( at );
			float size = Math.Clamp( 9000 / at.Distance( Scene.Camera.WorldPosition ), 12, 26 ) * Unit;
			PictureIn( hud, other.Icon, new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), Color.White.WithAlpha( 0.85f ) );
		}
	}
}
