namespace GoldSrc;

internal static class ScreenEffects
{
	// GoldSrc sends screen effect parameters as unsigned 16-bit fixed-point values.
	internal static float FixedUnsigned16( float value, int scale ) =>
		(int)System.Math.Clamp( value * scale, 0f, ushort.MaxValue ) / (float)scale;

	internal static void Shake( Scene scene, Vector3 center, float amplitude, float frequency, float duration, float radius )
	{
		amplitude = FixedUnsigned16( amplitude, 4096 );
		duration = FixedUnsigned16( duration, 4096 );
		frequency = FixedUnsigned16( frequency, 256 );
		if ( amplitude == 0 || duration == 0 ) return;
		foreach ( var player in scene.GetAllComponents<PlayerController>() )
		{
			if ( radius > 0 && player.WorldPosition.DistanceSquared( center ) >= radius * radius ) continue;
			using ( Rpc.FilterInclude( player.Network.Owner ?? Connection.Local ) )
				ShakeCamera( player, amplitude, frequency, duration );
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void ShakeCamera( PlayerController player, float amplitude, float frequency, float duration )
	{
		if ( !player.IsValid() || player.IsProxy || !player.IsOnGround || player.Scene.Camera is not { } camera ) return;
		camera.AddShake( amplitude, frequency, duration );
	}
}
