using Sandbox.Movement;

namespace IWEngine.ModernWarfare2;

// Watches for everything that the game has challenges for, on the host. Whoever did it keeps count on their own computer
public sealed partial class Match
{
	/// <summary>Goes with hits through something, with those of what didn't go off, and with what was stuck to someone.</summary>
	internal const string PierceTag = "mw2_pierce", DirectTag = "mw2_direct", StuckTag = "mw2_stuck", HipTag = "mw2_hip";
	const string FallTag = "fall", OwnFallTag = "mw2_fall";

	const float SafeFall = 128, DeadlyFall = 300, BaseJump = 180, DeadlyJump = 360, FullMatch = 120, LongLife = 300, Behind = 0.5f, Late = 20, CloseBy = 300, FreshStart = 5, SoonAll = 20, QuickAll = 10;
	const int Rifle = 0, Sniper = 1, Lmg = 2, Smg = 3;

	/// <summary>What a player did so far.</summary>
	sealed class Feats
	{
		// In this match
		public HashSet<Guid> Beaten = [];
		public Dictionary<Guid, int> Times = [];
		public Dictionary<string, int> Calls = [];
		public int TopKills, TopRow;
		public TimeSince SinceJoined = 0;
		// In this life
		public HashSet<Guid> BeatenNow = [];
		public Dictionary<Guid, float> BeatenAt = [];
		public HashSet<string> Weapons = [];
		public HashSet<Guid> HurtBy = [];
		public int Blades, Shields, HighKills, WeakKills, Recovered, Far, Second, Lonely;
		public bool WasHurt, LivedLong;
		public float? Top;
		/// <summary>When they got the rewards of this life.</summary>
		public List<float> Rewards = [];
		/// <summary>A gun of someone they killed, which they picked up.</summary>
		public (string Gun, Guid From) Taken;
		// At once
		public (float At, string With, int Count, int Heads) Burst;
	}

	readonly Dictionary<Guid, Feats> _feats = [];
	/// <summary>Until when someone is blind or stunned.</summary>
	readonly Dictionary<(Guid Who, bool Flash), float> _dazed = [];
	/// <summary>Who hurt someone, and whether it was with their main weapon.</summary>
	readonly Dictionary<(Guid Victim, Guid By), bool> _softened = [];
	/// <summary>Grenades that went off in someone's hand: whether it got them, and how many others.</summary>
	readonly Dictionary<Guid, (bool Self, int Others)> _inHand = [];
	/// <summary>The last kill of the match, with the challenges for having it.</summary>
	(Guid By, string[] Deeds) _final = (Guid.Empty, []);

	void ForgetDeeds()
	{
		_feats.Clear();
		_dazed.Clear();
		_softened.Clear();
		_inHand.Clear();
		_recent.Clear();
		_killedBy.Clear();
		_allKills = 0;
		_final = (Guid.Empty, []);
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
	/// <param name="payback">It was whoever killed them the last time.</param>
	void Judge( Guid by, Guid victim, DamageInfo how, bool payback, bool far )
	{
		_final = (by, []);
		if ( FeatsOf( by ) is not { } feats ) return;
		var (deeds, last) = (new List<string>(), new List<string> { "ch_theedge" });
		void did( string deed, bool really = true ) { if ( really ) deeds.Add( deed ); }
		void end( string deed, bool really = true ) { if ( really ) last.Add( deed ); }
		var weapon = how.Weapon;
		string name = NameOfWeapon( weapon ) ?? "";
		var kind = Mount?.GetGun( name );
		int sort = kind?.Weapon.Class ?? -1;
		bool melee = how.Tags.Contains( GunHit.MeleeTag ), bullet = how.Tags.Contains( "bullet" ), blast = how.Tags.Contains( "explosion" ), direct = how.Tags.Contains( DirectTag ), pierced = how.Tags.Contains( PierceTag ), stuck = how.Tags.Contains( StuckTag ), head = how.Tags.Contains( GunHit.HeadTag ), thrown = name == GunKind.ThrowingKnife;
		var (own, other) = (StateOf( by ), StateOf( victim ));
		var (here, there) = (PlaceOf( by ), PlaceOf( victim ));
		bool behind = other is { } seen && here is { } a && there is { } b && Vector3.Dot( Rotation.FromYaw( seen.Eyes.yaw ).Forward, (b - a).WithZ( 0 ).Normal ) > Behind, close = here is { } c && there is { } d && c.Distance( d ) < CloseBy;
		var support = weapon.IsValid() ? weapon.GetComponent<SupportFire>() : null;
		bool isDown = IsOut( by );

		// How many this one shot or blast has got by now
		var with = weapon.IsValid() ? weapon.Id.ToString() : name;
		feats.Burst = feats.Burst.At == Time.Now && feats.Burst.With == with ? feats.Burst with { Count = feats.Burst.Count + 1, Heads = feats.Burst.Heads + (head ? 1 : 0) } : (Time.Now, with, 1, head ? 1 : 0);
		bool two = feats.Burst.Count == 2;

		if ( support is not null )
		{
			int kills = ++support.Kills;
			// What each of them has for its kills, for the last one, and for many at once
			var (each, final) = support.Kind switch
			{
				Streak.Airdrop or Streak.MegaAirdrop or Streak.Sentry => ("heads_up", "droppincrates"),
				SentryItem => ("looknohands", "absentee"),
				Streak.Predator => ("predator", "dronekiller"),
				Streak.Airstrike => ("carpetbomber", "finishingtouch"),
				Streak.Harrier => ("yourefired", "truelies"),
				Streak.Heli => ("choppervet", "og"),
				Streak.PaveLow => ("jollygreengiant", "transformer"),
				Streak.Stealth => ("thespirit", "technokiller"),
				Streak.Gunner => ("cobracommander", "hidef"),
				Streak.Gunship => ("spectre", "deathfromabove"),
				_ => (null, null)
			};
			if ( each is not null ) did( $"ch_{each}" );
			if ( final is not null ) end( $"ch_{final}" );
			did( "ch_carpetbomb", support.Kind == Streak.Airstrike && kills == 5 );
			did( "ch_redcarpet", support.Kind == Streak.Stealth && kills == 6 );
			did( "ch_reaper", support.Kind == Streak.Predator && kills == 5 );
			did( "ch_crabmeat", kills == 10 );
			if ( support.Kind == Streak.Gunship ) TellPraise( by );
		}
		else if ( weapon.IsValid() && weapon.GetComponent<Charge>() is { } charge )
		{
			bool claymore = charge.GunName == GunKind.Claymore;
			did( claymore ? "ch_counterclaymore" : "ch_counterc4", charge.WasShot );
			did( claymore ? "ch_claymoreshot" : "ch_c4shot", !charge.WasShot );
			did( claymore ? "ch_multiclaymore" : "ch_multic4", two );
			did( "ch_returntosender", charge.WasShot && charge.Owner == victim );
			did( "ch_howthe", charge.WasPierced );
			did( "ch_dominos", charge.WasChained );
			did( "ch_clickclickboom", !claymore && isDown );
			did( claymore ? "ch_breakbank" : "ch_iamrich", payback );
		}
		else if ( weapon.IsValid() && weapon.GetComponent<Grenade>() is { } grenade )
		{
			bool frag = grenade.GunName == GunKind.Frag, semtex = grenade.GunName == GunKind.Semtex;
			if ( thrown )
			{
				did( "ch_carnie" );
				did( "ch_didyouseethat", IsDazed( by, true ) || IsDazed( by, false ) );
				did( "ch_its_personal", _softened.ContainsKey( (victim, by) ) );
				did( "ch_atm", payback );
				end( "ch_unbelievable" );
			}
			else if ( direct ) did( frag ? "ch_thinkfast" : kind?.Weapon.IsFlash == true ? "ch_thinkfastflash" : "ch_thinkfastconcussion", !semtex );
			else
			{
				did( "ch_grenadekill" );
				did( "ch_multifrag", two && frag );
				did( "ch_masterchef", grenade.WasCooked );
				did( "ch_martyr", grenade.IsLast );
				did( "ch_grouphug", two && semtex && grenade.StuckTo != Guid.Empty && AreFoes( grenade.StuckTo, by ) );
				did( "ch_resourceful", semtex && grenade.StuckTo != Guid.Empty && !AreFoes( grenade.StuckTo, by ) );
				did( "ch_bangforbuck", payback && frag );
				did( "ch_timeismoney", payback && semtex );
				did( "ch_overdraft", payback && stuck );
				end( "ch_stickman", stuck );
				if ( grenade.InHand ) TendInHand( by, grenade, false );
			}
		}
		else if ( blast )
		{
			did( "ch_ouch", direct && kind is { Lobs: true } );
			did( "ch_multirpg", two && name == "rpg_mp" );
		}
		else if ( melee && kind is { IsShield: true } )
		{
			did( "ch_shieldvet" );
			did( "ch_smasher", ++feats.Shields == 3 );
			did( "ch_backsmasher", behind );
			end( "ch_owned" );
		}
		else if ( melee )
		{
			did( "ch_knifevet" );
			did( "ch_slasher", ++feats.Blades == 3 );
			did( "ch_backstabber", behind );
			did( "ch_neverforget", behind && feats.HurtBy.Contains( victim ) );
			did( "ch_extendedmelee_pro", Has( by, Perks.Commando ) );
			did( "ch_survivor", PlayerOf( by ) is { } empty && BagOf( empty )?.Items.OfType<Gun>().All( x => x.Clip1 <= 0 && SpareAmmo( empty, x ) <= 0 ) == true );
		}
		if ( !melee ) feats.Blades = 0;

		if ( bullet && support is null )
		{
			did( "ch_xrayvision", pierced );
			did( "ch_stealth", kind?.Weapon.Silenced == true );
			did( "ch_expert_assault", head && sort == Rifle );
			did( "ch_expert_smg", head && sort == Smg );
			did( "ch_expert_lmg", head && sort == Lmg );
			did( "ch_ghillie", sort == Sniper && !_softened.ContainsKey( (victim, by) ) );
			did( "ch_collateraldamage", sort == Sniper && two );
			did( "ch_allpro", feats.Burst.Heads == 2 );
			did( "ch_airborne", own is { InAir: true } && ++feats.HighKills == 2 );
			did( "ch_fastswap", kind?.Weapon.IsPistol == true && _softened.GetValueOrDefault( (victim, by) ) );
			did( "ch_cruelty", feats.Taken.From == victim && feats.Taken.Gun == name );
			did( "ch_bulletaccuracy_pro", Has( by, Perks.SteadyAim ) && own is { Aims: false } );
			did( "ch_colorofmoney", payback && head );
			did( "ch_nbk", far && ++feats.Far == 3 );
		}
		if ( bullet || melee )
		{
			did( "ch_crouchshot", own is { Stance: Stance.Crouched } );
			did( "ch_proneshot", own is { Stance: Stance.Prone } );
		}

		// What the perks have to do to get better
		did( "ch_sleightofhand_pro", Has( by, Perks.SleightOfHand ) );
		did( "ch_bling_pro", Has( by, Perks.Bling ) && kind?.Parts.Extras.Length > 1 );
		did( "ch_onemanarmy_pro", Has( by, Perks.OneManArmy ) );
		did( "ch_stoppingpower_pro", bullet && Has( by, Perks.StoppingPower ) );
		did( "ch_dangerclose_pro", blast && support is null && Has( by, Perks.DangerClose ) );
		did( "ch_scrambler_pro", close && Has( by, Perks.Scrambler ) );
		did( "ch_deadsilence_pro", close && Has( by, Perks.Ninja ) );

		if ( isDown )
		{
			did( "ch_laststandvet" );
			did( "ch_laststand_pro" );
			did( "ch_robinhood", payback );
			end( "ch_lastresort" );
		}
		end( "ch_moneyshot", payback );
		did( "ch_hardlanding", other is { InAir: true } );
		did( "ch_flashbangvet", IsDazed( victim, true ) );
		did( "ch_concussionvet", IsDazed( victim, false ) );
		did( "ch_blindfire", IsDazed( by, true ) );
		did( "ch_slowbutsure", IsDazed( by, false ) );
		did( "ch_avenger", IsTeams && RecentOf( victim ) is { SinceKill.Relative: < JustNow } dead && dead.Victim != by );
		did( "ch_no", PlayerOf( victim ) is { } cook && BagOf( cook )?.ActiveItem is Throwable { IsBusy: true, GunName: GunKind.Frag } );
		if ( _entries.TryGetValue( by, out var entry ) ) did( "ch_jackinthebox", entry.FromMark && entry.SinceBody < FreshStart );
		if ( _entries.TryGetValue( victim, out var late ) ) did( "ch_tacticaldeletion", late.FromMark );
		if ( PlayerOf( by ) is { } player && PlayerHealth.Of( player ) is { Now: > 0, Most: > 0 } health && health.Now / health.Most < Reddens ) did( "ch_thebrink", ++feats.WeakKills == 3 );
		else feats.WeakKills = 0;
		feats.Weapons.Add( kind?.Parts.Gun ?? name );
		did( "ch_renaissance", feats.BeatenNow.Append( victim ).Distinct().Count() >= 3 && feats.Weapons.Count == 3 );
		did( "ch_sidekick", kind is not null && GunKind.SideChoices.Contains( $"{kind.Parts.Gun}_mp" ) && ++feats.Second == 3 );

		int streak = _streaks.GetValueOrDefault( by ) + 1;
		did( "ch_fearless", streak == 10 );
		did( "ch_theloner", streak == 10 && Kits.GetValueOrDefault( by ) is { } text && Kit.Read( text ).StreakList.All( x => Streak.Get( x ) is null ) );
		did( "ch_rival", (feats.Times[victim] = feats.Times.GetValueOrDefault( victim ) + 1) == 5 );
		did( "ch_enemyofthestate", IsTeams && IsLastOf( by ) && ++feats.Lonely == 3 );

		var enemies = Everyone().Where( x => x.Id != by && (!IsTeams || x.Team != TeamOf( by )) ).ToArray();
		bool isTop = enemies.Length > 1 && enemies.MaxBy( x => x.Score ) is { Score: > 0 } top && top.Id == victim;
		feats.TopRow = isTop ? feats.TopRow + 1 : 0;
		if ( isTop )
		{
			did( "ch_countermvp", ++feats.TopKills == 10 );
			did( "ch_thebiggertheyare", feats.TopRow == 3 );
			did( "ch_thehardertheyfall", feats.TopRow == 5 );
		}
		feats.BeatenAt[victim] = Time.Now;
		if ( IsTeams && enemies.Length >= 4 )
		{
			did( "ch_tangodown", feats.Beaten.Add( victim ) && enemies.All( x => feats.Beaten.Contains( x.Id ) ) );
			did( "ch_extremecruelty", feats.BeatenNow.Add( victim ) && enemies.All( x => feats.BeatenNow.Contains( x.Id ) ) );
			if ( enemies.All( x => feats.BeatenAt.TryGetValue( x.Id, out float when ) && Time.Now - when < QuickAll ) )
			{
				did( "ch_omnicide" );
				feats.BeatenAt.Clear();
			}
		}
		else feats.BeatenNow.Add( victim );
		_final = (by, last.ToArray());
		Did( by, deeds.ToArray() );
	}

	/// <summary>Nobody else on their side lives.</summary>
	bool IsLastOf( Guid who ) => Everyone().Count( x => x.Team == TeamOf( who ) ) > 1 && Places().Where( x => TeamOf( x.Id ) == TeamOf( who ) ).All( x => x.Id == who );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellPraise( Guid who )
	{
		if ( who == MyId && Current?._remote is Gunship plane ) plane.Praise();
	}

	/// <summary>Someone got one of their rewards.</summary>
	void JudgeStreak( Guid who, int streak, string[] picked )
	{
		int less = Has( who, Perks.Hardline ) ? 1 : 0;
		if ( FeatsOf( who ) is not { } feats || picked.All( x => Streak.Get( x )?.Kills - less != streak ) ) return;
		feats.Rewards.Add( Time.Now );
		if ( less > 0 ) Did( who, "ch_hardline_pro" );
		if ( picked.Length == Streak.Slots && feats.Rewards.Count == Streak.Slots && feats.Rewards[^1] - feats.Rewards[0] < SoonAll ) Did( who, "ch_wargasm" );
		if ( feats.Rewards.Count == Streak.Slots && picked.Select( x => Streak.Get( x )?.Kills ?? 0 ).Order().SequenceEqual( [7, 8, 9] ) ) Did( who, "ch_6fears7" );
	}

	Vector3? PlaceOf( Guid who ) => _bots.TryGetValue( who, out var bot ) && bot.Soldier.IsValid() ? bot.Soldier.WorldPosition : PlayerOf( who )?.WorldPosition;

	/// <summary>Someone died, however that came.</summary>
	void Bury( Guid victim, Guid by, DamageInfo how )
	{
		foreach ( var one in _softened.Keys.Where( x => x.Victim == victim ).ToArray() ) _softened.Remove( one );
		if ( victim == by && how.Weapon.IsValid() && how.Weapon.GetComponent<Grenade>() is { InHand: true } grenade ) TendInHand( victim, grenade, true );
		if ( FeatsOf( victim ) is not { } feats ) return;
		if ( how.Tags.Contains( FallTag ) && feats.Top - PlaceOf( victim )?.z >= DeadlyJump ) Did( victim, "ch_goodbye" );
		// Only what counts for the whole match stays
		_feats[victim] = new() { Beaten = feats.Beaten, Times = feats.Times, Calls = feats.Calls, TopKills = feats.TopKills, TopRow = feats.TopRow, SinceJoined = feats.SinceJoined };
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
		RecentOf( by ).Hurt[victim] = Time.Now;
		if ( FeatsOf( victim ) is { } feats )
		{
			feats.WasHurt = true;
			feats.HurtBy.Add( by );
			if ( how.Tags.Contains( "explosion" ) && Shields.ContainsKey( victim ) ) Did( victim, "ch_masterblaster" );
			if ( Has( victim, Perks.Painkiller ) && how.Damage >= FullHealth ) Did( victim, "ch_thenumb" );
		}
		_softened[(victim, by)] = _softened.GetValueOrDefault( (victim, by) ) || how.Tags.Contains( "bullet" ) && how.Weapon.IsValid() && how.Weapon.GetComponent<Gun>() is { Kind.Weapon.IsPistol: false };
	}

	/// <summary>All wounds have closed.</summary>
	void Recovered( Guid who )
	{
		if ( FeatsOf( who ) is not { WasHurt: true } feats ) return;
		feats.WasHurt = false;
		if ( ++feats.Recovered == 5 ) Did( who, "ch_invincible" );
	}

	/// <summary>Someone called for help.</summary>
	void Called( Guid who, string kind )
	{
		if ( FeatsOf( who ) is not { } feats || kind == SentryItem ) return;
		int count( string what ) => feats.Calls[what] = feats.Calls.GetValueOrDefault( what ) + 1;
		var deeds = new List<string> { kind switch { Streak.Sentry => "ch_sentry", Streak.Harrier => "ch_harrier_strike", _ => $"ch_{kind}" } };
		switch ( kind )
		{
			case Streak.Uav or Streak.CounterUav:
				deeds.Add( "ch_uavs" );
				if ( kind == Streak.Uav && count( kind ) == 3 ) deeds.Add( "ch_nosecrets" );
				if ( kind == Streak.CounterUav && Scene.GetAllComponents<SpyPlane>().Any( x => !x.Jams && AreFoes( x.Owner, who ) ) && count( kind ) == 3 ) deeds.Add( "ch_sunblock" );
				break;
			case Streak.Airstrike or Streak.Harrier or Streak.Stealth:
				deeds.Add( "ch_airstrikes" );
				if ( count( "strike" ) == 2 ) deeds.Add( "ch_afterburner" );
				break;
			case Streak.Heli or Streak.PaveLow or Streak.Gunner:
				deeds.Add( "ch_helicopters" );
				if ( count( "heli" ) == 2 ) deeds.Add( "ch_airsuperiority" );
				break;
			case Streak.Airdrop or Streak.Sentry or Streak.MegaAirdrop:
				deeds.AddRange( Enumerable.Repeat( "ch_airdrops", kind == Streak.MegaAirdrop ? 4 : 1 ) );
				break;
		}
		Did( who, deeds.ToArray() );
	}

	internal void BrokeCharge( Guid by )
	{
		Did( by, "ch_backdraft" );
		if ( Has( by, Perks.BombSquad ) ) Did( by, "ch_detectexplosives_pro" );
	}
	internal void BrokeMark( Guid by )
	{
		Did( by, "ch_darkbringer" );
		BrokeCharge( by );
	}
	/// <summary>A grenade sticks to an enemy.</summary>
	internal void Stuck( Guid by, Guid victim )
	{
		if ( !AreFoes( by, victim ) || by == Guid.Empty || victim == Guid.Empty ) return;
		Did( by, "ch_bullseye" );
		if ( !Bots.ContainsKey( by ) ) TellSplash( by, "STUCK_SEMTEX", 0 );
		TellTaken( victim, by, "SPLASHES_SEMTEX_STUCK" );
	}
	/// <summary>A riot shield took something for whoever holds it.</summary>
	internal void Blocked( Guid who, float damage, bool blast )
	{
		if ( FeatsOf( who ) is null ) return;
		TellBlocked( who, (int)damage, blast );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellBlocked( Guid who, int damage, bool blast )
	{
		if ( who != MyId || Current is not { } match ) return;
		match.Achieve( ["ch_shield_damage"], Math.Max( 1, damage ) );
		match.Achieve( [blast ? "ch_shield_explosive" : "ch_shield_bullet"] );
	}

	/// <summary>Someone took a gun from the ground.</summary>
	void Took( Guid who, Loot loot )
	{
		if ( FeatsOf( who ) is { } feats ) feats.Taken = loot.From != Guid.Empty && feats.Times.ContainsKey( loot.From ) ? (loot.Thing, loot.From) : default;
	}

	/// <summary>What a fall does to someone, by how far it was.</summary>
	static void Land( PlayerController player, float drop )
	{
		if ( drop <= SafeFall || player.Mode is MoveModeSwim or MoveModeLadder || Has( player, Perks.NoFall ) ) return;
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
					if ( drop >= BaseJump && BodyOf( id, true ) is not null ) Did( id, "ch_basejump" );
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
		if ( _ends ) return;
		Did( _final.By, _final.Deeds );
		var all = Everyone().OrderByDescending( x => x.Score ).ToArray();
		foreach ( var one in all.Where( x => !x.IsBot ) )
		{
			var deeds = new List<string>();
			bool best = all.Length > 1 && one.Score > 0 && one.Score == all[0].Score, wins = IsTeams && (int)one.Team == WinnerTeam;
			if ( !IsTeams && all.Length > 3 && one.Score > 0 && all.Count( x => x.Score > one.Score ) < 3 ) deeds.Add( "ch_victor_dm" );
			if ( Played == MatchMode.TeamDeathmatch )
			{
				if ( wins ) deeds.Add( Hardcore ? "ch_teamplayer_hc" : "ch_teamplayer" );
				if ( best && !Hardcore ) deeds.Add( "ch_mvp_tdm" );
				if ( best && wins && Hardcore ) deeds.Add( "ch_mvp_thc" );
			}
			if ( wins && Played == MatchMode.SearchAndDestroy ) deeds.Add( "ch_victor_sd" );
			if ( wins && Played == MatchMode.Sabotage ) deeds.Add( "ch_victor_sab" );
			bool whole = _sinceBegin >= FullMatch && FeatsOf( one.Id )?.SinceJoined > _sinceBegin - Late;
			if ( whole && one.Deaths == 0 ) deeds.Add( "ch_flawless" );
			if ( whole && one.Kills >= 5 * Math.Max( 1, one.Deaths ) ) deeds.Add( "ch_starplayer" );
			Did( one.Id, deeds.ToArray() );
		}
	}

	// On the player's own computer

	float _ran;
	RealTimeSince _sinceRan = 0;

	/// <summary>Keep count of how far the player sprints. The game's challenges count in feet.</summary>
	void TendRun()
	{
		if ( Phase != MatchPhase.Play || Me is not { } me ) return;
		if ( me.IsOnGround && me.Velocity.WithZ( 0 ).Length is var speed && speed > SoldierMove.SprintsFrom ) _ran += speed * Time.Delta / 12;
		if ( _sinceRan < 5 || _ran < 1 ) return;
		int far = (int)_ran;
		(_ran, _sinceRan) = (_ran - far, 0);
		if ( Has( MyId, Perks.Marathon ) ) Achieve( ["ch_marathon_pro"], far );
		if ( Has( MyId, Perks.Lightweight ) ) Achieve( ["ch_lightweight_pro"], far );
	}

	internal void Achieve( string[] deeds, int count = 1 )
	{
		var risen = new List<Rank>();
		foreach ( var done in deeds.SelectMany( x => Career.Did( x, count ) ) ) Complete( done, risen );
		Promote( risen );
	}
}
