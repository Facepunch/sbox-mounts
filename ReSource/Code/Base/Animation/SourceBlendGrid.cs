using System;
using Sandbox.Animation;

namespace Respawn;

internal static class SourceBlendGrid
{
	internal static GraphBuilder.Node Build( GraphBuilder builder, SourceModelSequenceData sequence,
		Func<SourceModelSequenceData.BlendAxis, GraphBuilder.Node> parameter, Func<string, GraphBuilder.Node> sample, bool? forceLoop = null )
	{
		var loop = forceLoop ?? sequence.Looping;
		var x = sequence.BlendAxes[0];
		GraphBuilder.Node Row( int row )
		{
			var blend = builder.BlendSpace( parameter( x ), looping: loop );
			for ( var i = 0; i < x.Positions.Length; i++ )
				blend.Add( x.Positions[i], sample( sequence.BlendGrid[i + row * x.Positions.Length] ) );
			return blend;
		}
		if ( sequence.BlendAxes.Length == 1 )
			return Row( 0 );
		var y = sequence.BlendAxes[1];
		// Native 2D blend spaces store vertex indices in a byte.
		if ( sequence.BlendGrid.Length > byte.MaxValue + 1 )
		{
			var rows = builder.BlendSpace( parameter( y ), looping: loop );
			for ( var j = 0; j < y.Positions.Length; j++ )
				rows.Add( y.Positions[j], Row( j ) );
			return rows;
		}

		var width = x.Positions.Length;
		var height = y.Positions.Length;
		var points = new Vector2[width * height];
		var triangles = new List<int>( (width - 1) * (height - 1) * 6 );
		for ( var row = 0; row < height; row++ )
		for ( var col = 0; col < width; col++ )
		{
			var a = row * width + col;
			points[a] = new( x.Positions[col], y.Positions[row] );
			if ( row == height - 1 || col == width - 1 ) continue;

			var b = a + 1;
			var c = a + width;
			var d = c + 1;
			if ( ((row + col) & 1) == 0 )
				triangles.AddRange( [a, b, d, d, c, a] );
			else
				triangles.AddRange( [c, a, b, b, d, c] );
		}

		var hull = new List<int>();
		for ( var col = 0; col < width; col++ ) hull.Add( col );
		for ( var row = 1; row < height; row++ ) hull.Add( row * width + width - 1 );
		for ( var col = width - 2; col >= 0; col-- ) hull.Add( (height - 1) * width + col );
		for ( var row = height - 2; row >= 0; row-- ) hull.Add( row * width );

		return builder.BlendSpace2D( parameter( x ), parameter( y ), new GraphBuilder.BlendSpace2DSettings
		{
			Sources = sequence.BlendGrid.Select( sample ).ToArray(),
			Positions = points, Indices = triangles, HullIndices = hull, Looping = loop
		} );
	}
}
