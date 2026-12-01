using System;
using Sandbox.Npcs;

namespace Source1.JabroniBrawl;

public sealed class ThrownBouncyGrenade : ThrownGrenade
{
	const float ArmDelay = 0.5f;
	const float TripRadius = 15;
	const float SlowAxisSpeed = 200;
	const float BounceBoost = 20;

	TimeUntil _nextTripCheck;
	bool _bounced;

	protected override Color TrailTint => new Color32( 0, 140, 0, 64 );
	protected override string BounceSound => "JB.Projectile.Grenade_Bouncy.Bounce";
	protected override string ExplosionSound => "JB.Projectile.Grenade_Bouncy.Explode";
	protected override GameObject FlightIgnoreRoot => _bounced ? null : base.FlightIgnoreRoot;

	protected override void OnStart()
	{
		base.OnStart();
		_nextTripCheck = ArmDelay;
	}

	protected override bool Simulate()
	{
		if ( _nextTripCheck > 0 ) return true;
		_nextTripCheck = 0.1f;
		if ( !Scene.FindInPhysics( new Sphere( WorldPosition, TripRadius ) ).Any( IsTripTarget ) ) return true;
		Detonate();
		return false;
	}

	protected override void OnContact( SceneTraceResult contact )
	{
		_bounced = true;
		var trip = IsTripTarget( contact.GameObject );
		if ( DamageVictim( contact, ["crush"] ) && trip && !IsTripTarget( contact.GameObject ) ) return;
		if ( trip )
		{
			Detonate( contact );
			return;
		}

		var reflected = Velocity - 2 * Velocity.Dot( contact.Normal ) * contact.Normal;
		Velocity = new Vector3( BoostSlowAxis( reflected.x ), BoostSlowAxis( reflected.y ), BoostSlowAxis( reflected.z ) );
		WorldPosition += contact.Normal * 0.03125f;
		PlayImpact( contact, BounceSound, impactEffect: false );
	}

	bool IsTripTarget( GameObject target )
	{
		if ( !target.IsValid() ) return false;
		var npc = target.GetComponentInParent<BaseNpc>();
		var actor = npc?.GameObject ?? target.GetComponentInParent<PlayerController>()?.GameObject;
		return actor.IsValid() && actor != Attacker && Npcs.HealthOf( actor ) is { Health: > 0 }
			&& (!npc.IsValid() || npc.GetDisposition( Attacker ) != Disposition.Friendly);
	}

	static float BoostSlowAxis( float speed )
	{
		if ( MathF.Abs( speed ) >= SlowAxisSpeed ) return speed;
		var sign = MathF.Abs( speed ) <= 0.001f ? (Game.Random.Int( 0, 1 ) == 0 ? -1 : 1) : MathF.Sign( speed );
		return speed + sign * BounceBoost;
	}
}
