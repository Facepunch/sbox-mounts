namespace Source1.L4d2;

[Hide]
public sealed class IncendiaryFire : Component
{
	TimeUntil _expires, _nextDamage;
	GameObject _attacker, _weapon;
	bool _persistent;
	float _damage;

	internal static void Ignite( GameObject target, GameObject attacker, GameObject weapon, bool ammunition = false )
	{
		if ( SourceWaterMap.IsUnderwater( target.Scene, target.WorldPosition + Vector3.Up * 36 ) ) return;
		var fire = target.Children.Select( child => child.GetComponent<IncendiaryFire>() ).FirstOrDefault( x => x.IsValid() );
		var infected = target.GetComponent<L4d.SpecialInfected>();
		bool persistent = infected.IsValid() && !ammunition;
		// Do not reset a full burn on every contact with the same pool, or
		// shorten it when the survivor fires incendiary rounds into the flames.
		if ( fire.IsValid() && fire._persistent ) return;
		var duration = infected switch
		{
			L4d.Tank => L4d.SpecialInfected.Skill switch { 2 => 80, 3 => 85, _ => 75 },
			L4d.Witch => 15,
			_ => 30
		};
		var fresh = !fire.IsValid();
		if ( fresh )
		{
			var go = new GameObject( target, false, "Burning" );
			fire = go.AddComponent<IncendiaryFire>();
			fire._nextDamage = 0.2f;
		}
		fire._persistent = persistent;
		fire._expires = target.GetComponent<PlayerController>().IsValid() ? 1f : ammunition && infected.IsValid() ? 4f : duration;
		fire._damage = infected switch
		{
			L4d.Tank or L4d.Witch => infected.MaxHealth / (duration * 5f),
			not null => 3f,
			_ => 1f
		};
		fire._attacker = attacker;
		fire._weapon = weapon;
		if ( !fresh ) return;
		fire.GameObject.Enabled = true;
		fire.GameObject.NetworkSpawn( true, null );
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
		if ( !target.IsValid() || SourceWaterMap.IsUnderwater( Scene, target.WorldPosition + Vector3.Up * 36 ) )
		{
			GameObject.Destroy();
			return;
		}

		var expired = _expires <= 0;
		if ( !expired && _nextDamage > 0 ) return;
		if ( !target.GetComponent<PlayerController>().IsValid() && Npcs.HealthOf( target ) is { Health: > 0 } health )
		{
			// Account for a final fractional tick on bosses, without treating
			// expiry of an ammunition effect as lethal.
			var finish = expired && _persistent && target.GetComponent<L4d.SpecialInfected>() is L4d.Tank or L4d.Witch;
			if ( finish || _nextDamage <= 0 )
			{
				_nextDamage += 0.2f;
				health.OnDamage( new DamageInfo( finish ? health.Health : _damage, _attacker, _weapon )
				{
					Origin = WorldPosition, Position = WorldPosition, Tags = { "fire", "burn", "l4d_burning" }
				} );
			}
		}
		if ( expired && GameObject.IsValid() ) GameObject.Destroy();
	}
}
