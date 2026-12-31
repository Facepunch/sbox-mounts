using System;
using System.Runtime.CompilerServices;

namespace FromSoftware;

/// <summary>What each triangle of a piece of ground is made of.</summary>
sealed class GroundMap( Vector3[] vertices, int[] indices, byte[] kinds )
{
	/// <summary>Those of the models that are still in use.</summary>
	static readonly ConditionalWeakTable<Model, GroundMap> all = new();
	internal static void Keep( Model model, GroundMap map ) => all.AddOrUpdate( model, map );
	internal static GroundMap Find( Model model ) => model is not null && all.TryGetValue( model, out var map ) ? map : null;

	/// <summary>Whether all of it is made of the same.</summary>
	readonly byte? only = kinds.Length > 0 && kinds.AsSpan().IndexOfAnyExcept( kinds[0] ) < 0 ? kinds[0] : null;

	/// <summary>How far from a triangle a place still counts as on it.</summary>
	const float Near = 12;

	/// <summary>What is under a place on it, relative to the piece.</summary>
	public int At( Vector3 place )
	{
		if ( only is { } kind ) return kind;
		var (best, nearest) = ((byte)0, Near);
		for ( var i = 0; i + 2 < indices.Length; i += 3 )
		{
			Vector3 a = vertices[indices[i]], b = vertices[indices[i + 1]], c = vertices[indices[i + 2]];
			if ( place.x < a.x && place.x < b.x && place.x < c.x || place.x > a.x && place.x > b.x && place.x > c.x ) continue;
			if ( place.y < a.y && place.y < b.y && place.y < c.y || place.y > a.y && place.y > b.y && place.y > c.y ) continue;

			// Where a line straight down through the place meets it
			var area = (b.x - a.x) * (c.y - a.y) - (c.x - a.x) * (b.y - a.y);
			if ( MathF.Abs( area ) < 0.0001f ) continue;
			var v = ((place.x - a.x) * (c.y - a.y) - (c.x - a.x) * (place.y - a.y)) / area;
			var w = ((b.x - a.x) * (place.y - a.y) - (place.x - a.x) * (b.y - a.y)) / area;
			if ( v < 0 || w < 0 || v + w > 1 ) continue;
			var distance = MathF.Abs( a.z + (b.z - a.z) * v + (c.z - a.z) * w - place.z );
			if ( distance < nearest ) (best, nearest) = (kinds[i / 3], distance);
		}

		return best;
	}
}
