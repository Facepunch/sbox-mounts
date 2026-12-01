namespace Source1.JabroniBrawl;

[Hide]
public sealed class IncendiaryBurn : Component
{
	const float DamageInterval = 0.5f;
	const float DamagePerTick = 3;
	[Sync( SyncFlags.FromHost )] TimeUntil Ends { get; set; }
	GameObject _attacker;
	GameObject _weapon;
	TimeUntil _nextDamage;

	internal static void Ignite( GameObject target, GameObject attacker, GameObject weapon, float duration )
	{
		var burn = target.Children.Select( child => child.GetComponent<IncendiaryBurn>() ).FirstOrDefault( value => value.IsValid() );
		if ( burn.IsValid() )
		{
			burn.Refresh( attacker, weapon, duration );
			return;
		}

		var go = new GameObject( target, false, "Jabroni incendiary burn" );
		burn = go.AddComponent<IncendiaryBurn>();
		burn.Refresh( attacker, weapon, duration );
		go.Enabled = true;
		go.NetworkSpawn();
	}

	void Refresh( GameObject attacker, GameObject weapon, float duration )
	{
		_attacker = attacker;
		_weapon = weapon;
		Ends = duration;
		_nextDamage = DamageInterval;
	}

	protected override void OnStart()
	{
		if ( !Application.IsDedicatedServer )
			MountedEffects.Attach( "burning_character", GameObject, Mount.GameId, new Transform( Vector3.Up * 36 ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var target = GameObject.Parent;
		if ( !target.IsValid() || Ends <= 0 || Npcs.HealthOf( target ) is { Health: <= 0 } || SourceWaterMap.IsUnderwater( Scene, WorldPosition + Vector3.Up * 36 ) )
		{
			GameObject.Destroy();
			return;
		}
		if ( _nextDamage > 0 ) return;
		_nextDamage = DamageInterval;
		BurnTarget( _attacker, _weapon );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void BurnTarget( GameObject attacker, GameObject weapon )
	{
		if ( GameObject.Parent is not { IsValid: true, IsProxy: false } target ) return;
		target.GetComponent<IDamageable>()?.OnDamage( new DamageInfo( DamagePerTick, attacker, weapon )
		{
			Origin = WorldPosition,
			Position = WorldPosition,
			Tags = { "fire", "burn" }
		} );
	}
}
