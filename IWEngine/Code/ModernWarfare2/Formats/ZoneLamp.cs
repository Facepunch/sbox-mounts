using System;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>A light that shines by itself instead of being painted on the walls. The sun is one too.</summary>
public sealed class ZoneLamp
{
	const int Size = 72;

	/// <summary>All that a light can be.</summary>
	public enum Kind { None, Sun, Spot, Bulb }

	public Kind Shape { get; private init; }
	/// <summary>Three colours, as strong as when the map starts.</summary>
	public float[] Color { get; private init; }
	/// <summary>Where the light comes from: the way back to a sun, or against where a spot points.</summary>
	public float[] Way { get; private init; }
	public float[] Origin { get; private init; }
	/// <summary>Nothing further away gets any of it.</summary>
	public float Radius { get; private init; }
	/// <summary>The cosines of the angles where a spot ends, and up to where it's at its brightest.</summary>
	public float Outer { get; private init; }
	public float Inner { get; private init; }
	public float Exponent { get; private init; }

	internal static ZoneLamp[] Read( Zone zone, ZonePtr at )
	{
		if ( zone.Pointer( at.At( 16 ) ) is not { } first ) return [];
		var lamps = new ZoneLamp[zone.U32( at.At( 12 ) )];
		for ( int i = 0; i < lamps.Length; i++ )
		{
			var lamp = first.At( i * Size );
			float[] three( int from ) => [zone.F32( lamp.At( from ) ), zone.F32( lamp.At( from + 4 ) ), zone.F32( lamp.At( from + 8 ) )];
			lamps[i] = new()
			{
				Shape = (Kind)Math.Min( zone.U8( lamp ), (byte)Kind.Bulb ),
				Exponent = zone.U8( lamp.At( 2 ) ),
				Color = three( 4 ),
				Way = three( 16 ),
				Origin = three( 28 ),
				Radius = zone.F32( lamp.At( 40 ) ),
				Outer = zone.F32( lamp.At( 44 ) ),
				Inner = zone.F32( lamp.At( 48 ) )
			};
		}
		return lamps;
	}

	/// <summary>How much of its light a place gets, as in the game's shaders.</summary>
	/// <param name="nx">Which way the place faces.</param>
	public float Shine( float x, float y, float z, float nx, float ny, float nz )
	{
		if ( Shape == Kind.None ) return 0;
		if ( Shape == Kind.Sun ) return Math.Clamp( Way[0] * nx + Way[1] * ny + Way[2] * nz, 0, 1 );
		(x, y, z) = (Origin[0] - x, Origin[1] - y, Origin[2] - z);
		float far = MathF.Sqrt( x * x + y * y + z * z );
		if ( far >= Radius || far <= 0 ) return 0;
		(x, y, z) = (x / far, y / far, z / far);
		float shine = Math.Clamp( x * nx + y * ny + z * nz, 0, 1 ) * (1 - far / Radius);
		if ( Shape == Kind.Bulb || shine <= 0 ) return shine;
		float cone = Math.Clamp( (x * Way[0] + y * Way[1] + z * Way[2] - Outer) / MathF.Max( 0.0001f, Inner - Outer ), 0, 1 );
		return shine * MathF.Pow( cone, Exponent );
	}
}
