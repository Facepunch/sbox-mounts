using System;

namespace Source1.Portal;

sealed class PortalBlast : Component
{
	Vector3 _start, _aim, _end, _normal;
	string _particlePrefix;
	float _arrival;
	TimeSince _age;
	bool _arrived;

	internal static void Spawn( bool orange, Vector3 start, Vector3 direction, Vector3 end, Vector3 normal )
	{
		var prefix = orange ? "portal_2_" : "portal_1_";
		var stream = MountedEffects.Spawn( prefix + "projectile_stream", new Transform( start, Rotation.LookAt( direction ) ), "portal" );
		if ( !stream.IsValid() ) return;
		var blast = stream.AddComponent<PortalBlast>();
		var distance = start.Distance( end );
		blast._particlePrefix = prefix;
		blast._start = start;
		blast._aim = start + direction * distance;
		blast._end = end;
		blast._normal = normal;
		blast._arrival = distance / 3000;
		blast._age = 0;
	}

	protected override void OnUpdate()
	{
		var t = Math.Clamp( _age / Math.Max( 0.1f, _arrival ), 0, 1 );
		WorldPosition = Vector3.Lerp( _start, Vector3.Lerp( _aim, _end, t ), t );
		if ( !_arrived && _age >= _arrival )
		{
			_arrived = true;
			if ( !_normal.IsNearZeroLength )
			{
				var tangent = Math.Abs( _normal.z ) < 0.99f ? Vector3.Up : (_aim - _start).Normal;
				tangent -= _normal * tangent.Dot( _normal );
				var rotation = Rotation.LookAt( tangent.IsNearZeroLength ? Vector3.Forward : tangent.Normal, _normal );
				MountedEffects.Spawn( _particlePrefix + "badsurface", new Transform( _end + _normal, rotation ), "portal" );
				if ( Sounds.Sound( "Portal.fizzle_invalid_surface", "portal" ) is { } sound ) Sound.Play( sound, _end );
			}
		}
		if ( t < 1 ) return;
		ITemporaryEffect.DisableLoopingEffects( GameObject );
		Destroy();
	}
}
