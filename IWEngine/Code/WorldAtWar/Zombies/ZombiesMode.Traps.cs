namespace IWEngine.WorldAtWar;

// What the traps of a map are up to, and what they do to people
public sealed partial class ZombiesMode
{
	const int LeverStep = 8;
	const float JoltGap = 0.1f, JoltDamage = 50, JoltDeadly = 100, LogDamage = 100, JoltSightGap = 1.25f;

	/// <summary>Those that aren't ready: what they're doing, and which lever did it.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<string, int> Traps { get; set; } = new();

	readonly Dictionary<Guid, TimeSince> _sinceTrap = [];
	RealTimeSince _sinceJolt = 100;

	internal (TrapPhase Phase, int Lever) TrapOf( string id ) => Traps.TryGetValue( id, out int state ) ? ((TrapPhase)(state % LeverStep), state / LeverStep) : (TrapPhase.Ready, 0);

	internal void SetTrap( string id, TrapPhase phase, int lever )
	{
		if ( phase == TrapPhase.Ready ) Traps.Remove( id );
		else Traps[id] = (int)phase + lever * LeverStep;
	}

	/// <summary>Someone is where they shouldn't be, on the host. Only Juggernog helps, and not for long.</summary>
	internal void HurtByTrap( PlayerController player, bool log )
	{
		var who = IdOf( player );
		if ( _sinceTrap.TryGetValue( who, out var since ) && since < JoltGap || IsSafe( player ) || IsTraveling( player ) || PlayerHealth.Of( player ) is not { } health || health.Now <= 0 ) return;
		_sinceTrap[who] = 0;
		bool alone = Alive( Scene ).Count() == 1;
		float damage = log ? alone ? LogDamage : health.Now + JoltDeadly : Has( player, Perk.Juggernog ) && health.Now - JoltDeadly >= 1 ? JoltDamage : health.Now + JoltDeadly;
		if ( !log ) Jolt( player );
		var hit = new DamageInfo { Damage = damage, Origin = player.WorldPosition, Position = player.WorldPosition + Vector3.Up * 40 };
		player.GetComponent<Component.IDamageable>()?.OnDamage( hit );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Jolt( PlayerController player )
	{
		if ( Current is not { } mode || !player.IsValid() ) return;
		if ( mode._sinceJolt < JoltSightGap ) return;
		mode._sinceJolt = 0;
		Mount?.Sounds?.PlayAt( "zombie_arc", player.WorldPosition + Vector3.Up * 40 );
		if ( !player.IsProxy ) mode._sight.Begin( TripSight.Jolt );
	}
}
