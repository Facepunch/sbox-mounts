using System;

namespace Source1.JabroniBrawl;

public sealed class CrowbarRocket : RocketProjectile
{
	TimeUntil _nextDeviation;

	protected override string FlightSound => "JB.Projectile.RocketCrowbarRocket.Flight";
	protected override string ExplosionSound => "JB.Projectile.RocketCrowbarRocket.Explode";

	protected override void OnStart()
	{
		base.OnStart();
		_nextDeviation = 0.05f;
	}

	protected override void Steer()
	{
		if ( _nextDeviation > 0 ) return;
		_nextDeviation += 0.05f;
		var angles = WorldRotation.Angles() + new Angles( Random.Shared.Float( -5, 5 ), Random.Shared.Float( -7, 7 ), 0 );
		Velocity = angles.ToRotation().Forward * Velocity.Length;
	}

	protected override float BlastImpulse( GameObject target, float damage ) => 50000 * (damage / Damage);
}
