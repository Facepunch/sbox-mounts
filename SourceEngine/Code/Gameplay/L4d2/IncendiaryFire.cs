namespace Source1.L4d2;

[Hide]
public sealed class IncendiaryFire : Component
{
	/// <summary>incendiary_ammo_burn_time: how long incendiary rounds set a special infected alight.</summary>
	const float AmmunitionBurnTime = 4;
	TimeUntil _expires, _nextDamage;
	GameObject _attacker, _weapon;

	internal static void Ignite( GameObject target, GameObject attacker, GameObject weapon, bool ammunition = false )
	{
		if ( SourceWaterMap.IsUnderwater( target.Scene, target.WorldPosition + Vector3.Up * 36 ) ) return;
		var fire = target.Children.Select( child => child.GetComponent<IncendiaryFire>() ).FirstOrDefault( x => x.IsValid() );
		var lifetime = target.GetComponent<L4d.SpecialInfected>() switch
		{
			// z_witch_burn_time
			L4d.Witch => 15f,
			{ } => ammunition ? AmmunitionBurnTime : float.PositiveInfinity,
			_ => target.GetComponent<PlayerController>().IsValid() ? 1f : 30f
		};
		if ( fire.IsValid() )
		{
			// Once alight the Witch's time runs out, and rounds don't shorten a burn that lasts until death
			if ( target.GetComponent<L4d.SpecialInfected>() is not { } infected ) fire._expires = lifetime;
			else if ( infected is not L4d.Witch ) fire._expires = System.Math.Max( (float)fire._expires, lifetime );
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
		if ( target.IsValid() && _expires <= 0 && target.GetComponent<L4d.Witch>() is { Health: > 0 } witch ) Burn( target, witch.Health );
		if ( !target.IsValid() || _expires <= 0 || SourceWaterMap.IsUnderwater( Scene, WorldPosition + Vector3.Up * 36 ) )
		{
			GameObject.Destroy();
			return;
		}

		if ( target.GetComponent<PlayerController>().IsValid() || _nextDamage > 0 ) return;
		_nextDamage += 0.2f;
		Burn( target, TickDamage( target ) );
	}

	void Burn( GameObject target, float damage ) => Npcs.HealthOf( target )?.OnDamage( new DamageInfo( damage, _attacker, _weapon )
	{
		Origin = WorldPosition,
		Position = WorldPosition,
		Tags = { "fire", "burn" }
	} );

	/// <summary>
	/// A special infected burns away its full health over tank_burn_duration (75 s, 80 on Hard, 85 on Expert) for the Tank, or
	/// over z_burning_lifetime (30 s) at z_special_burn_dmg_scale (3) times the rate for the others.
	/// </summary>
	static float TickDamage( GameObject target ) => target.GetComponent<L4d.SpecialInfected>() switch
	{
		null or L4d.Witch => 1,
		L4d.Tank tank => System.Math.Max( 1, tank.MaxHealth * 0.2f / L4d.SpecialInfected.Skill switch { 2 => 80, 3 => 85, _ => 75 } ),
		{ } infected => 3 * System.Math.Max( 1, infected.MaxHealth * 0.2f / 30 )
	};
}
