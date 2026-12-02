using System;

namespace Source1.JabroniBrawl;

public sealed class RocketCrowbar : MeleeWeapon
{
	TimeUntil _nextRocket;

	public RocketCrowbar()
	{
		Damage = 55;
		Range = 90;
		PrimaryDelay = SwingDelay = MissSwingDelay = 0.8f;
		SecondaryDelay = 1.2f;
	}

	// The script leaves CycleTime at zero because this weapon uses its own swing delay.
	internal override float ScriptCycleTime( float cycle ) => SwingDelay;

	protected override void ApplySwing( SceneTraceResult contact, float damage )
	{
		if ( !contact.Hit ) return;
		PushFromSwing();
		ShootBullet( contact, damage, 0, hitboxTags: false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void PushFromSwing()
	{
		if ( !IsActive || Owner is not { IsValid: true } player ) return;
		var aim = player.EyeTransform.ForwardRay;
		var contact = TraceSwing( aim );
		if ( !contact.Hit ) return;

		var body = contact.GameObject?.GetComponentInParent<Rigidbody>();
		var victim = contact.GameObject?.GetComponentInParent<PlayerController>();
		var npc = contact.GameObject?.GetComponentInParent<Sandbox.Npcs.BaseNpc>();
		if ( victim.IsValid() || npc.IsValid() )
		{
			var target = victim.IsValid() ? victim.GameObject : npc.GameObject;
			Npcs.Knockback( target, (aim.Forward + Vector3.Up * 0.1f).Normal * (Damage * 8) );
		}
		else if ( body is { MotionEnabled: true, Mass: <= 60 } )
		{
			body.ApplyImpulseAt( contact.HitPosition, aim.Forward * (Damage * 12) );
		}
		else if ( !body.IsValid() || !body.MotionEnabled )
		{
			var back = -aim.Forward;
			var elevation = MathF.CopySign( MathF.Pow( MathF.Abs( back.z ), 0.75f ), back.z );
			Boost( player.GameObject, back.WithZ( elevation ) * 650 );
		}

		SwingBlast( contact.HitPosition, contact.Normal );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Boost( GameObject owner, Vector3 velocity )
	{
		if ( owner?.GetComponent<PlayerController>() is not { IsProxy: false, Body: { IsValid: true } body } player ) return;
		player.PreventGrounding( 0.2f );
		body.Velocity = body.Velocity.WithZ( 0 ) * 0.3f + velocity;
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void SwingBlast( Vector3 position, Vector3 normal )
	{
		if ( Application.IsDedicatedServer ) return;
		MountedEffects.Spawn( "jb_explosion_rocketcrowbar_melee", new Transform( position, Rotation.LookAt( normal ) ), Mount.GameId );
		if ( Sounds.Sound( "JB.Weapon.RocketCrowbar.Explode", Mount.GameId ) is { } sound ) Sound.Play( sound, position );
	}

	public override bool CanSecondaryAttack() => !IsDeploying && !IsReloading && NextSecondaryFire <= 0;

	public override void SecondaryAttack()
	{
		LaunchRocket();
		var aim = AimRay;
		MeleeSwingEffects( aim.Position, aim.Project( Range ), alternate: true, playSound: false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void LaunchRocket()
	{
		if ( !IsActive || _nextRocket > 0 || Owner is not { IsValid: true } player ) return;
		_nextRocket = SecondaryDelay;
		var aim = player.EyeTransform.ForwardRay;
		Projectile.Spawn<CrowbarRocket>( Attacker, Mount.GameId, aim.Position, aim.Forward * 500, 65, 350,
			"models/jb/rocket.mdl", "jb_rcrowbar_rocket_trail", this );
	}
}
