namespace BlackOps2;

// Points, perks and health
public sealed partial class ZombiesMode
{
	const int FirstPoints = 500, HitPoints = 10, KillPoints = 50, KnifeBonus = 80, TorsoBonus = 10, NeckBonus = 20, HeadBonus = 50, NukePoints = 400;
	/// <summary>The one who gets back up is safe for a moment, but only this many times.</summary>
	const float SafeTime = 3;
	const int MostRevives = 3, SharedReviveCost = 1500;
	/// <summary>Wounds heal by themselves after a while, which takes longer for the badly hurt.</summary>
	const float HealDelay = 2.4f, LongHealDelay = 5, BadlyHurt = 0.2f, HealTime = 1;

	const int DropsPerRound = 4, FirstDropPoints = 2000;
	const float DropChance = 0.02f, DropGrowth = 1.14f, PowerTime = 30;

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
		/// <summary>Someone who plays alone gets up by themselves.</summary>
		public bool GetsUp;
		/// <summary>Seconds left on the ground, how far a helper is and what going down cost.</summary>
		public float Left, Help;
		public int Lost;
		public TimeSince Tended;
		/// <summary>The one for on the ground.</summary>
		public Gun Pistol;
		public TimeUntil Drunk;
		/// <summary>How often the perk brought them back outside of last stands.</summary>
		public int Revives;
		public GameObject Body;
		public TimeSince SinceFlop = 10, SinceSpark = 100;
		public int Sparks;
		/// <summary>What waits under their tombstone, and where to put that once they are back.</summary>
		public Gear Grave;
		public Vector3? GravePlace;
		/// <summary>Someone who plays alone comes back by themselves to look for their tombstone.</summary>
		public bool Haunts;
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
	internal bool InstaKill => Phase == RoundPhase.Fight && InstaKillEnds > 0;
	bool DoublePoints => Phase is RoundPhase.Fight or RoundPhase.Break && DoublePointsEnds > 0;
	internal bool IsPlaying => Phase is RoundPhase.Fight or RoundPhase.Break;

	bool IsSafe( PlayerController player ) => _health.TryGetValue( IdOf( player ), out var health ) && health.Safe > 0;

	/// <summary>Start everyone over.</summary>
	void Forget()
	{
		ForgetDowns();
		ForgetLeftovers();
		ForgetGhosts();
		foreach ( var player in Alive( Scene ) ) Lose( player );
		Points.Clear();
		Owned.Clear();
		Blades.Clear();
		ForgetGrenades();
		_health.Clear();
		ForgetCounts();
		InstaKillEnds = DoublePointsEnds = 0;
		_earned = 0;
		_nextDrop = _dropStep = FirstDropPoints;
	}

	void Lose( PlayerController player )
	{
		Owned.Remove( IdOf( player ) );
		if ( PlayerHealth.Of( player ) is { } health && health.Most == Perks.JuggernogHealth ) health.SetMost( Perks.NormalHealth );
	}

	/// <summary>Heal the wounded, and take the perks of those who died.</summary>
	void TendPlayers()
	{
		if ( Phase == RoundPhase.Off ) Restore();
		if ( Phase == RoundPhase.Off && Owned.Count + Blades.Count + Lethals.Count + Monkeys.Count == 0 ) return;
		foreach ( var player in Alive( Scene ) )
		{
			var state = HealthOf( player );
			if ( state.Body != player.GameObject )
			{
				// Back from the dead
				if ( state.Body is not null )
				{
					Owned.Remove( IdOf( player ) );
					Blades.Remove( IdOf( player ) );
					LoseGrenades( IdOf( player ) );
					state.SinceBody = 0;
					EndHalf( IdOf( player ) );
					if ( state.GravePlace is { } grave && state.Grave is not null ) Bury( player, grave );
					state.GravePlace = null;
				}
				state.Body = player.GameObject;
				state.Armed = false;
			}
			if ( !IsPlaying || IsDown( player ) ) continue;
			if ( !Points.ContainsKey( IdOf( player ) ) ) Points[IdOf( player )] = FirstPoints;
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
		if ( HeadshotsOnly && IsPlaying && e.DamageInfo.Damage < Certain && PlayerFrom( e.DamageInfo.Attacker ).IsValid() && e.Victim.IsValid() && e.Victim.GetComponentInParent<Zombie>().IsValid()
			&& !e.DamageInfo.Tags.Contains( GunHit.HeadTag ) && !e.DamageInfo.Tags.Contains( Gun.HeadshotTag ) && !e.DamageInfo.Tags.Contains( "explosion" ) ) e.Cancelled = true;
		if ( PlayerFrom( e.Victim ) is { } player && (IsSafe( player ) || IsAway( player ) || IsDown( player ) || Shrugs( player, e.DamageInfo ) || Networking.IsHost && Covers( player, e.DamageInfo )) && e.DamageInfo.Damage < Certain ) e.Cancelled = true;
		if ( e.DamageInfo.Damage >= Certain || !Uses( Cheat.God ) && !Uses( Cheat.DemiGod ) || !IsMine( PlayerFrom( e.Victim ) ) ) return;
		if ( Uses( Cheat.God ) ) e.Cancelled = true;
		// Hurts, but never all the way
		else if ( PlayerHealth.Of( PlayerFrom( e.Victim ) ) is { } health ) e.AcceptedDamage = Math.Clamp( e.AcceptedDamage, 0, MathF.Max( 0, health.Now - 1 ) );
	}

	void Component.IDamageable.IEvents.OnDamaged( Component.IDamageable.DamageEvent e )
	{
		if ( !IsPlaying || PlayerFrom( e.Victim ) is not { } player ) return;
		var state = HealthOf( player );
		state.SinceHurt = 0;
		state.Bad = PlayerHealth.Of( player ) is { } health && health.Now <= health.Most * BadlyHurt;
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent e )
	{
		if ( PlayerFrom( e.Victim ) is not { } player ) return;
		if ( IsPlaying && Restricts )
		{
			if ( IsDown( player ) ) return;
			Fall( player );
			e.Cancelled = true;
			return;
		}
		var state = HealthOf( player );
		if ( Has( player, Perk.WhosWho ) && e.DamageInfo.Damage < Certain )
		{
			Split( player );
			e.Cancelled = true;
			return;
		}
		if ( IsPlaying ) Count( Downs, player );
		if ( !Has( player, Perk.QuickRevive ) || IsPlaying && state.Revives >= MostRevives )
		{
			if ( Has( player, Perk.Tombstone ) ) (state.Grave, state.GravePlace) = (Save( player ), player.WorldPosition);
			return;
		}
		if ( IsPlaying ) Count( Revives, player );
		state.Revives++;
		state.Safe = SafeTime;
		state.SinceHurt = 0;
		Lose( player );
		e.Cancelled = true;
		PlayerHealth.Of( player )?.SetNow( Perks.NormalHealth );
		Announce( "chr_revive_gasp" );
	}

	/// <summary>A zombie got hurt, or worse.</summary>
	internal void Score( Zombie zombie, GameObject source, TagSet how, bool killed )
	{
		if ( killed && PlayerFrom( source ) is { } killer ) LeaveSomething( killer, zombie.WorldPosition );
		if ( !IsPlaying ) return;
		if ( PlayerFrom( source ) is { } player )
		{
			Pay( player, killed ? KillPoints + (how.Has( GunHit.KnifeTag ) ? KnifeBonus : how.Has( GunHit.HeadTag ) ? HeadBonus : how.Has( GunHit.NeckTag ) ? NeckBonus : how.Has( GunHit.TorsoTag ) ? TorsoBonus : 0) : HitPoints );
			if ( !killed ) return;
			Count( Kills, player );
			if ( how.Has( GunHit.HeadTag ) && !how.Has( GunHit.KnifeTag ) ) Count( Headshots, player );
			MaybeDrop( zombie.WorldPosition );
		}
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
		_dropsLeft--;
		PowerUp.Drop( Scene, position, Game.Random.FromArray( Enum.GetValues<PowerUpKind>().Where( x => x != PowerUpKind.Carpenter || BrokenWindows >= CarpenterWindows ).ToArray() ) );
	}

	internal void Take( PowerUpKind kind )
	{
		Announce( "zmb_powerup_grabbed" );
		Announce( kind switch { PowerUpKind.MaxAmmo => "zmb_vox_ann_maxammo", PowerUpKind.InstaKill => "zmb_vox_ann_instakill", PowerUpKind.DoublePoints => "zmb_vox_ann_doublepoints", PowerUpKind.Carpenter => "zmb_vox_ann_carpenter", _ => "zmb_vox_ann_nuke" } );
		switch ( kind )
		{
			case PowerUpKind.MaxAmmo:
				foreach ( var player in Alive( Scene ) )
				{
					foreach ( var gun in GunsOf( player ) ) Refill( player, gun );
					RefillGrenades( player );
				}
				break;
			case PowerUpKind.InstaKill:
				InstaKillEnds = PowerTime;
				break;
			case PowerUpKind.DoublePoints:
				DoublePointsEnds = PowerTime;
				break;
			case PowerUpKind.Carpenter:
				RebuildAll();
				foreach ( var player in Alive( Scene ) ) Pay( player, CarpenterPoints );
				break;
			case PowerUpKind.Nuke:
				Announce( "evt_nuke_flash" );
				foreach ( var hunter in _horde.ToArray() ) if ( hunter.Zombie.IsValid() ) hunter.Zombie.Perish();
				foreach ( var player in Alive( Scene ) ) Pay( player, NukePoints );
				break;
		}
	}

	/// <summary>Everything is free without rounds.</summary>
	internal int CostFor( PlayerController player, MachineKind kind )
	{
		if ( Phase == RoundPhase.Off ) return 0;
		// It does more for those who play together
		if ( kind.Perk == Perk.QuickRevive && Restricts && !IsSolo ) return SharedReviveCost;
		if ( kind.Gun is null || FindGun( player, kind.Gun ) is not { } own ) return kind.Cost;
		// Ammo is half the price, in tens
		return IsUpgraded( own ) ? UpgradedAmmoCost : (int)MathF.Ceiling( kind.Cost / 20f ) * 10;
	}

	/// <summary>Why someone can't buy something, or null when they can.</summary>
	internal string WhyNot( PlayerController player, MachineKind kind, Vector3? at = null )
	{
		if ( Phase == RoundPhase.Over ) return "The game is over";
		if ( at is { } place && !HasPower( kind, place ) ) return PowerProblem( kind, place );
		var owned = (Perk)Owned.GetValueOrDefault( IdOf( player ) );
		if ( kind.Perk != Perk.None )
		{
			if ( owned.HasFlag( kind.Perk ) ) return "You already have this";
			if ( IsDrinking( player ) ) return "One at a time";
			if ( kind.Perk == Perk.QuickRevive && Restricts && IsSolo && Revives.GetValueOrDefault( IdOf( player ) ) >= MostRevives ) return "Quick Revive is used up";
			if ( LimitsPerks && Phase != RoundPhase.Off && Perks.All.Count( x => owned.HasFlag( x ) ) >= Perks.Most ) return $"You can't have more than {Perks.Most} perks";
		}
		if ( kind.Upgrades )
		{
			if ( BagOf( player )?.ActiveItem is not Gun gun ) return "Hold a Black Ops II gun";
			if ( UpgradeOf( gun ) is null ) return "This gun can't be upgraded";
		}
		if ( kind.Gun is not null && FindGun( player, kind.Gun ) is { PrimaryAmmoType: { } ammo } own && SpareAmmo( player, own ) >= ammo.MaxReserve ) return "Your ammo is full";
		if ( kind.Grenade is Throwable.Claymore && Phase != RoundPhase.Off && Claymores.ContainsKey( IdOf( player ) ) ) return "You already have this";
		if ( kind.Grenade is { } what && CountOf( player, what ) >= Throwables.MostOf( what ) ) return "You can't carry more";
		if ( kind.Blade != Blade.Knife && Blades.GetValueOrDefault( IdOf( player ) ) >= (int)kind.Blade ) return "You already have this";
		return Points.GetValueOrDefault( IdOf( player ) ) < CostFor( player, kind ) ? "Not enough points" : null;
	}

	/// <summary>Sell something to a player, on the host.</summary>
	internal bool Buy( PlayerController player, MachineKind kind, Vector3? at = null )
	{
		if ( IsDown( player ) || WhyNot( player, kind, at ) is not null ) return false;
		int cost = CostFor( player, kind );
		if ( kind.Upgrades && !Upgrade( player ) || kind.Gun is not null && !SellGun( player, kind.Gun ) ) return false;
		if ( kind.Blade != Blade.Knife ) SellBlade( player, kind.Blade );
		if ( kind.Grenade is { } what ) GiveAll( player, what );
		if ( kind.Perk != Perk.None ) StartDrinking( player, kind.Perk );
		if ( cost > 0 ) Points[IdOf( player )] -= cost;
		return true;
	}

	/// <summary>The mystery box went away instead of giving anything.</summary>
	internal void Refund( Guid player, int cost )
	{
		if ( Points.ContainsKey( player ) ) Points[player] += cost;
	}
}
