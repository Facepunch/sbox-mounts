using System;

namespace Source1.Portals;

sealed class PortalBlast : Component
{
	Vector3 _start, _aim, _end;
	float _duration;
	TimeSince _age;

	internal static void Spawn( string mount, bool orange, Vector3 start, Vector3 direction, Vector3 end, float delay )
	{
		var name = orange ? "portal_2_projectile_stream" : "portal_1_projectile_stream";
		// The trail's initial velocity is authored along the emitter's local forward axis.
		var stream = MountedEffects.Spawn( name, new Transform( start, Rotation.LookAt( direction ) ), mount );
		if ( !stream.IsValid() ) return;

		// A full-length trail at birth can extend back past the muzzle and through the camera.
		// Grow it at most as fast as the particle travels.
		foreach ( var sprite in stream.GetComponentsInChildren<ParticleSpriteRenderer>() )
		{
			if ( !sprite.VelocityStretch ) continue;
			var time = sprite.StretchTime;
			sprite.StretchFadeIn = Math.Max( sprite.StretchFadeIn, Math.Max( time.ConstantA, time.ConstantB ) );
		}

		var blast = stream.AddComponent<PortalBlast>();
		blast._start = start;
		blast._aim = start + direction * start.Distance( end );
		blast._end = end;
		blast._duration = Math.Max( 0.1f, delay );
		blast._age = 0;
	}

	protected override void OnUpdate()
	{
		// Bend the stream toward the fitted spot and emit one last frame there.
		if ( _duration > 0 )
		{
			var t = Math.Clamp( _age / _duration, 0, 1 );
			WorldPosition = Vector3.Lerp( _start, Vector3.Lerp( _aim, _end, t ), t );
			if ( t >= 1 ) _duration = 0;
			return;
		}
		MountedEffects.StopEmission( GameObject );
		Destroy();
	}
}
