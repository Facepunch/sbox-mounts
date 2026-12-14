using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleLine : ParticleController
{
	[Property] public LineRenderer Line { get; set; }

	float? width;
	Color? color;

	protected override void OnAfterStep( float delta )
	{
		if ( !Line.IsValid() ) return;
		var transform = Line.WorldTransform;
		var points = Line.VectorPoints ??= [];
		points.Clear();
		foreach ( var particle in ParticleEffect.Particles )
			points.Add( transform.PointToLocal( particle.Position ) );
		if ( points.Count == 0 ) return;
		var first = ParticleEffect.Particles[0];
		var tint = first.Color.WithAlpha( first.Alpha );
		if ( width != first.Size.x )
		{
			width = first.Size.x;
			Line.Width = first.Size.x;
		}
		if ( color != tint )
		{
			color = tint;
			Line.Color = tint;
		}
	}
}
