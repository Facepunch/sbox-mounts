using System;
using System.Collections.Generic;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>
/// Cuts triangles that fade from corner to corner into strips that are the same all over, as the engine can only make all of
/// a surface see-through.
/// </summary>
public static class Bands
{
	public const int Count = 10;

	/// <summary>How much is left of everything in a strip, from 0 to 1.</summary>
	public static float ShareOf( int band ) => (band + 0.5f) / Count;

	/// <returns>For each strip, corners that make up its triangles.</returns>
	public static List<WorldVertex>[] Cut( WorldVertex[] all, IReadOnlyList<int> triangles )
	{
		var bands = new List<WorldVertex>[Count];
		var (shape, above, below) = (new List<WorldVertex>(), new List<WorldVertex>(), new List<WorldVertex>());
		for ( int i = 0; i + 2 < triangles.Count; i += 3 )
		{
			var (a, b, c) = (all[triangles[i]], all[triangles[i + 1]], all[triangles[i + 2]]);
			if ( a.A == 0 && b.A == 0 && c.A == 0 ) continue;
			int first = Math.Min( a.A, Math.Min( b.A, c.A ) ) * Count / 256, last = Math.Max( a.A, Math.Max( b.A, c.A ) ) * Count / 256;
			above.Clear();
			above.AddRange( [a, b, c] );
			for ( int band = first; band <= last; band++ )
			{
				(shape, above) = (above, shape);
				if ( band < last ) Split( shape, (band + 1) * 256f / Count, below, above );
				var own = band < last ? below : shape;
				for ( int j = 1; j + 1 < own.Count; j++ ) (bands[band] ??= []).AddRange( [own[0], own[j], own[j + 1]] );
			}
		}
		return bands;
	}

	static void Split( List<WorldVertex> shape, float edge, List<WorldVertex> below, List<WorldVertex> above )
	{
		below.Clear();
		above.Clear();
		for ( int i = 0; i < shape.Count; i++ )
		{
			var (a, b) = (shape[i], shape[(i + 1) % shape.Count]);
			(a.A < edge ? below : above).Add( a );
			if ( a.A < edge == b.A < edge ) continue;
			var middle = Mix( a, b, (edge - a.A) / (b.A - a.A) );
			below.Add( middle );
			above.Add( middle with { A = (byte)Math.Min( 255, MathF.Ceiling( edge ) ) } );
		}
	}

	static WorldVertex Mix( WorldVertex a, WorldVertex b, float share )
	{
		float mix( float x, float y ) => x + (y - x) * share;
		return new( a.Position * (1 - share) + b.Position * share, a.Normal * (1 - share) + b.Normal * share, a.Along * (1 - share) + b.Along * share, a.Mirrored, mix( a.U, b.U ), mix( a.V, b.V ), mix( a.LightU, b.LightU ), mix( a.LightV, b.LightV ),
			(byte)mix( a.R, b.R ), (byte)mix( a.G, b.G ), (byte)mix( a.B, b.B ), (byte)mix( a.A, b.A ) );
	}
}
