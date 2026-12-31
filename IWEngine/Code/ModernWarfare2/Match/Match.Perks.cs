using static IWEngine.HudBrush;

namespace IWEngine.ModernWarfare2;

// What the perks and deathstreaks do that isn't up to a gun or to someone's feet
public sealed partial class Match
{
	/// <summary>How long someone has who is down, by the game's own script, and how long to hold the key to get it over with.</summary>
	const float LastStandTime = 10, FinalStandTime = 20, GiveUpTime = 0.7f, AvengeLift = 24;
	const float PainkillerTime = 10, SwapTime = 6, SwapFast = 3, BagReach = 44, BagTime = 60;

	/// <summary>What everyone started this life with, see <see cref="Kit.Text"/>.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, string> Kits { get; set; } = new();
	/// <summary>Those who were shot down, until they die. It's true for those who only have a pistol.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> Downs { get; set; } = new();
	/// <summary>Those who wear their blast shield.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, bool> Shields { get; set; } = new();
	/// <summary>How often everyone has died since their last kill, on the host.</summary>
	readonly Dictionary<Guid, int> _deathRow = [];

	/// <summary>Whether someone has a perk right now.</summary>
	internal bool Has( Guid who, string perk ) => Phase != MatchPhase.Off && Kits.TryGetValue( who, out var kit ) && kit.Contains( perk );
	internal static bool Has( PlayerController player, string perk ) => IsRunning && player.IsValid() && Current.Has( IdOf( player ), perk );
	/// <summary>How loud the steps of someone else are to this player: SitRep Pro makes those of enemies louder.</summary>
	internal static float Loudness( Guid who ) => IsRunning && Current is { } match && match.Has( MyId, Perks.Amplify ) && match.AreFoes( MyId, who ) ? Perks.LoudSteps : 1;
	internal bool IsOut( Guid who ) => Downs.ContainsKey( who );
	internal static bool IsDown( PlayerController player ) => IsRunning && player.IsValid() && Current.IsOut( IdOf( player ) );

	/// <summary>Someone loses a perk in the middle of a life.</summary>
	void Forget( Guid who, string perk )
	{
		if ( Kits.GetValueOrDefault( who ) is { } text ) Kits[who] = text.Replace( perk, Kit.None );
	}

	/// <summary>How much more or less a hit does.</summary>
	float PerkScale( Guid victim, Guid attacker, DamageInfo how )
	{
		bool blast = how.Tags.Contains( "explosion" ), bullet = !blast && how.Tags.Contains( "bullet" ), called = how.Weapon.IsValid() && how.Weapon.GetComponent<SupportFire>().IsValid();
		if ( !blast && !bullet || victim == Guid.Empty ) return 1;
		float scale = 1;
		if ( called ) scale = blast && Has( attacker, Perks.DangerCloser ) ? Perks.StreakMore : 1;
		else if ( blast && Has( attacker, Perks.DangerClose ) ) scale = Perks.BlastMore;
		else if ( bullet && Has( attacker, Perks.StoppingPower ) ) scale = Perks.BulletMore;
		if ( blast && Shields.ContainsKey( victim ) ) scale *= Perks.ShieldLess;
		return Has( victim, Perks.Painkiller ) ? scale * Perks.PainLess : scale;
	}

	/// <summary>What a soldier who isn't a player goes into the match with.</summary>
	Kit BotKit( Guid who, string gun )
	{
		string any( params string[] of ) => Game.Random.FromArray( of );
		var name = gun[..^3];
		var extras = Kit.ExtrasOf( name ).Where( x => x is not (Kit.None or "gl" or "shotgun" or "akimbo" or "tactical" or "thermal") ).ToArray();
		var kit = new Kit( name, extras.Length > 0 && Game.Random.Float() < 0.6f ? any( extras ) : Kit.None, any( "usp", "beretta", "deserteagle", "coltanaconda" ), Kit.None, any( GunKind.Frag, GunKind.Semtex ), any( Kit.Grenades ), any( Perks.Marathon, Perks.SleightOfHand, Perks.Scavenger, Perks.Bling ),
			any( Perks.StoppingPower, Perks.StoppingPower, Perks.Lightweight, Perks.Hardline, Perks.ColdBlooded, Perks.DangerClose ), any( Perks.Commando, Perks.SteadyAim, Perks.Scrambler, Perks.Ninja, Perks.BombSquad ), any( Perks.Painkiller, Perks.Martyrdom ), Camo.For( name ) is { Length: > 1 } camos && Game.Random.Float() < 0.4f ? Game.Random.FromArray( camos ).Number : 0,
			Streaks: _botStreaks.GetValueOrDefault( who ) is { Length: > 0 } streaks ? string.Join( '+', streaks ) : Kit.None );
		return Permitted( kit.Checked() );
	}

	/// <summary>A class with its deathstreak only while whoever has it needs that.</summary>
	Kit WithDeath( Guid who, Kit kit )
	{
		bool helps = HasDeathstreaks && Perks.Get( kit.Death ) is { } perk && _deathRow.GetValueOrDefault( who ) >= perk.Deaths - (kit.Pros.Contains( Perks.Rollover ) ? 1 : 0);
		return helps ? kit : kit with { Death = Kit.None };
	}

	/// <summary>A last grenade for whoever comes to look.</summary>
	void Avenge( Guid who, GameObject body, Vector3 at )
	{
		if ( Has( who, Perks.Martyrdom ) && Mount?.GetGun( GunKind.Frag ) is { } frag ) Grenade.Throw( Scene, frag, body, at + Vector3.Up * AvengeLift, Vector3.Random.WithZ( 0 ) * 40 + Vector3.Up * 60 ).IsLast = true;
	}

	// Last Stand and Final Stand

	/// <summary>Someone who should be dead goes down instead, on the host.</summary>
	bool GoDown( Component.IDamageable.DyingEvent e )
	{
		if ( Phase != MatchPhase.Play || !ClassicRules || !e.Victim.IsValid() || e.Victim.GetComponentInParent<EnemySoldier>().IsValid() || PlayerFrom( e.Victim ) is not { } player || e.DamageInfo is not { } how || how.Damage >= Certain ) return false;
		var id = IdOf( player );
		bool final = Has( id, Perks.FinalStand );
		if ( !final && !Has( id, Perks.LastStand ) || !_entries.TryGetValue( id, out var entry ) || entry.IsDown || how.Tags.Contains( "explosion" ) || how.Tags.Contains( GunHit.HeadTag ) || how.Tags.Contains( GunHit.MeleeTag ) || !how.Tags.Contains( "bullet" ) && !how.Tags.Contains( "fall" ) ) return false;
		e.Cancelled = true;
		(entry.IsDown, entry.GetsUp, entry.Dies, entry.Downed) = (true, final, final ? FinalStandTime : LastStandTime, (e.Instigator, how));
		Downs[id] = !final;
		PlayerHealth.Of( player )?.SetNow( 1 );
		if ( !final && BagOf( player ) is { } bag )
		{
			bool keeps = Has( id, Perks.LastStandGear );
			var pistol = bag.Items.OfType<Gun>().FirstOrDefault( x => x.Kind is { Weapon.IsPistol: true } );
			foreach ( var item in bag.Items.Where( x => x != pistol && !(keeps && x is Throwable) ).ToArray() ) bag.Remove( item );
			pistol ??= Give( player, "beretta_mp", PistolSlot ) as Gun;
			if ( pistol is { PrimaryAmmoType: { } ammo, Kind: { } kind } )
			{
				bag.SetAmmo( ammo, kind.Weapon.MaxAmmo );
				bag.Switch( pistol );
			}
		}
		TellDown( player, final );
		return true;
	}

	/// <summary>It's over for someone who was down. Whoever shot them gets the kill.</summary>
	static void Perish( PlayerController player, Entry entry )
	{
		if ( PlayerHealth.Of( player ) is not { Now: > 0 } health ) return;
		var (by, how) = entry.Downed;
		var end = new DamageInfo { Damage = 2000, Attacker = by ?? how.Attacker, Weapon = how.Weapon, Origin = how.Origin, Position = player.WorldPosition + Vector3.Up * 10 };
		end.Tags.Add( "bullet" );
		health.Hurt( end );
		// Nobody lives through this, whoever's side they are on by now
		if ( health.Now > 0 ) health.Hurt( new DamageInfo { Damage = 2000, Attacker = player.GameObject } );
	}

	/// <summary>Nobody found them in time.</summary>
	void GetUp( PlayerController player, Entry entry )
	{
		(entry.IsDown, entry.GetsUp) = (false, false);
		Downs.Remove( IdOf( player ) );
		Did( IdOf( player ), "ch_livingdead" );
		PlayerHealth.Of( player )?.SetNow( FullHealth );
		entry.Wounds.Forget( FullHealth );
	}

	RealTimeSince _sinceDown = 100;
	RealTimeSince _givesUp = 0;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellDown( PlayerController player, bool final )
	{
		if ( Current is not { } match || !player.IsValid() ) return;
		if ( player.IsProxy )
		{
			Mount?.Sounds?.Play( Mount.Sounds.AnyOf( $"generic_pain_{VoiceOf( match.NationOf( IdOf( player ) ) )}_" ), player.GameObject, Vector3.Up * 40 );
			return;
		}
		if ( match.IsAt( Page.Strike ) ) match.CloseMenu();
		match._sinceDown = 0;
		match._notices.Enqueue( new( final ? Words( "MPUI_FINAL_STAND", "Final Stand!" ) : Words( "MPUI_LAST_STAND", "Last Stand!" ), "", "", final ? "specialty_finalstand" : "specialty_pistoldeath", "mp_last_stand", null ) );
		match._sinceNotice = 100;
	}

	void GiveUpWhenHeld()
	{
		if ( !Input.Down( UseKey ) || !Downs.GetValueOrDefault( MyId ) ) _givesUp = 0;
		if ( _givesUp < GiveUpTime ) return;
		_givesUp = 0;
		GiveUp();
	}

	[Rpc.Host]
	static void GiveUp()
	{
		if ( Current is not { } match || !match._entries.TryGetValue( Rpc.Caller?.Id ?? MyId, out var entry ) || !entry.IsDown || entry.GetsUp || !entry.Body.IsValid() ) return;
		entry.Dies = 0;
	}

	void DrawDown( Painter hud, GameMount mount, PlayerController me )
	{
		if ( !IsDown( me ) ) return;
		bool final = !Downs.GetValueOrDefault( MyId );
		float left = MathF.Max( 0, (final ? FinalStandTime : LastStandTime) - _sinceDown );
		WriteBig( hud, mount, MathF.Ceiling( left ).ToString(), Screen.Width / 2, 318 * Unit, 24 * Unit, final ? MenuGreen : MenuRed, 0.5f );
		Write( hud, mount, final ? "Stay alive to get up again" : $"Hold {Input.GetButtonOrigin( UseKey )?.ToUpperInvariant() ?? "F"} for the coward's way out", Screen.Width / 2, 345 * Unit, 14 * Unit, Color.White, 0.5f );
	}

	// Painkiller and Copycat

	RealTimeSince _sinceDrug = 100;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellDrug( Guid who )
	{
		if ( who == MyId && Current is { } match ) match._sinceDrug = 0;
	}

	void DrawDrug( Painter hud, GameMount mount )
	{
		if ( _sinceDrug > PainkillerTime || !Has( MyId, Perks.Painkiller ) ) return;
		float seen = MathF.Min( MathF.Min( 1, _sinceDrug ), (PainkillerTime - _sinceDrug) / 2 );
		Picture( hud, "combathigh_overlay", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( seen ) );
		PictureIn( hud, "specialty_painkiller", AtMiddle( -16, 304, 32, 32 ), Color.White.WithAlpha( seen * 0.85f ) );
		WriteBig( hud, mount, (PainkillerTime - _sinceDrug).ToString( "0.0", System.Globalization.CultureInfo.InvariantCulture ), Screen.Width / 2, 348 * Unit, 18 * Unit, new Color( 0.8f, 0.8f, 0, seen ), 0.5f );
	}

	bool _copied;

	/// <summary>Whether this player could take the class of whoever killed them.</summary>
	bool CanCopy => HasDeathstreaks && MyKit.Death == Perks.Copycat && Perks.Get( Perks.Copycat ) is { } perk && _deathsInRow >= perk.Deaths - (MyKit.Pros.Contains( Perks.Rollover ) ? 1 : 0);
	/// <summary>The same as the host counts, on this computer.</summary>
	int _deathsInRow;

	void ReadCopy()
	{
		if ( _copied || !CanCopy || !Input.Pressed( "use" ) && !Input.Pressed( UseKey ) ) return;
		_copied = true;
		Mount?.Sounds?.PlayFlat( "copycat_steal_class" );
		AskCopy();
	}

	[Rpc.Host]
	static void AskCopy()
	{
		if ( Current is not { } match || !match._entries.TryGetValue( Rpc.Caller?.Id ?? MyId, out var entry ) || !match._lastKillers.TryGetValue( Rpc.Caller?.Id ?? MyId, out var killer ) || !match.Kits.ContainsKey( killer ) ) return;
		entry.Copies = killer;
	}

	/// <summary>Who killed someone the last time, on the host, and the same for as long as they haven't paid them back.</summary>
	readonly Dictionary<Guid, Guid> _lastKillers = [], _killedBy = [];

	// One Man Army

	/// <summary>When someone gets their other class, on the host.</summary>
	readonly Dictionary<Guid, (TimeUntil When, GameObject Body)> _swaps = [];
	RealTimeSince _sinceSwap = 100;
	bool CanSwap => HasKeys && Phase == MatchPhase.Play && Has( MyId, Perks.OneManArmy ) && Me is { } me && Sandbox.Npcs.BaseNpc.IsLiveTarget( me.GameObject ) && !IsDown( me );
	static float SwapTimeOf( Match match, Guid who ) => match.Has( who, Perks.QuickChange ) ? SwapFast : SwapTime;

	/// <summary>The menu is open for another class in the middle of a life.</summary>
	bool _wantsSwap;

	/// <summary>The host has to know the class before it changes.</summary>
	async void SwapSoon()
	{
		await GameTask.DelayRealtimeSeconds( 0.3f );
		AskSwap();
	}

	[Rpc.Host]
	static void AskSwap()
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is { Phase: MatchPhase.Play } match && match.Has( who, Perks.OneManArmy ) && match.BodyOf( who, true ) is { } body && !match._swaps.ContainsKey( who ) ) match._swaps[who] = (SwapTimeOf( match, who ), body);
	}

	void TendSwap( PlayerController player, Entry entry )
	{
		var id = IdOf( player );
		if ( !_swaps.TryGetValue( id, out var swap ) || !swap.When && swap.Body == player.GameObject ) return;
		_swaps.Remove( id );
		if ( swap.Body == player.GameObject ) Arm( player, entry );
	}

	void DrawSwap( Painter hud, GameMount mount )
	{
		float whole = SwapTimeOf( this, MyId );
		if ( _sinceSwap > whole ) return;
		Write( hud, mount, "Changing class...", Screen.Width / 2, 330 * Unit, 16 * Unit, Color.White, 0.5f );
		DrawGauge( hud, _sinceSwap / whole, 344 );
	}

	/// <summary>A bar in the middle that fills up while something takes time.</summary>
	static void DrawGauge( Painter hud, float share, float y )
	{
		var room = AtMiddle( -60, y, 120, 8 );
		Shade( hud, room.Grow( Unit ), Color.Black.WithAlpha( 0.6f ) );
		Shade( hud, new Rect( room.Left, room.Top, room.Width * Math.Clamp( share, 0, 1 ), room.Height ), Color.White.WithAlpha( 0.85f ) );
	}

	// Blast shield

	[Rpc.Host]
	static void ToggleShield()
	{
		var who = Rpc.Caller?.Id ?? MyId;
		if ( Current is not { Phase: MatchPhase.Play } match || !match.Has( who, Perks.BlastShield ) ) return;
		if ( !match.Shields.Remove( who ) ) match.Shields[who] = true;
	}

	bool _shielded;
	RealTimeSince _sinceShield = 100;

	void DrawShield( Painter hud )
	{
		bool wears = Shields.ContainsKey( MyId );
		if ( wears != _shielded )
		{
			(_shielded, _sinceShield) = (wears, 0);
			Mount?.Sounds?.PlayFlat( wears ? "item_blast_shield_on" : "item_blast_shield_off" );
		}
		float seen = Math.Clamp( _sinceShield * 3, 0, 1 );
		if ( !wears ) seen = 1 - seen;
		if ( seen > 0 ) Picture( hud, "splatter_alt_sp", new Rect( 0, 0, Screen.Width, Screen.Height ), Color.Black.WithAlpha( seen * 0.35f ) );
	}

	// Scavenger

	sealed record AmmoBag( Guid Owner, Vector3 At, TimeSince Age );
	readonly List<AmmoBag> _bags = [];

	/// <summary>Whoever has the perk finds ammunition where they killed someone.</summary>
	void LeaveBag( Guid killer, Vector3 at )
	{
		if ( Has( killer, Perks.Scavenger ) && !Bots.ContainsKey( killer ) ) _bags.Add( new( killer, at, 0 ) );
	}

	void TendBags()
	{
		_bags.RemoveAll( x => x.Age > BagTime );
		foreach ( var bag in _bags.ToArray() )
		{
			if ( PlayerOf( bag.Owner ) is not { } player || BodyOf( bag.Owner, true ) is null || player.WorldPosition.Distance( bag.At ) > BagReach || BagOf( player ) is not { } items ) continue;
			_bags.Remove( bag );
			foreach ( var item in items.Items.OfType<Held>().ToArray() )
			{
				if ( item.Kind is not { } kind || item.PrimaryAmmoType is not { } ammo ) continue;
				// Nothing for launchers of any sort
				if ( item is Gun && !kind.Launches ) items.SetAmmo( ammo, Math.Min( kind.Weapon.MaxAmmo, items.GetAmmo( ammo ) + kind.Weapon.ClipSize ) );
			}
			if ( Kits.GetValueOrDefault( bag.Owner ) is { } text ) GiveGrenades( player, Kit.Read( text ) );
			TellBag( bag.Owner );
			Did( bag.Owner, "ch_scavenger_pro" );
		}
	}

	RealTimeSince _sinceBag = 100;

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellBag( Guid who )
	{
		if ( who != MyId || Current is not { } match ) return;
		match._sinceBag = 0;
		Mount?.Sounds?.PlayFlat( "scavenger_pack_pickup" );
	}

	void DrawBag( Painter hud )
	{
		if ( _sinceBag < 1 ) PictureIn( hud, "scavenger_pickup", AtMiddle( -32, 256, 64, 32 ), Color.White.WithAlpha( 1 - _sinceBag ) );
	}

	// SitRep

	const float BombReach = 1200;

	/// <summary>Those who know about bombs see those of others through walls, and everyone sees those of their own side.</summary>
	void DrawBombs( Painter hud, PlayerController me )
	{
		bool knows = Has( MyId, Perks.BombSquad );
		void show( Painter hud, Vector3 at, Guid owner )
		{
			bool enemy = owner != MyId && !(IsTeams && TeamOf( owner ) == TeamOf( MyId ));
			if ( enemy && !knows || owner == MyId || at.Distance( me.WorldPosition ) > BombReach ) return;
			at += Vector3.Up * 16;
			if ( Vector3.Dot( at - Scene.Camera.WorldPosition, Scene.Camera.WorldRotation.Forward ) < 10 ) return;
			var spot = Scene.Camera.PointToScreenPixels( at );
			float size = 14 * Unit;
			Picture( hud, "waypoint_bombsquad", new Rect( spot.x - size / 2, spot.y - size / 2, size, size ), enemy ? MenuRed : AlliesColor );
		}
		foreach ( var charge in Scene.GetAllComponents<Charge>() ) show( hud, charge.WorldPosition, charge.Owner );
		foreach ( var mark in Scene.GetAllComponents<Marker>() ) show( hud, mark.WorldPosition, mark.Owner );
	}

	/// <summary>The dying and the hurt only come in two languages.</summary>
	static string VoiceOf( string nation ) => nation is "russian" or "opfor" or "militia" or "arab" or "airborne" ? "russian" : "american";
}
