using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public partial class Firearm : CatWeapon
{
	internal static float SpreadAngle( float accuracy, float range ) => 2 * System.MathF.Atan( 500 * accuracy / range ).RadianToDegree();

	[Property] public Vector2 DeadNpcAmmo { get; set; }

	internal void RollDeathPickupAmmo() => droppedReserve = (int)Game.Random.Float( DeadNpcAmmo.x, DeadNpcAmmo.y );

	[Property] public int PistolHeadMultiplier { get; set; }
	[Property] public bool ShotgunDamage { get; set; }
	[Property] public float GunshotRange { get; set; }

	protected override void OnShootEffects( ShotEffect shot )
	{
		base.OnShootEffects( shot );
		// The NPC firing task already announces its own bursts.
		if ( Networking.IsHost && !shot.NoEvents && !CatAttached && Holder is PlayerController player )
			Scene.GetSystem<NpcSystem>().EmitStimulus( StimulusKinds.Gunshot, player.WorldPosition, player.GameObject, GunshotRange );
	}

	[Property] public Vector3 FireOffset { get; set; }

	// A shot can reach the host before its matching eye rotation.
	protected Vector3 ProjectileOrigin( Rotation aim ) => Holder is PlayerController player
		? player.EyeTransform.Position + aim * FireOffset : base.AimRay.Position;

	public override Ray AimRay
	{
		get
		{
			if ( Holder is not PlayerController player ) return base.AimRay;
			var eye = player.EyeTransform;
			return new Ray( eye.Position + eye.Rotation * FireOffset, eye.Rotation.Forward );
		}
	}

	[Property] public float? SinglePlayerSpread { get; set; }
	public override Vector2 CurrentSpread => !Networking.IsActive && SinglePlayerSpread is { } spread
		? (Vector2.One * spread + Ballistics.SpreadGrowth * SpreadBloom) * SpreadScale : base.CurrentSpread;

	[Property] public float ShootSpeedVariation { get; set; }

	[Property] public float HeldFireClipTime { get; set; }
	TimeUntil nextHeldShot;
	TimeUntil? recoilEnd;

	// A fresh press can interrupt recoil once the normal primary cooldown expires.
	protected virtual string PrimaryTrigger => "attack1";
	protected override bool WantsPrimaryAttack() => (PrimaryAutomatic ? Input.Down( PrimaryTrigger ) : Input.Pressed( PrimaryTrigger ))
		&& (HeldFireClipTime <= 0 || nextHeldShot <= 0 || Input.Pressed( PrimaryTrigger ));

	[Property] public float FireAnimationTime { get; set; }
	protected virtual float CurrentFireTime => FireAnimationTime;

	protected override void OnShootImpact( in ShotEffect shot )
	{
		if ( shot.Hit && PrimaryAmmoType is BulletAmmo ammo && shot.HitObject.IsValid() )
		{
			var target = shot.HitObject;
			if ( IsFlesh( shot.Surface ) )
			{
				ammo.HitFlesh( shot.HitPosition );
				ImpactPrefab( target, shot.Surface, shot.HitPosition, shot.Normal, GetShotDirection( shot ) );
				return;
			}
			var prop = target.GetComponentInParent<Prop>();
			if ( prop is { IsStatic: false } )
			{
				ammo.HitProp( shot.HitPosition, shot.Normal );
				return;
			}
			if ( prop is { IsStatic: true } || target.IsStatic || target.GetComponentInParent<Collider>() is { Static: true } )
			{
				ammo.HitWall( shot.HitPosition, shot.Normal );
				return;
			}
		}
		base.OnShootImpact( shot );
	}

	public override void PrimaryAttack()
	{
		if ( IsHeld && !TakePrimaryAmmo() ) return;
		float speed = SetFireAnimationSpeed();
		if ( HeldFireClipTime > 0 ) nextHeldShot = FireTweenDuration + HeldFireClipTime / speed;
		bool cat = CatAttached;
		FireVolley( Ballistics.Pellets, cat );
		if ( cat ) FireCatShot();
	}

	protected override SceneTrace BulletTrace( Ray ray, float distance, float radius )
	{
		// POSTAL 2 scatters endpoints across a plane at the full forward trace distance.
		var axes = Holder is PlayerController player ? player.EyeTransform.Rotation : Rotation.LookAt( ray.Forward );
		var spread = CurrentSpread;
		float Offset( float degrees ) => Game.Random.Float( -1, 1 ) * System.MathF.Tan( (degrees * 0.5f).DegreeToRadian() ) * distance;
		var delta = ray.Forward * distance + axes.Right * Offset( spread.x ) + axes.Up * Offset( spread.y );
		return base.BulletTrace( new Ray( ray.Position, delta.Normal ), delta.Length, radius );
	}
	protected void FireVolley( int pellets, bool suppressEvents = false, TagSet tags = null )
	{
		var shot = Ballistics;
		var hits = ShootBullets( pellets, Vector2.Zero, shot.Range, shot.Radius, shot.Damage, shot.Force, tags );
		var volley = new ShotEffect[hits.Length];
		for ( int i = 0; i < hits.Length; i++ )
		{
			var hit = hits[i];
			volley[i] = new( hit.EndPosition, hit.Hit, hit.Normal, hit.GameObject, hit.Surface, hit.StartPosition, NoEvents: suppressEvents || i > 0 );
		}
		TimeSinceShoot = 0;
		ShootEffects( volley );
	}

	protected float SetFireAnimationSpeed()
	{
		float extra = ShootSpeedVariation > 0 ? Game.Random.Float( 0, ShootSpeedVariation ) : 0;
		var clipTime = CurrentFireTime;
		if ( clipTime > 0 )
		{
			float delay = FireTweenDuration + clipTime / (1 + extra);
			float elapsed = 0;
			// A held trigger refires when recoil ends, even if that falls between input ticks.
			if ( recoilEnd is { } end && Holder is PlayerController && Input.Down( PrimaryTrigger ) && !Input.Pressed( PrimaryTrigger ) )
			{
				float remaining = end;
				if ( remaining < 0 && remaining >= -Time.Delta && remaining > -delay ) elapsed = -remaining;
			}
			if ( ViewModel.IsValid() ) WeaponModel?.Renderer?.Animation.Parameters.TrySet( "refire_elapsed", System.Math.Min( elapsed, FireTweenDuration ) );
			delay -= elapsed;
			recoilEnd = (TimeUntil)delay;
			SetNextPrimaryFire( delay );
		}
		if ( ShootSpeedVariation > 0 && ViewModel.IsValid() && WeaponModel?.Renderer is { } renderer )
			renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
		return 1 + extra;
	}
}
