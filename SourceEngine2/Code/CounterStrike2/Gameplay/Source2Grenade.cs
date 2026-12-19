using System.Collections.Generic;
using System.Linq;
using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

public sealed class Source2Grenade : BaseCombatWeapon
{
	[Property] public GameObject Projectile { get; set; }

	[Property] public bool Plant { get; set; }

	private float? charged;
	private Vector3? spot;
	private Vector3 stood;
	private TimeSince planting;

	public Source2Grenade() => UsesAmmo = false;

	public override bool CanSecondaryAttack() => !Plant && NextSecondaryFire <= 0;

	public override void PrimaryAttack()
	{
		if ( Plant )
			StartPlant();
		else
			Charge( 900, "charge_high" );
	}

	public override void SecondaryAttack() => Charge( 350, "charge_low" );

	protected override void Think()
	{
		if ( spot is { } point )
		{
			if ( !Input.Down( "attack1" ) || WorldPosition.Distance( stood ) > 16 )
				CancelPlant();
			else if ( planting >= ((WeaponModel as Source2ViewModel)?.Length( "fire" ) ?? 3.2f) )
				FinishPlant( point );

			return;
		}

		if ( charged is not { } speed || Input.Down( "attack1" ) || Input.Down( "attack2" ) )
			return;

		if ( WeaponModel is Source2ViewModel { Pulling: true } )
			return;

		charged = null;
		Throw( speed );
	}

	protected override void OnDisabled()
	{
		charged = null;
		spot = null;
		base.OnDisabled();
	}

	private void StartPlant()
	{
		if ( spot is not null )
			return;

		var floor = Scene.Trace.Ray( AimRay, 128 ).IgnoreGameObjectHierarchy( GameObject.Root ).WithoutTags( "debris" ).Run();
		if ( !floor.Hit || floor.Normal.z < 0.7f )
			return;

		spot = floor.HitPosition;
		stood = WorldPosition;
		planting = 0;
		WeaponModel?.OnAttack( null, null );
	}

	private void CancelPlant()
	{
		spot = null;
		SetNextPrimaryFire( 0.5f );
		WeaponModel?.OnDeploy();
	}

	private void FinishPlant( Vector3 point )
	{
		spot = null;
		SetNextPrimaryFire( 1.2f );
		Place( point, Rotation.FromYaw( AimRay.Forward.EulerAngles.yaw ) );
	}

	[Rpc.Host]
	private void Place( Vector3 position, Rotation rotation )
	{
		if ( !Projectile.IsValid() || position.Distance( WorldPosition ) > 256 )
			return;

		var bomb = Projectile.Clone( position, rotation );
		bomb.WorldPosition += Vector3.Up * -bomb.GetComponent<ModelRenderer>().Model.Bounds.Mins.z;
		bomb.NetworkSpawn();
	}

	private void Charge( float speed, string clip )
	{
		if ( charged is not null )
			return;

		charged = speed;
		(WeaponModel as Source2ViewModel)?.Pull( clip );
	}

	private void Throw( float speed )
	{
		var aim = AimRay;
		SetNextPrimaryFire( 1.2f );
		SetNextSecondaryFire( 1.2f );
		WeaponModel?.OnAttack( null, null );
		Launch( aim.Project( 24 ), (aim.Forward + Vector3.Up * 0.15f).Normal * speed );
	}

	[Rpc.Host]
	private void Launch( Vector3 position, Vector3 velocity )
	{
		if ( !Projectile.IsValid() || position.Distance( WorldPosition ) > 256 )
			return;

		var thrown = Projectile.Clone( position );
		thrown.GetComponent<Rigidbody>().Velocity = velocity.ClampLength( 900 );
		thrown.GetComponent<Rigidbody>().AngularVelocity = new Vector3( Random.Shared.Float( -4, 4 ), Random.Shared.Float( 6, 12 ), Random.Shared.Float( -4, 4 ) );
		thrown.NetworkSpawn();
	}
}

public enum GrenadeKind
{
	Explosive,
	Flash,
	Smoke,
	Fire,
	Decoy,
	Bomb,
	Wick
}

public sealed class Source2Projectile : Component, Component.ICollisionListener
{
	[Property] public GrenadeKind Kind { get; set; }
	[Property] public float Fuse { get; set; }
	[Property] public float Duration { get; set; }
	[Property] public SoundEvent Sound { get; set; }
	[Property] public GameObject Effect { get; set; }
	[Property] public SoundEvent Beep { get; set; }
	[Property] public List<Model> Shards { get; set; } = [];

	private TimeSince thrown;
	private TimeSince detonated;
	private TimeUntil next;
	private bool active;

	protected override void OnStart() => thrown = 0;

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !IsProxy && !active && Kind == GrenadeKind.Fire && collision.Contact.Normal.z.AlmostEqual( 0, 0.7f ) == false )
			Detonate();
	}

	protected override void OnFixedUpdate()
	{
		if ( IsProxy )
			return;

		if ( !active )
		{
			if ( thrown > Fuse )
				Detonate();
			else if ( Kind == GrenadeKind.Bomb && next )
			{
				next = MathF.Max( (Fuse - thrown) / Fuse, 0.12f );
				PlayBeep();
			}
			return;
		}

		if ( detonated > Duration )
		{
			GameObject.Destroy();
			return;
		}

		if ( !next )
			return;

		if ( Kind == GrenadeKind.Fire )
		{
			next = 0.25f;
			Damage( 150, 10 );
		}
		else if ( Kind == GrenadeKind.Decoy )
		{
			next = Random.Shared.Float( 0.2f, 1.2f );
			PlaySound();
		}
	}

	private void Detonate()
	{
		active = true;
		detonated = 0;

		if ( Kind == GrenadeKind.Decoy )
			return;

		if ( Kind == GrenadeKind.Explosive )
			Damage( 350, 99 );

		if ( Kind == GrenadeKind.Bomb )
			Damage( 1750, 500 );

		if ( Kind == GrenadeKind.Fire )
		{
			var ground = Scene.Trace.Ray( WorldPosition + Vector3.Up * 8, WorldPosition + Vector3.Down * 512 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "debris" ).Run();
			if ( ground.Hit )
				WorldPosition = ground.EndPosition + Vector3.Up * 4;
		}

		PlaySound();
		ShowEffect( WorldPosition );

		if ( Duration <= 0 )
			GameObject.Destroy();
	}

	private void Damage( float radius, float amount )
	{
		var center = WorldPosition + Vector3.Up * 8;
		var targets = Scene.FindInPhysics( new Sphere( center, radius ) )
			.Select( x => x.GetComponentInParent<Component.IDamageable>() )
			.Where( x => x is Component )
			.Distinct()
			.ToArray();

		foreach ( var target in targets )
		{
			var position = ((Component)target).WorldPosition;
			var sight = Scene.Trace.Ray( center, position + Vector3.Up * 36 )
				.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "npc", "debris", "trigger" ).Run();
			if ( sight.Hit && sight.GameObject?.GetComponentInParent<Component.IDamageable>() != target )
				continue;

			var scale = Kind != GrenadeKind.Fire ? 1 - center.Distance( position ).Remap( 0, radius, 0, 1 ) : 1;
			if ( scale > 0 )
				target.OnDamage( new DamageInfo( amount * scale, GameObject, GameObject ) { Position = position } );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlaySound()
	{
		if ( Sound is not null )
			Sandbox.Sound.Play( Sound, WorldPosition );
	}

	private void Shatter( Vector3 position )
	{
		foreach ( var model in Shards )
		{
			var shard = new GameObject( true, "Shard" ) { NetworkMode = NetworkMode.Never, WorldPosition = position + Vector3.Up * 4, WorldRotation = Rotation.Random };
			shard.Tags.Add( "debris" );
			shard.AddComponent<ModelRenderer>().Model = model;
			shard.AddComponent<SphereCollider>().Radius = 1;
			shard.AddComponent<Rigidbody>().Velocity = Vector3.Random * 140 + Vector3.Up * 120;
			shard.AddComponent<TemporaryEffect>().DestroyAfterSeconds = Random.Shared.Float( 5, 7 );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void PlayBeep()
	{
		if ( Beep is not null )
			Sandbox.Sound.Play( Beep, WorldPosition );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	private void ShowEffect( Vector3 position )
	{
		foreach ( var renderer in GetComponentsInChildren<ModelRenderer>() )
			renderer.Enabled = false;
		if ( GetComponent<Source2Wick>() is { } wick )
			wick.Enabled = false;
		if ( GetComponent<Rigidbody>() is { } body )
			body.MotionEnabled = false;
		Effect?.Clone( position );
		Shatter( position );
		if ( Kind is GrenadeKind.Explosive or GrenadeKind.Bomb )
			Source2Smoke.Clear( Scene, position, position, 220, 3.5f );
	}
}

public sealed class Source2FlashBlind : Component
{
	private TimeSince started;
	private float strength;

	protected override void OnStart()
	{
		started = 0;
		if ( Scene.Camera is not { } camera )
			return;

		var offset = WorldPosition - camera.WorldPosition;
		if ( offset.Length > 1500 || Scene.Trace.Ray( camera.WorldPosition, WorldPosition ).WithoutTags( "player", "debris" ).Run().Fraction < 0.95f )
			return;

		strength = camera.WorldRotation.Forward.Dot( offset.Normal ) > 0.3f ? 1 : 0.35f;
	}

	protected override void OnUpdate()
	{
		if ( strength <= 0 || Scene.Camera is not { } camera )
			return;

		var alpha = strength * (1 - ((float)started - 1.5f).Clamp( 0, 2.5f ) / 2.5f);
		if ( alpha > 0 )
			camera.Hud.DrawRect( new Rect( 0, 0, Screen.Width, Screen.Height ), Color.White.WithAlpha( alpha ) );
	}
}
