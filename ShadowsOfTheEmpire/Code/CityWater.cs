using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

internal sealed partial class LevelData
{
	// DATA25 TxAn 3. Inspection and campaign use the same material.
	internal Vector4 CityFlow()
	{
		var track = ReadGroups().Find( g => g.Type == 0x5478416e );
		Require( track.Count == 4 && track.Stride == 116 );
		int p = objectOrigin + track.Offset + 3 * track.Stride;
		Require( Big( p + 4 ) == 0x10000 && Big( p + 88 ) == 0x070000a9 );
		int m = Pointer( header + 44 ) + 169 * 12;
		Require( Word( m ) == 12 && Word( m + 4 ) == 0 );
		int d = Pointer( m + 8 );
		Require( Word( d + 8 ) == 1043 && Word( d ) == 0x01000100 );
		for ( int i = 0; i < Count; i++ )
			if ( Picture( i ) == 1043 ) Require( Pointer( Record( i ) + 36 ) == m );
		var rate = Position( p + 100, true );
		return new Vector4( rate.x, rate.y, Word( d ) & 65535, Word( d ) >> 16 );
	}
}

// Local presentation state. No collision or oxygen decisions depend on this.
public sealed class CityWater : Component
{
	[Property] public Vector4 Flow { get; set; }
	int u, v;

	// 498FA0, 408080 and 4AD1C8 truncate each update before wrapping.
	static int Step( int start, float rate, int size, double dt )
	{
		int end = (int)(start + size * (double)(float)(rate * dt));
		return end > size ? end - size : end < 0 ? end + size : end;
	}

	// 48FA81 and 48FAC8 divide the first command word by the bound
	// picture dimensions. Picture 1043 is 64x64 (Steam file 2964E0+28).
	// Material 169 wraps at 256 quarter-texels, exactly one texture.
	internal static float Offset( int word ) => word * .25f / 64;

	internal void Advance( double seconds )
	{
		if ( Flow.z <= 0 || Flow.w <= 0 || seconds <= 0 ) return;
		double dt = Math.Clamp( seconds, .02, .125 );
		u = Step( u, Flow.x, (int)Flow.z, dt );
		v = Step( v, Flow.y, (int)Flow.w, dt );
		float offset = Offset( u );
		Scene.RenderAttributes.Set( "SoteCityUV", new Vector4( offset, offset, 0, 0 ) );
	}

	// 496A09 limits a PC simulation update, not every host render frame.
	// Above 50 Hz retain sub-tick time locally. Keep slower PC steps intact.
	double remainder;
	internal static double Elapsed( ref double pending, double seconds )
	{
		if ( seconds <= 0 ) return 0;
		if ( seconds >= .02 ) return Math.Min( seconds, .125 );
		pending += seconds;
		if ( pending < .02 ) return 0;
		pending -= .02;
		return .02;
	}

	protected override void OnUpdate() => Advance( Elapsed( ref remainder, Time.Delta ) );
	protected override void OnDisabled()
	{
		remainder = 0;
		u = v = 0;
		Scene.RenderAttributes.Set( "SoteCityUV", Vector4.Zero );
	}
}
