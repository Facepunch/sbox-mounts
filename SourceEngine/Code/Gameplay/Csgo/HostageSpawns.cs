using System;

namespace Source1.Csgo;

internal static class HostageSpawns
{
	// The classic game picks two compatible points. Keep the selection stable across clients importing the same BSP.
	internal static IEnumerable<MapEntity> Select( List<MapEntity> points )
	{
		var random = new Random( points[0].Integer( "hammerid" ) );
		var ranked = points.Select( point => (Point: point, Weight: point.Number( "HostageSpawnRandomFactor", 1 ),
			Groups: point.Values.Where( kv => kv.Key.StartsWith( "HostageSpawnExclusionGroup", StringComparison.OrdinalIgnoreCase ) && kv.Value == "1" )
				.Select( kv => kv.Key ).ToHashSet( StringComparer.OrdinalIgnoreCase )) )
			.Where( p => p.Weight > 0 )
			.OrderBy( p => -Math.Log( 1 - random.NextDouble() ) / p.Weight ).ToArray();

		for ( var i = 0; i < ranked.Length; i++ )
			for ( var j = i + 1; j < ranked.Length; j++ )
			{
				if ( ranked[i].Groups.Overlaps( ranked[j].Groups ) ) continue;
				yield return ranked[i].Point;
				yield return ranked[j].Point;
				yield break;
			}
		if ( ranked.Length > 0 ) yield return ranked[0].Point;
	}
}
