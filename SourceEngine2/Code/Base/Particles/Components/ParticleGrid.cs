using Sandbox;
using System;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleGrid : ParticleController
{
	[Property] public Vector3Int Count { get; set; } = new( 1, 1, 1 );
	[Property] public Vector3 Spacing { get; set; } = Vector3.One;
	[Property] public bool Center { get; set; } = true;

	int next;

	protected override void OnEnabled()
	{
		base.OnEnabled();
		next = 0;
	}

	protected override void OnParticleCreated( Particle p )
	{
		var x = Math.Max( 1, Count.x );
		var y = Math.Max( 1, Count.y );
		var z = Math.Max( 1, Count.z );
		var index = next++;
		var cell = new Vector3( index % x, index / x % y, index / x / y % z );
		if ( Center ) cell -= new Vector3( x - 1, y - 1, z - 1 ) * 0.5f;
		p.StartPosition = p.Position = WorldTransform.PointToWorld( cell * Spacing );
	}
}
