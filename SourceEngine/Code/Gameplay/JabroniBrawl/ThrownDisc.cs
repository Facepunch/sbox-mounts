using System;

namespace Source1.JabroniBrawl;

public sealed class ThrownDisc : Projectile
{
	internal const string FlightModel = "models/jb/ricochet_disc.mdl";
	const string SoundPrefix = "JB.Projectile.Disc.";
	const float CatchDistance = 50;
	const float TrackInterval = 0.05f;
	const int MaxContacts = 100;

	[Sync( SyncFlags.FromHost )] public bool Charged { get; internal set; }
	[Sync( SyncFlags.FromHost )] public bool RicochetRules { get; internal set; }
	[Sync( SyncFlags.FromHost )] public bool Returning { get; private set; }
	public int Bounces { get; private set; }

	GameObject _lastContact;
	Vector3? _returnPoint;
	TimeUntil _trackAt;
	int _victims;
	SoundHandle _flight;

	internal static Vector3 Hull( bool ricochetRules ) => ricochetRules ? new( 16, 16, 6 ) : Vector3.One * 6;
	internal static float Speed( bool ricochetRules ) => ricochetRules ? 1250 : 1600;
	protected override float Lifetime => float.PositiveInfinity;
	protected internal override BlastMode Blast => BlastMode.Traced;

	internal override SceneTrace FlightHull( SceneTrace trace ) => trace.Size( Hull( RicochetRules ) );
	protected override SceneTraceResult TraceFlight( SceneTrace trace ) => trace.IgnoreGameObjectHierarchy( _lastContact ).Run();

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Visual.IsValid() ) return;

		if ( Charged && _flight is null && Sounds.Sound( SoundPrefix + "ChargedFlight", MountName ) is { } sound )
			_flight = GameObject.PlaySound( sound );
	}

	protected override void AttachTrail( Vector3 tail )
		=> ProjectileTrail.Attach( Visual, MountName, Color.White, 20, 20, 1 );

	internal void Recall()
	{
		if ( Charged || Returning ) return;
		Returning = true;
		_trackAt = 0;
	}

	protected override bool Simulate()
	{
		if ( Bounces > MaxContacts )
		{
			Catch();
			return false;
		}
		if ( _trackAt > 0 ) return true;
		_trackAt = TrackInterval;

		if ( Attacker.IsValid() && Npcs.HealthOf( Attacker ) is not { Health: <= 0 } )
			_returnPoint = Attacker.GetComponent<PlayerController>() is { } player
				? player.EyeTransform.Position : Npcs.CapturePoint( Attacker );
		if ( !Returning || _returnPoint is not { } point ) return true;
		var offset = point - WorldPosition;
		if ( offset.LengthSquared <= CatchDistance * CatchDistance )
		{
			Catch();
			return false;
		}
		var blend = 1 + (float)Age * 0.1f;
		if ( SourceWaterMap.IsUnderwater( Scene, WorldPosition ) ) blend *= 2;
		var direction = Velocity.Normal * (1 - blend) + offset.Normal * blend;
		Velocity = direction.Normal * Speed( RicochetRules );
		return true;
	}

	protected override void Hit( SceneTraceResult contact )
	{
		if ( contact.HasTag( "source1_sky" ) )
		{
			Expire();
			return;
		}

		if ( Charged && !RicochetRules )
		{
			Detonate( contact );
			return;
		}

		_lastContact = null;
		if ( contact.GameObject?.GetComponentInParent<Component.IDamageable>() is Component victim )
		{
			_lastContact = victim.GameObject;
			Strike( contact, _lastContact );
		}

		Bounces++;
		Returning |= Bounces >= (RicochetRules ? 3 : 1);
		Reflect( contact, 1 );
		PlayImpact( contact, SoundPrefix + "Bounce", impactEffect: false );
	}

	void Strike( SceneTraceResult contact, GameObject victim )
	{
		var actor = Npcs.IsPlayer( victim ) || victim.GetComponent<Sandbox.Npcs.BaseNpc>().IsValid();
		var damage = actor ? MathF.Max( 0, Damage - 15 * _victims ) : Damage;
		if ( RicochetRules ) damage = Charged ? 1000 : 0;
		if ( damage > 0 )
			BaseCombatWeapon.ShootBullet( contact, damage, 0, Attacker, Weapon.IsValid() ? Weapon.GameObject : GameObject,
				["slash"], hitboxTags: false );

		if ( actor )
		{
			if ( !Charged ) Npcs.Knockback( victim, RicochetRules ? Velocity.Normal * 1400 : Velocity );
			_victims++;
		}
		PlayImpact( contact, SoundPrefix + (Charged ? "ChargedHit" : "Hit"), impactEffect: false );
	}

	void Catch()
	{
		if ( Attacker.IsValid() && Weapon.IsValid() && (!Charged || RicochetRules)
			&& Npcs.HealthOf( Attacker ) is not { Health: <= 0 }
			&& Attacker.GetComponent<BaseInventoryComponent>() is { } inventory )
		{
			inventory.GiveAmmo( Weapon.PrimaryAmmoType, Charged ? 3 : 1 );
			if ( RicochetRules ) PlayReturn( WorldPosition );
		}
		Expire();
	}

	void Detonate( SceneTraceResult contact )
	{
		WorldPosition = contact.EndPosition + contact.Normal * 0.125f;
		var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition - Vector3.Up * 32 )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "projectile", "trigger", "player", "npc" ).Run();
		if ( ground.Hit && !ground.StartedSolid )
		{
			WorldPosition = ground.EndPosition + ground.Normal * 4;
			var mark = WeaponEffects.DecalTransform( ground.GameObject, ground.HitPosition, ground.Normal );
			Scorch( ground.GameObject, mark, MountName, large: false );
		}

		ExplosionEffect.Shake( WorldPosition, 15, Radius, duration: 2 );
		Explode( particle: "jb_explosion_base", sound: SoundPrefix + "Explode" );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void PlayReturn( Vector3 position )
	{
		if ( !Application.IsDedicatedServer && Sounds.Sound( SoundPrefix + "Return", Mount.GameId ) is { } sound )
			Sound.Play( sound, position );
	}

	protected override void OnDestroy()
	{
		_flight?.Stop();
		base.OnDestroy();
	}
}
