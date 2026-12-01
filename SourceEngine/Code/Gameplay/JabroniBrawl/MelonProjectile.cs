namespace Source1.JabroniBrawl;

[Hide]
public sealed class MelonProjectile : Projectile, Component.IDamageable.IEvents
{
	internal const string FlightModel = "models/props_junk/watermelon01.mdl";
	internal const float SlowSpeed = 175;
	internal const string SlowTrail = "jb_weapon_melongun_projectile_slow";
	const string BounceSound = "JB.Projectile.Fruit.HitWorld";
	const string HitSound = "JB.Projectile.Fruit.Hit";
	const float BounceRetention = 0.75f;
	const float MinimumBounceSpeed = 50;
	const float MaximumBounceAge = 30;
	const int CorpsePieces = 9;
	const string MelonDamage = "jabroni_melon";

	static readonly string[] GibModels =
	[
		"models/props_junk/watermelon01_chunk01a.mdl",
		"models/props_junk/watermelon01_chunk01b.mdl",
		"models/props_junk/watermelon01_chunk01c.mdl"
	];

	GameObject _playerImpact;

	public bool Slow => TrailParticle == SlowTrail;
	public bool HasBounced { get; private set; }
	protected override float Lifetime => 45;
	protected override float Gravity => Slow ? 0 : HasBounced ? 800 : 200;
	protected override float TraceRadius => 5;
	protected override Rotation NextRotation() => WorldRotation;
	protected override GameObject FlightIgnoreRoot => HasBounced ? null : base.FlightIgnoreRoot;
	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Vector3.One * 10 );


	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		var victim = contact.GameObject?.GetComponentInParent<IDamageable>();
		if ( victim is Component component && victim.Health > 0 )
		{
			var player = component.GetComponentInParent<PlayerController>();
			_playerImpact = player?.GameObject;
			try
			{
				DamageVictim( contact, player.IsValid() ? ["melee", "alwaysgib", MelonDamage] : ["melee", "nevergib"] );
			}
			finally
			{
				_playerImpact = null;
			}
			PlayImpact( contact, HitSound, impactEffect: false );
			Break( contact );
			return;
		}

		PlayImpact( contact, BounceSound, impactEffect: false );
		if ( contact.StartedSolid || Velocity.Length <= MinimumBounceSpeed || Age >= MaximumBounceAge )
		{
			Break( contact );
			return;
		}

		HasBounced = true;
		Reflect( contact, BounceRetention );
		WorldRotation = Rotation.LookAt( Velocity );
	}

	void Break( SceneTraceResult contact )
	{
		var away = -Velocity.Normal;
		var pieceOrigin = contact.EndPosition + contact.Normal * TraceRadius;
		BreakEffects( pieceOrigin, away, Velocity.Length, Slow );
		Expire();
	}

	void Component.IDamageable.IEvents.OnDying( Component.IDamageable.DyingEvent death )
	{
		if ( IsMelonDeath( death.Victim, death.DamageInfo ) ) death.CreateRagdoll = false;
	}

	void Component.IDamageable.IEvents.OnDied( Component.IDamageable.DeathEvent death )
	{
		if ( IsMelonDeath( death.Victim, death.DamageInfo ) )
			Melonize( Npcs.CapturePoint( death.Victim ), Slow );
	}

	bool IsMelonDeath( GameObject victim, DamageInfo hit )
		=> Networking.IsHost && _playerImpact.IsValid() && victim == _playerImpact && hit.Tags.Has( MelonDamage );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void BreakEffects( Vector3 position, Vector3 away, float speed, bool slow )
	{
		if ( Application.IsDedicatedServer ) return;
		var particle = slow ? "jb_weapon_melongun_projectile_explode_slow" : "jb_weapon_melongun_projectile_explode_fast";
		MountedEffects.Spawn( particle, new Transform( position, Rotation.LookAt( away ) ), Mount.GameId );
		SpawnPiece( position, (away + Game.Random.VectorInCube( 0.2f )) * System.MathF.Max( 64, speed ), 5 );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Melonize( Vector3 position, bool slow )
	{
		if ( Application.IsDedicatedServer ) return;
		var particle = slow ? "jb_weapon_melongun_melonized_slow" : "jb_weapon_melongun_melonized_fast";
		MountedEffects.Spawn( particle, new Transform( position ), Mount.GameId );
		if ( Sounds.Sound( "JB.Death.Melon", Mount.GameId ) is { } sound ) Sound.Play( sound, position );

		for ( var i = 0; i < CorpsePieces; i++ )
		{
			var velocity = Game.Random.VectorInCube( 130 ) + Vector3.Up * 130;
			SpawnPiece( position, velocity, 10 );
		}
	}

	static void SpawnPiece( Vector3 position, Vector3 velocity, float lifetime )
	{
		var model = Game.Random.FromArray( GibModels );
		var spin = new Angles( Game.Random.Float( -50, 50 ), Game.Random.Float( -50, 50 ), Game.Random.Float( -50, 50 ) );
		WeaponEffects.SpawnShell( model, position, Rotation.Identity, velocity, spin, Mount.GameId,
			lifetime: lifetime, bounce: null, casing: false );
	}
}
