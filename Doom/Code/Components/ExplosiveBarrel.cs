namespace Doom;

/// <summary>
/// Plays the explosion sound 5 tics after death, deals radial damage at 15, and disappears at 35.
/// Blast damage requires line of sight and can set off nearby barrels.
/// </summary>
[Title( "Explosive Barrel" )]
[Category( "Doom" )]
[Icon( "local_fire_department" )]
public sealed class ExplosiveBarrel : Component, Component.IDamageable
{
	/// <summary>Spawn health.</summary>
	[Property] public float Health { get; set; } = 20f;

	/// <summary>Damage at the centre of the blast, falling to zero at <see cref="Radius"/>.</summary>
	[Property, Group( "Explosion" )] public float Damage { get; set; } = 128f;

	/// <summary>Blast radius in world units: 128 map units.</summary>
	[Property, Group( "Explosion" )] public float Radius { get; set; } = 128f;

	/// <summary>Physics push on rigidbodies in the blast.</summary>
	[Property, Group( "Explosion" )] public float PhysicsForce { get; set; } = 1f;

	[Property, Group( "Explosion" )] public SoundEvent ExplodeSound { get; set; }

	/// <summary>Tics from death to the sound, the blast and removal.</summary>
	private const int SoundTic = 5, ExplodeTic = 15, RemoveTic = 35;

	public bool IsDead { get; private set; }

	private TimeSince _sinceDeath;
	private GameObject _killer;
	private bool _played;
	private bool _exploded;

	void IDamageable.OnDamage( in DamageInfo damage )
	{
		if ( IsProxy || IsDead || damage.Damage <= 0 ) return;

		Health -= damage.Damage;
		if ( Health > 0 ) return;

		// Vanilla credits the blast to whoever killed the barrel.
		Kill( damage.Attacker );
	}

	/// <summary>Switch to the death animation and start the countdown.</summary>
	public void Kill( GameObject killer = null )
	{
		if ( IsDead ) return;

		IsDead = true;
		_killer = killer;
		_sinceDeath = 0;

		if ( GetComponent<SpriteRenderer>() is { } renderer )
		{
			// The explosion frames are full bright.
			renderer.Lighting = false;
			renderer.Color = Color.White;
			renderer.PlayAnimation( SpriteLoader.DeathAnimation );
		}
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy || !IsDead ) return;

		float tics = _sinceDeath * MovableSector.TicRate;

		if ( !_played && tics >= SoundTic )
		{
			_played = true;
			if ( ExplodeSound is not null )
				MapAudio.Play( ExplodeSound, WorldPosition );
		}

		if ( !_exploded && tics >= ExplodeTic )
		{
			_exploded = true;
			Explode();
		}

		if ( tics >= RemoveTic )
			GameObject.Destroy();
	}

	private void Explode()
	{
		// Out of the way, so it doesn't block its own blast's line of sight checks.
		foreach ( var collider in GetComponents<Collider>() )
			collider.Enabled = false;

		var damage = new DamageInfo
		{
			Damage = Damage,
			Attacker = _killer,
			Weapon = GameObject,
		};
		damage.Tags.Add( "explosion" );

		RadiusDamage.ApplyDamage( new Sphere( WorldPosition + Vector3.Up, Radius ), damage, PhysicsForce, ignore: GameObject );
	}
}
