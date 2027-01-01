using Sandbox.Movement;

namespace IWEngine.CallOfDuty4;

// Watches for everything that the game has challenges for, on the host. Whoever did it keeps count on their own computer
public sealed partial class Match
{
	/// <summary>Goes with hits through something, and with those of a grenade that didn't go off.</summary>
	internal const string PierceTag = "cod4_pierce", DirectTag = "cod4_direct";
	const string FallTag = "fall", OwnFallTag = "cod4_fall";

	const float SafeFall = 128, DeadlyFall = 300, BaseJump = 180, DeadlyJump = 360, FullMatch = 120, LongLife = 300, Behind = 0.5f, Late = 20;
	const int Sniper = 4, Assault = 0, Smg = 1, Lmg = 2;

	/// <summary>What a player did so far.</summary>
	sealed class Feats
	{
		// In this match
		public HashSet<Guid> Beaten = [];
		public Dictionary<Guid, int> Times = [];
		public Dictionary<int, int> Calls = [];
		public int TopKills, StrikeHits;
		public TimeSince SinceJoined = 0;
		// In this life
		public HashSet<Guid> BeatenNow = [];
		public int Blades, HighKills, WeakKills, Recovered;
		public bool WasHurt, LivedLong;
		public float? Top;
		/// <summary>A gun of someone they killed, which they picked up.</summary>
		public (string Gun, Guid From) Taken;
		// At once
		public (float At, string With, int Count) Burst;
	}

	readonly Dictionary<Guid, Feats> _feats = [];
	/// <summary>Until when someone is blind or stunned.</summary>
	readonly Dictionary<(Guid Who, bool Flash), float> _dazed = [];
	/// <summary>Who hurt someone with their main weapon.</summary>
	readonly HashSet<(Guid Victim, Guid By)> _softened = [];
	/// <summary>Grenades that went off in someone's hand: whether it got them, and how many others.</summary>
	readonly Dictionary<Guid, (bool Self, int Others)> _inHand = [];
	Guid _lastKiller;

	void ForgetDeeds()
	{
		_feats.Clear();
		_dazed.Clear();
		_softened.Clear();
		_inHand.Clear();
		_lastKiller = Guid.Empty;
	}

	Feats FeatsOf( Guid who ) => who == Guid.Empty || Bots.ContainsKey( who ) ? null : _feats.TryGetValue( who, out var has ) ? has : _feats[who] = new();

	/// <summary>Someone did something that there's a challenge for.</summary>
	void Did( Guid who, params string[] deeds )
	{
		if ( deeds.Length > 0 && who != Guid.Empty && !Bots.ContainsKey( who ) ) Tell( who, string.Join( ',', deeds ) );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Tell( Guid who, string deeds )
	{
		if ( who == MyId && !Application.IsDedicatedServer ) Current?.Achieve( deeds.Split( ',' ) );
	}

	internal void Dazed( GameObject who, bool flash, float time )
	{
		if ( Phase == MatchPhase.Play && FighterOf( who ) is var id && id != Guid.Empty ) _dazed[(id, flash)] = MathF.Max( _dazed.GetValueOrDefault( (id, flash) ), Time.Now + time );
	}

	bool IsDazed( Guid who, bool flash ) => _dazed.GetValueOrDefault( (who, flash) ) > Time.Now;

	FigureState? StateOf( Guid who ) => _bots.TryGetValue( who, out var bot ) && bot.Soldier.IsValid() ? bot.Soldier.State : PlayerOf( who ) is { } player ? SoldierBody.StateOf( player, SoldierBody.WeaponOf( player ) ) : null;
	PlayerController PlayerOf( Guid who ) => Scene.GetAllComponents<PlayerController>().FirstOrDefault( x => IdOf( x ) == who );

	/// <summary>Someone killed an enemy.</summary>
	void Judge( Guid by, Guid victim, DamageInfo how )
	{
		_lastKiller = by;
		if ( FeatsOf( by ) is not { } feats ) return;
		var deeds = new List<string>();
		void did( string deed, bool really = true ) { if ( really ) deeds.Add( deed ); }
		var weapon = how.Weapon;
		string name = NameOfWeapon( weapon ) ?? "";
		var kind = Mount?.GetGun( name );
		bool melee = how.Tags.Contains( GunHit.MeleeTag ), bullet = how.Tags.Contains( "bullet" ), blast = how.Tags.Contains( "explosion" ), direct = how.Tags.Contains( DirectTag ), pierced = how.Tags.Contains( PierceTag );
		var (own, other) = (StateOf( by ), StateOf( victim ));
		int sort = Array.FindIndex( GunGroups, x => x.Guns.Contains( name.Split( '_' )[0] ) );

		// How many this one shot or blast has got by now
		feats.Burst = feats.Burst.At == Time.Now && feats.Burst.With == name ? feats.Burst with { Count = feats.Burst.Count + 1 } : (Time.Now, name, 1);
		bool two = feats.Burst.Count == 2;

		if ( weapon.IsValid() && weapon.GetComponent<SupportFire>() is { } support )
		{
			bool strike = support.Icon == StrikePlane.Icon;
			did( strike ? "ch_airstrikevet" : "ch_choppervet" );
			did( "ch_carpetbomb", strike && ++feats.StrikeHits == 5 );
		}
		else if ( weapon.IsValid() && weapon.GetComponent<Charge>() is { } charge )
		{
			bool claymore = charge.GunName == GunKind.Claymore;
			did( claymore ? "ch_counterclaymore" : "ch_counterc4", charge.WasShot );
			did( "ch_claymoreshot", claymore && !charge.WasShot );
			did( claymore ? "ch_multiclaymore" : "ch_multic4", two );
			did( "ch_returntosender", !claymore && charge.WasShot && charge.Owner == victim );
			did( "ch_howthe", charge.WasPierced );
			did( "ch_dominos", charge.WasChained );
		}
		else if ( weapon.IsValid() && weapon.GetComponent<Grenade>() is { } grenade )
		{
			did( grenade.GunName switch { GunKind.Frag => "ch_thinkfast", _ when kind?.Weapon.IsFlash == true => "ch_thinkfastflash", _ => "ch_thinkfastconcussion" }, direct );
			if ( !direct )
			{
				did( "ch_grenadekill" );
				did( "ch_multifrag", two );
				did( "ch_masterchef", grenade.WasCooked );
				did( "ch_martyrdomvet", grenade.IsLast );
				if ( grenade.InHand ) TendInHand( by, grenade, false );
			}
		}
		else if ( blast )
		{
			did( "ch_ouch", direct && kind is { Lobs: true } );
			did( "ch_multirpg", two && kind is { Launches: true, Lobs: false } );
		}
		else if ( melee )
		{
			did( "ch_knifevet" );
			did( "ch_slasher", ++feats.Blades == 3 );
			did( "ch_backstabber", other is { } stabbed && PlaceOf( victim ) is { } there && PlaceOf( by ) is { } here && Vector3.Dot( Rotation.FromYaw( stabbed.Eyes.yaw ).Forward, (there - here).WithZ( 0 ).Normal ) > Behind );
		}
		if ( !melee ) feats.Blades = 0;

		if ( bullet && weapon.IsValid() && weapon.GetComponent<SupportFire>() is null )
		{
			bool head = how.Tags.Contains( GunHit.HeadTag );
			did( "ch_xrayvision", pierced );
			did( "ch_stealth", kind?.Weapon.Silenced == true );
			did( "ch_expert_assault", head && sort == Assault );
			did( "ch_expert_smg", head && sort == Smg );
			did( "ch_expert_lmg", head && sort == Lmg );
			did( "ch_invisible", sort == Sniper && own is { Stance: Stance.Prone } );
			did( "ch_collateraldamage", sort == Sniper && two );
			did( "ch_airborne", own is { InAir: true } && ++feats.HighKills == 2 );
			did( "ch_fastswap", kind?.Weapon.IsPistol == true && _softened.Contains( (victim, by) ) );
			did( "ch_cruelty", feats.Taken.From == victim && feats.Taken.Gun == name );
		}
		if ( bullet || melee )
		{
			did( "ch_crouchshot", own is { Stance: Stance.Crouched } );
			did( "ch_proneshot", own is { Stance: Stance.Prone } );
		}

		did( "ch_laststandvet", Downs.GetValueOrDefault( by ) );
		did( "ch_hardlanding", other is { InAir: true } );
		did( "ch_flashbangvet", IsDazed( victim, true ) );
		did( "ch_concussionvet", IsDazed( victim, false ) );
		did( "ch_blindfire", IsDazed( by, true ) );
		did( "ch_slowbutsure", IsDazed( by, false ) );
		if ( PlayerOf( by ) is { } player && PlayerHealth.Of( player ) is { Now: > 0, Most: > 0 } health && health.Now / health.Most < Reddens ) did( "ch_thebrink", ++feats.WeakKills == 3 );
		else feats.WeakKills = 0;
		did( "ch_fearless", _streaks.GetValueOrDefault( by ) == 9 );

		did( "ch_rival", (feats.Times[victim] = feats.Times.GetValueOrDefault( victim ) + 1) == 5 );
		var enemies = Everyone().Where( x => x.Id != by && (!IsTeams || x.Team != TeamOf( by )) ).ToArray();
		if ( enemies.Length > 1 && enemies.MaxBy( x => x.Score ) is { Score: > 0 } top && top.Id == victim ) did( "ch_countermvp", ++feats.TopKills == 10 );
		if ( IsTeams && enemies.Length >= 4 )
		{
			did( "ch_tangodown", feats.Beaten.Add( victim ) && enemies.All( x => feats.Beaten.Contains( x.Id ) ) );
			did( "ch_extremecruelty", feats.BeatenNow.Add( victim ) && enemies.All( x => feats.BeatenNow.Contains( x.Id ) ) );
		}
		Did( by, deeds.ToArray() );
	}

	Vector3? PlaceOf( Guid who ) => _bots.TryGetValue( who, out var bot ) && bot.Soldier.IsValid() ? bot.Soldier.WorldPosition : PlayerOf( who )?.WorldPosition;

	/// <summary>Someone died, however that came.</summary>
	void Bury( Guid victim, Guid by, DamageInfo how )
	{
		_softened.RemoveWhere( x => x.Victim == victim );
		if ( victim == by && how.Weapon.IsValid() && how.Weapon.GetComponent<Grenade>() is { InHand: true } grenade ) TendInHand( victim, grenade, true );
		if ( FeatsOf( victim ) is not { } feats ) return;
		if ( how.Tags.Contains( FallTag ) && feats.Top - PlaceOf( victim )?.z >= DeadlyJump ) Did( victim, "ch_goodbye" );
		feats.BeatenNow.Clear();
		(feats.Blades, feats.HighKills, feats.WeakKills, feats.Recovered, feats.WasHurt, feats.LivedLong, feats.Top, feats.Taken) = (0, 0, 0, 0, false, false, null, default);
	}

	/// <summary>One for them and one for me.</summary>
	void TendInHand( Guid who, Grenade grenade, bool self )
	{
		var had = _inHand.GetValueOrDefault( grenade.Id );
		var now = _inHand[grenade.Id] = (had.Self || self, had.Others + (self ? 0 : 1));
		if ( now is { Self: true, Others: > 0 } && !(had is { Self: true, Others: > 0 }) ) Did( who, "ch_miserylovescompany" );
	}

	/// <summary>Someone hurt someone who still lives.</summary>
	void Soften( Guid victim, Guid by, DamageInfo how )
	{
		if ( FeatsOf( victim ) is { } feats ) feats.WasHurt = true;
		if ( how.Tags.Contains( "bullet" ) && how.Weapon.IsValid() && how.Weapon.GetComponent<Gun>() is { Kind.Weapon.IsPistol: false } ) _softened.Add( (victim, by) );
	}

	/// <summary>All wounds have closed.</summary>
	void Recovered( Guid who )
	{
		if ( FeatsOf( who ) is not { WasHurt: true } feats ) return;
		feats.WasHurt = false;
		if ( ++feats.Recovered == 5 ) Did( who, "ch_invincible" );
	}

	/// <summary>Someone called for help.</summary>
	void Called( Guid who, int kind )
	{
		if ( FeatsOf( who ) is not { } feats ) return;
		int calls = feats.Calls[kind] = feats.Calls.GetValueOrDefault( kind ) + 1;
		if ( kind == StrikeKills ) feats.StrikeHits = 0;
		var deeds = new List<string> { kind switch { RadarKills => "ch_uav", StrikeKills => "ch_airstrike", _ => "ch_chopper" } };
		if ( kind == RadarKills ) deeds.Add( "ch_exposed" );
		if ( calls == (kind == RadarKills ? 3 : 2) ) deeds.Add( kind switch { RadarKills => "ch_nosecrets", StrikeKills => "ch_afterburner", _ => "ch_airsuperiority" } );
		Did( who, deeds.ToArray() );
	}

	internal void DownedHeli( GameObject by ) => Did( FighterOf( by ), "ch_flyswatter" );
	internal void BrokeCharge( Guid by ) => Did( by, "ch_backdraft" );

	/// <summary>Someone took a gun from the ground.</summary>
	void Took( Guid who, Loot loot )
	{
		if ( FeatsOf( who ) is { } feats ) feats.Taken = loot.From != Guid.Empty && feats.Times.ContainsKey( loot.From ) ? (loot.Thing, loot.From) : default;
	}

	/// <summary>What a fall does to someone, by how far it was.</summary>
	static void Land( PlayerController player, float drop )
	{
		if ( drop <= SafeFall || player.Mode is MoveModeSwim or MoveModeLadder ) return;
		var how = new DamageInfo { Damage = MathF.Ceiling( MathF.Min( (drop - SafeFall) / (DeadlyFall - SafeFall), 1 ) * FullHealth ), Attacker = player.GameObject, Position = player.WorldPosition };
		how.Tags.Add( FallTag );
		how.Tags.Add( OwnFallTag );
		PlayerHealth.Of( player )?.Hurt( how );
	}

	/// <summary>Falls and long lives.</summary>
	void TendDeeds()
	{
		foreach ( var player in Alive( Scene ).ToArray() )
		{
			var id = IdOf( player );
			if ( FeatsOf( id ) is not { } feats || !_entries.TryGetValue( id, out var entry ) || entry.SinceBody < 1 ) continue;
			float z = player.WorldPosition.z;
			if ( player.IsOnGround || player.Mode is MoveModeLadder )
			{
				if ( feats.Top - z is { } drop )
				{
					Land( player, drop );
					if ( drop >= BaseJump && feats.Top is not null ) Did( id, "ch_basejump" );
				}
				feats.Top = null;
			}
			else feats.Top = MathF.Max( feats.Top ?? z, z );
			if ( feats.LivedLong || entry.SinceBody < LongLife ) continue;
			feats.LivedLong = true;
			Did( id, "ch_survivalist" );
		}
	}

	/// <summary>What the whole match was good for. One that somebody ended early isn't.</summary>
	void JudgeMatch()
	{
		Did( _lastKiller, "ch_theedge" );
		if ( _ends ) return;
		var all = Everyone().OrderByDescending( x => x.Score ).ToArray();
		foreach ( var one in all.Where( x => !x.IsBot ) )
		{
			var deeds = new List<string>();
			if ( !IsTeams && all.Length > 3 && one.Score > 0 && all.Count( x => x.Score > one.Score ) < 3 ) deeds.Add( "ch_victor_dm" );
			if ( Played == MatchMode.TeamDeathmatch && (int)one.Team == WinnerTeam ) deeds.Add( "ch_teamplayer" );
			if ( Played == MatchMode.SearchAndDestroy && (int)one.Team == WinnerTeam ) deeds.Add( "ch_victor_sd" );
			if ( Played == MatchMode.Sabotage && (int)one.Team == WinnerTeam ) deeds.Add( "ch_victor_sab" );
			if ( Played == MatchMode.TeamDeathmatch && all.Length > 1 && one.Score > 0 && one.Score == all[0].Score ) deeds.Add( "ch_mvp_tdm" );
			bool whole = _sinceBegin >= FullMatch && FeatsOf( one.Id )?.SinceJoined > _sinceBegin - Late;
			if ( whole && one.Deaths == 0 ) deeds.Add( "ch_flawless" );
			if ( whole && one.Kills >= 5 * Math.Max( 1, one.Deaths ) ) deeds.Add( "ch_starplayer" );
			Did( one.Id, deeds.ToArray() );
		}
	}

	// On the player's own computer

	float _ran;
	RealTimeSince _sinceRan = 0;

	/// <summary>Keep count of how far the player sprints.</summary>
	void TendRun()
	{
		if ( Phase != MatchPhase.Play || Me is not { } me ) return;
		if ( me.IsOnGround && me.Velocity.WithZ( 0 ).Length is var speed && speed > SoldierMove.SprintsFrom ) _ran += speed * Time.Delta;
		if ( _sinceRan < 5 || _ran < 1 ) return;
		int far = (int)_ran;
		(_ran, _sinceRan) = (_ran - far, 0);
		Achieve( ["ch_marathon"], far );
	}

	void Achieve( string[] deeds, int count = 1 )
	{
		var risen = new List<Rank>();
		foreach ( var done in deeds.SelectMany( x => Career.Did( x, count ) ) ) Complete( done, risen );
		Promote( risen );
	}
}
