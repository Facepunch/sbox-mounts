using static IWEngine.HudBrush;

namespace IWEngine.CallOfDuty4;

// What the perks do that isn't up to a gun or to someone's feet
public sealed partial class Match
{
	/// <summary>How long someone has who is down, and how long to hold the key to get it over with.</summary>
	const float LastStandTime = 10, GiveUpTime = 0.7f, AvengeLift = 24;

	/// <summary>What everyone started this life with, see <see cref="Kit.Text"/>.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> Kits { get; set; } = new();
	/// <summary>Those who were shot down and only have a pistol left, until they die.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> Downs { get; set; } = new();

	/// <summary>Whether someone has a perk right now.</summary>
	internal bool Has( Guid who, string perk ) => !IsBanned( perk ) && Phase != MatchPhase.Off && (Kits.TryGetValue( who, out var kit ) && kit.Contains( perk ) || HasMore( who, perk ));
	bool HasMore( Guid who, string perk )
	{
		bool has = false;
		if ( IsExtra ) HasExtraPerk( who, perk, ref has );
		return has;
	}
	internal static bool Has( PlayerController player, string perk ) => IsRunning && player.IsValid() && Current.Has( IdOf( player ), perk );
	internal static bool IsDown( PlayerController player ) => IsRunning && player.IsValid() && Current.Downs.GetValueOrDefault( IdOf( player ) );

	/// <summary>How much more or less a hit does. A vest takes away what the other side has.</summary>
	float PerkScale( Guid victim, Guid attacker, DamageInfo how )
	{
		bool blast = how.Tags.Contains( "explosion" ), bullet = !blast && how.Tags.Contains( "bullet" );
		// Those who have nothing but their hands
		if ( IsExtra && attacker == Guid.Empty && how.Tags.Contains( GunHit.MeleeTag ) ) return Has( victim, Perks.Juggernaut ) ? Perks.ArmorLess : 1;
		if ( !blast && !bullet || victim == Guid.Empty && !IsExtra ) return 1;
		bool vest = Has( victim, Perks.Juggernaut ), more = Has( attacker, blast ? Perks.SonicBoom : Perks.StoppingPower ) && !(how.Weapon.IsValid() && how.Weapon.GetComponent<SupportFire>().IsValid());
		return more ? vest ? 1 : blast ? Perks.BlastMore : Perks.BulletMore : vest ? Perks.ArmorLess : 1;
	}

	/// <summary>What a soldier who isn't a player goes into the match with.</summary>
	static Kit BotKit( string gun )
	{
		string any( params string[] of ) => Game.Random.FromArray( of.Where( x => !IsBanned( x ) ).DefaultIfEmpty( Kit.None ).ToArray() );
		var name = gun[..^3];
		var extras = Kit.ExtrasOf( name ).Where( x => x != "gl" ).ToArray();
		var kit = new Kit( name, extras.Length > 0 && Game.Random.Float() < 0.5f ? any( extras ) : Kit.None, "beretta", Kit.None, any( Kit.Grenades ), Kit.None, Kit.None, Kit.None );
		if ( !HasPerks ) return kit.Checked();
		return (kit with { One = any( Kit.None, Perks.Frags, Perks.Specials, Perks.Bandolier ), Two = any( Perks.StoppingPower, Perks.Juggernaut, Perks.SleightOfHand, Perks.DoubleTap, Perks.Jammer, Perks.SonicBoom ), Three = any( Perks.SteadyAim, Perks.Martyrdom, Perks.DeepImpact, Perks.DeadSilence, Perks.Conditioning ) }).Checked();
	}

	/// <summary>A last grenade for whoever comes to look.</summary>
	void Avenge( Guid who, GameObject body, Vector3 at )
	{
		if ( Has( who, Perks.Martyrdom ) && Mount?.GetGun( GunKind.Frag ) is { } frag ) Grenade.Throw( Scene, frag, body, at + Vector3.Up * AvengeLift, Vector3.Random.WithZ( 0 ) * 40 + Vector3.Up * 60 ).IsLast = true;
	}

	// Last Stand

	/// <summary>Someone who should be dead goes down with a pistol instead, on the host.</summary>
	bool GoDown( Component.IDamageable.DyingEvent e )
	{
		if ( Phase != MatchPhase.Play || !ClassicRules || !e.Victim.IsValid() || e.Victim.GetComponentInParent<EnemySoldier>().IsValid() || PlayerFrom( e.Victim ) is not { } player || e.DamageInfo is not { } how || how.Damage >= Certain ) return false;
		var id = IdOf( player );
		if ( !Has( id, Perks.LastStand ) || !_entries.TryGetValue( id, out var entry ) || entry.IsDown || how.Tags.Contains( "explosion" ) || how.Tags.Contains( GunHit.HeadTag ) || how.Tags.Contains( GunHit.MeleeTag ) || !how.Tags.Contains( "bullet" ) && !how.Tags.Contains( "fall" ) ) return false;
		e.Cancelled = true;
		(entry.IsDown, entry.Dies, entry.Downed) = (true, LastStandTime, (e.Instigator, how));
		Downs[id] = true;
		PlayerHealth.Of( player )?.SetNow( 1 );
		if ( BagOf( player ) is { } bag )
		{
			var pistol = bag.Items.OfType<Gun>().FirstOrDefault( x => x.Kind is { Weapon.IsPistol: true } );
			foreach ( var item in bag.Items.Where( x => x != pistol ).ToArray() ) bag.Remove( item );
			pistol ??= Give( player, "beretta_mp", PistolSlot ) as Gun;
			if ( pistol is { PrimaryAmmoType: { } ammo, Kind: { } kind } )
			{
				bag.SetAmmo( ammo, kind.Weapon.MaxAmmo );
				bag.Switch( pistol );
			}
		}
		TellDown( player );
		return true;
	}

	/// <summary>It's over for someone who was down. Whoever shot them gets the kill.</summary>
	static void Perish( PlayerController player, Entry entry )
	{
		if ( PlayerHealth.Of( player ) is not { Now: > 0 } health ) return;
		var (by, how) = entry.Downed;
		var end = new DamageInfo { Damage = FullHealth * 20, Attacker = by ?? how.Attacker, Weapon = how.Weapon, Origin = how.Origin, Position = player.WorldPosition + Vector3.Up * 10 };
		end.Tags.Add( "bullet" );
		health.Hurt( end );
		// Nobody lives through this, whoever's side they are on by now
		if ( health.Now > 0 ) health.Hurt( new DamageInfo { Damage = FullHealth * 20, Attacker = player.GameObject } );
	}

	RealTimeSince _sinceDown = 100;
	RealTimeSince _givesUp = 0;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellDown( PlayerController player )
	{
		if ( Current is not { } match || !player.IsValid() ) return;
		if ( player.IsProxy )
		{
			Mount?.Sounds?.Play( Mount.Sounds.AnyOf( $"generic_pain_{match.NationOf( IdOf( player ) )}_" ), player.GameObject, Vector3.Up * 40 );
			return;
		}
		if ( match._page == MenuPage.Strike ) match.CloseMenu();
		match._sinceDown = 0;
		match._notices.Enqueue( new( Words( "MPUI_LAST_STAND", "Last Stand!" ), "", "", "specialty_pistoldeath", "mp_last_stand", null ) );
		match._sinceNotice = 100;
	}

	void GiveUpWhenHeld()
	{
		if ( !Input.Down( UseKey ) ) _givesUp = 0;
		if ( _givesUp < GiveUpTime ) return;
		_givesUp = 0;
		GiveUp();
	}

	[Rpc.Host]
	static void GiveUp()
	{
		if ( Current is not { } match || !match._entries.TryGetValue( Rpc.Caller?.Id ?? MyId, out var entry ) || !entry.IsDown || !entry.Body.IsValid() ) return;
		entry.Dies = 0;
	}

	void DrawDown( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !IsDown( me ) ) return;
		float left = MathF.Max( 0, LastStandTime - _sinceDown );
		Write( hud, mount, MathF.Ceiling( left ).ToString(), Screen.Width / 2, 318 * Unit, 24 * Unit, AxisColor, 0.5f );
		Write( hud, mount, $"Hold {Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F"} for the coward's way out", Screen.Width / 2, 345 * Unit, 13 * Unit, Color.White, 0.5f );
	}

	// Bomb Squad

	const float BombReach = 1200;

	/// <summary>Those who know about bombs see those of others through walls, and everyone sees those of their own side.</summary>
	void DrawBombs( Painter hud, PlayerController me )
	{
		bool knows = Has( MyId, Perks.BombSquad );
		foreach ( var charge in Scene.GetAllComponents<Charge>() )
		{
			bool enemy = charge.Owner != MyId && !(IsTeams && TeamOf( charge.Owner ) == TeamOf( MyId ));
			if ( enemy && !knows || charge.Owner == MyId || charge.WorldPosition.Distance( me.WorldPosition ) > BombReach ) continue;
			var at = charge.WorldPosition + Vector3.Up * 16;
			if ( Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) < 10 ) continue;
			var spot = Scene.Camera.PointToScreenPixels( at );
			float size = 14 * Unit;
			Picture( hud, "waypoint_bombsquad", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), enemy ? Color.White : AlliesColor );
		}
	}
}
