namespace Source1.L4d2;

[Hide]
public sealed class IncendiaryFire : Component
{
	TimeUntil _expires, _nextDamage;
	GameObject _attacker, _weapon;

	internal static void Ignite( GameObject target, GameObject attacker, GameObject weapon )
	{
		if ( SourceWaterMap.IsUnderwater( target.Scene, target.WorldPosition + Vector3.Up * 36 ) ) return;
		var fire = target.Children.Select( child => child.GetComponent<IncendiaryFire>() ).FirstOrDefault( x => x.IsValid() );
		var lifetime = target.GetComponent<PlayerController>().IsValid() ? 1f : 30f;
		if ( fire.IsValid() )
		{
			fire._expires = lifetime;
			fire._attacker = attacker;
			fire._weapon = weapon;
			return;
		}

		var go = new GameObject( target, false, "Incendiary ammunition fire" );
		fire = go.AddComponent<IncendiaryFire>();
		fire._expires = lifetime;
		fire._nextDamage = 0.2f;
		fire._attacker = attacker;
		fire._weapon = weapon;
		go.Enabled = true;
		go.NetworkSpawn( true, null );
	}

	protected override void OnStart()
	{
		if ( Application.IsDedicatedServer ) return;
		var survivor = GameObject.Parent?.GetComponent<PlayerController>().IsValid() == true;
		MountedEffects.Attach( survivor ? "fire_burning_character" : "fire_burning_infected", GameObject, "l4d2", new Transform( Vector3.Up * 36 ) );
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost ) return;
		var target = GameObject.Parent;
		if ( !target.IsValid() || _expires <= 0 || SourceWaterMap.IsUnderwater( Scene, WorldPosition + Vector3.Up * 36 ) )
		{
			GameObject.Destroy();
			return;
		}

		if ( target.GetComponent<PlayerController>().IsValid() || _nextDamage > 0 ) return;
		_nextDamage += 0.2f;
		Npcs.HealthOf( target )?.OnDamage( new DamageInfo( 1, _attacker, _weapon )
		{
			Origin = WorldPosition, Position = WorldPosition, Tags = { "fire", "burn" }
		} );
	}
}
