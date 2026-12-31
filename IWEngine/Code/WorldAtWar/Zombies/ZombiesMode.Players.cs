namespace IWEngine.WorldAtWar;

// Points, perks, power-ups and health
public sealed partial class ZombiesMode
{
	const int FirstPoints = 500, HitPoints = 10, KillPoints = 50, KnifeBonus = 80, TorsoBonus = 10, NeckBonus = 20, HeadBonus = 50, BurnBonus = 10, NukePoints = 400, CarpenterPoints = 200;
	/// <summary>The one who gets back up is safe for a moment.</summary>
	const float SafeTime = 2;
	/// <summary>Wounds heal by themselves after a while, which takes longer for the badly hurt.</summary>
	/// <summary>What happens this close to someone comes from nowhere.</summary>
	const float NoWay = 8;
	const float HealDelay = 2.4f, LongHealDelay = 5, BadlyHurt = 0.2f, HealTime = 1;

	const int DropsPerRound = 4, FirstDropPoints = 2000;
	const float DropChance = 0.02f, DropGrowth = 1.14f, PowerTime = 30;
	/// <summary>Anything that hurts this much isn't part of the game, like the console command to kill yourself.</summary>
	const float Certain = 1e6f;

	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Points { get; set; } = new();
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Owned { get; set; } = new();
	[Sync( SyncFlags.FromHost )] TimeUntil InstaKillEnds { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil DoublePointsEnds { get; set; }

	/// <summary>What only the host needs to know about someone.</summary>
	sealed class Health
	{
		public TimeSince SinceHurt = 10;
		public TimeUntil Safe = 0;
		public bool Bad, Armed;
		/// <summary>Seconds left on the ground, how far a helper is and what going down cost.</summary>
		public float Left, Help;
		public int Lost;
		/// <summary>Gets up without help, and how often that has happened in this game.</summary>
		public bool GetsUp;
		public int SelfRevives;
		public TimeSince Tended;
		/// <summary>The one for on the ground.</summary>
		public Gun Pistol;
		public GameObject Body;
		/// <summary>Until the bottle is empty.</summary>
		public TimeUntil Drunk;
		public TimeSince SinceBody = 10, SinceArmed = 0;
		public Gun Held;
		public readonly List<Gun> Guns = [];
	}

	readonly Dictionary<Guid, Health> _health = [];
	int _earned, _dropsLeft;
	float _nextDrop = FirstDropPoints, _dropStep = FirstDropPoints;

	static Guid IdOf( PlayerController player ) => player.Network.OwnerId;
	Health HealthOf( PlayerController player ) => _health.TryGetValue( IdOf( player ), out var health ) ? health : _health[IdOf( player )] = new();

	internal static bool Has( PlayerController player, Perk perk ) => player.IsValid() && Current is { } mode && ((Perk)mode.Owned.GetValueOrDefault( IdOf( player ) )).HasFlag( perk );
	bool InstaKill => Phase == RoundPhase.Fight && InstaKillEnds > 0;
	bool DoublePoints => IsPlaying && DoublePointsEnds > 0;

	bool _doubled;
	SoundHandle _killHum, _pointsHum;

	/// <summary>Everyone hears which power-ups still work.</summary>
	void HumPowers()
	{
		if ( Application.IsDedicatedServer ) return;
		Hum( ref _killHum, InstaKill, "insta_kill_loop" );
		Hum( ref _pointsHum, DoublePoints, "double_point_loop" );
	}

	static void Hum( ref SoundHandle hum, bool wanted, string sound )
	{
		if ( wanted == hum is not null ) return;
		hum?.Stop( 0.5f );
		hum = wanted ? Mount?.Sounds?.StartFlat( sound ) : null;
	}

	public override void Dispose()
	{
		_killHum?.Stop();
		_pointsHum?.Stop();
		_song?.Stop();
		_tune?.Stop();
		base.Dispose();
	}

	bool IsSafe( PlayerController player ) => _health.TryGetValue( IdOf( player ), out var health ) && health.Safe > 0;

	/// <summary>Start everyone over.</summary>
	void Forget()
	{
		ForgetDowns();
		foreach ( var player in Alive( Scene ) ) Lose( player );
		Points.Clear();
		Owned.Clear();
		ClearDrinks();
		_health.Clear();
		_found.Clear();
		ForgetCounts();
		InstaKillEnds = DoublePointsEnds = 0;
		_earned = 0;
		_nextDrop = _dropStep = FirstDropPoints;
	}

	/// <summary>Someone's perks are gone.</summary>
	void Lose( PlayerController player )
	{
		Owned.Remove( IdOf( player ) );
		if ( PlayerHealth.Of( player ) is { } health && health.Most == Perks.JuggernogHealth ) health.SetMost( Perks.NormalHealth );
	}

	const int CoinPoints = 25;
	const float CoinReach = 48, CoinHeight = 110;
	readonly HashSet<int> _found = [];

	/// <summary>Those who lie down in front of a machine find what others dropped, once.</summary>
	void FindCoins( PlayerController player )
	{
		if ( Map?.Layout is not { Coins: { Length: > 0 } coins } || player.GetComponent<SprintMove>() is not { Stance: Stance.Prone } ) return;
		for ( int i = 0; i < coins.Length; i++ )
		{
			var way = coins[i] - player.WorldPosition;
			if ( way.WithZ( 0 ).Length > CoinReach || MathF.Abs( way.z ) > CoinHeight || !_found.Add( i ) ) continue;
			Points[IdOf( player )] = Points.GetValueOrDefault( IdOf( player ) ) + CoinPoints;
			AnnounceAt( Mount?.Sounds?.FirstOf( "purchase", "cha_ching" ) ?? "purchase", player.WorldPosition );
		}
	}

	/// <summary>Heal the wounded, and take the perks of those who died.</summary>
	void TendPlayers()
	{
		if ( _doubled && IsPlaying && !DoublePoints ) Announce( "points_loop_off" );
		_doubled = DoublePoints;
		if ( Phase == RoundPhase.Off )
		{
			Restore();
			if ( Owned.Count == 0 ) return;
		}
		foreach ( var player in Alive( Scene ) )
		{
			var state = HealthOf( player );
			if ( state.Body != player.GameObject )
			{
				// Back from the dead
				if ( state.Body is not null )
				{
					Owned.Remove( IdOf( player ) );
					state.SinceBody = 0;
				}
				state.Body = player.GameObject;
				state.Armed = false;
			}
			if ( !IsPlaying || IsDown( player ) ) continue;
			if ( !Points.ContainsKey( IdOf( player ) ) ) Points[IdOf( player )] = FirstPoints;
			FindCoins( player );
			if ( !state.Armed && state.SinceBody > LoadoutTime )
			{
				Arm( player, state );
				state.SinceArmed = 0;
			}
			if ( ClassicRules && state.Armed ) Tidy( player, state );
			if ( PlayerHealth.Of( player ) is not { } health || health.Now >= health.Most ) continue;
			if ( state.SinceHurt > (state.Bad ? LongHealDelay : HealDelay) ) health.SetNow( MathF.Min( health.Most, health.Now + health.Most * Time.Delta / HealTime ) );
		}
	}

	static PlayerController PlayerFrom( GameObject thing ) => thing.IsValid() ? thing.Root.GetComponentInChildren<PlayerController>() : null;

	void Component.IDamageable.IEvents.OnDamaging( Component.IDamageable.DamageEvent e )
	{
		if ( HeadshotsOnly && IsPlaying && e.DamageInfo.Damage < Certain && PlayerFrom( e.DamageInfo.Attacker ).IsValid() && e.Victim.IsValid() && e.Victim.GetComponentInParent<WarZombie>().IsValid()
			&& !e.DamageInfo.Tags.Contains( GunHit.HeadTag ) && !e.DamageInfo.Tags.Contains( "explosion" ) && !e.DamageInfo.Tags.Contains( WarZombie.BleedTag ) )
		{
			e.Cancelled = true;
			return;
		}
		if ( PlayerFrom( e.Victim ) is { } player && (IsSafe( player ) || IsDown( player )) && e.DamageInfo.Damage < Certain ) e.Cancelled = true;
		if ( InstaKill && e.Victim.IsValid() && e.Victim.GetComponentInParent<WarZombie>() is { } zombie && PlayerFrom( e.DamageInfo.Attacker ).IsValid() ) e.AcceptedDamage = MathF.Max( e.AcceptedDamage, zombie.Health + 1 );
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !IsPlaying || PlayerFrom( e.Victim ) is not { } player ) return;
		var state = HealthOf( player );
		state.SinceHurt = 0;
		if ( e.DamageInfo.Attacker.IsValid() && e.DamageInfo.Attacker.GetComponentInParent<WarZombie>() is { } biter ) biter.Bitten = IdOf( player );
		if ( e.DamageInfo.Origin is var from && from != Vector3.Zero && from.WithZ( 0 ).Distance( player.WorldPosition.WithZ( 0 ) ) > NoWay ) ShowHit( player, from );
		state.Bad = PlayerHealth.Of( player ) is { } health && health.Now <= health.Most * BadlyHurt;
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e )
	{
		if ( !IsPlaying || PlayerFrom( e.Victim ) is not { } player ) return;
		if ( !Restricts )
		{
			Count( Downs, player );
			return;
		}
		if ( !IsDown( player ) ) GoDown( player );
		e.Cancelled = true;
	}

	/// <summary>A zombie got hurt, or worse.</summary>
	internal void Score( WarZombie zombie, GameObject source, TagSet how, bool killed, GameObject weapon = null )
	{
		if ( !IsPlaying || PlayerFrom( source ) is not { } player ) return;
		bool cut = how.Has( "slash" ), head = how.Has( GunHit.HeadTag );
		Pay( player, killed ? KillPoints + (cut ? KnifeBonus : head ? HeadBonus : how.Has( GunHit.NeckTag ) ? NeckBonus : how.Has( GunHit.TorsoTag ) ? TorsoBonus : how.Has( "burn" ) ? BurnBonus : 0) : HitPoints );
		if ( !killed ) return;
		Count( Kills, player );
		if ( head && !cut ) Count( Headshots, player );
		TalkAboutKill( player, zombie, how, weapon );
		// Only the last hound of a round leaves something
		if ( !zombie.IsHound ) MaybeDrop( zombie.WorldPosition );
	}

	void Pay( PlayerController player, int amount )
	{
		amount *= DoublePoints ? 2 : 1;
		Points[IdOf( player )] = Points.GetValueOrDefault( IdOf( player ) ) + amount;
		_earned += amount;
	}

	/// <summary>Now and then by luck, and for sure when everyone together has earned enough.</summary>
	void MaybeDrop( Vector3 position )
	{
		if ( !HasMagic || _dropsLeft <= 0 || Phase != RoundPhase.Fight ) return;
		if ( _earned >= _nextDrop )
		{
			_dropStep *= DropGrowth;
			_nextDrop = _earned + _dropStep;
		}
		else if ( Game.Random.Float() > DropChance ) return;
		// Nobody could get it outside
		if ( Scene.GetAllComponents<BarredWindow>().Any( x => x.IsNearOutside( position ) ) ) return;
		_dropsLeft--;
		PowerUp.Drop( Scene, position, Game.Random.FromArray( Enum.GetValues<PowerUpKind>().Where( x => x != PowerUpKind.Carpenter || Breed == "factory" && BrokenWindows >= CarpenterWindows ).ToArray() ) );
	}

	internal void Take( PowerUpKind kind, PlayerController taker )
	{
		TalkAboutPower( taker, kind );
		Announce( "powerup_grabbed" );
		switch ( kind )
		{
			case PowerUpKind.MaxAmmo:
				Announce( "full_ammo" );
				foreach ( var player in Alive( Scene ) )
					foreach ( var item in BagOf( player )?.Items.OfType<Held>().ToArray() ?? [] ) Refill( player, item );
				break;
			case PowerUpKind.InstaKill:
				Announce( "insta_kill" );
				InstaKillEnds = PowerTime;
				break;
			case PowerUpKind.DoublePoints:
				DoublePointsEnds = PowerTime;
				break;
			case PowerUpKind.Carpenter:
				Announce( "carp_end" );
				Boards.Clear();
				foreach ( var player in Alive( Scene ) ) Pay( player, CarpenterPoints );
				break;
			case PowerUpKind.Nuke:
				Announce( "nuke_flash" );
				ShowNuke();
				foreach ( var hunter in _horde.ToArray() ) if ( hunter.Zombie.IsValid() ) hunter.Zombie.Perish();
				foreach ( var player in Alive( Scene ) ) Pay( player, NukePoints );
				break;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShowNuke()
	{
		if ( Current is { } mode ) mode._sinceNuke = 0;
	}

	RealTimeSince _sinceNuke = 100;

	/// <summary>What a perk machine or the Pack-a-Punch has for someone.</summary>
	internal (string Title, int Cost, string Problem)? OfferPerk( PlayerController player, Perk perk )
	{
		if ( !HasMagic && Phase != RoundPhase.Off || IsDrinking( player ) ) return null;
		bool alone = perk == Perk.QuickRevive && IsAloneRevive;
		string problem = !HasPowerFor( perk ) && Phase != RoundPhase.Off ? "You must turn on the power first" : null;
		if ( perk != Perk.None )
		{
			// Nobody gets told about what they have
			if ( Has( player, perk ) ) return null;
			if ( alone && Phase != RoundPhase.Off && HealthOf( player ).SelfRevives >= MostSelfRevives ) problem = "Quick Revive is used up";
			return (Perks.TitleOf( perk ), alone ? AloneReviveCost : Perks.CostOf( perk ), problem);
		}
		if ( !IsPackOpen ) return null;
		return OfferPack( player, problem );
	}

	/// <summary>Quick Revive works from the start for those who are alone.</summary>
	internal bool HasPowerFor( Perk perk ) => HasPower || perk == Perk.QuickRevive && IsPlaying && IsAloneRevive;

	internal bool SellPerk( PlayerController player, Perk perk )
	{
		if ( perk == Perk.None ) return UsePack( player );
		StartDrinking( player, (int)perk );
		return true;
	}
}
