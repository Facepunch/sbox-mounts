using System;

namespace Source1;

/// <summary>SpriteCard limits the sprite radius to a fraction of the distance to the eye.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleSpriteSize : ParticleController
{
	[Property] public Vector2 RadiusRange { get; set; } = new( 0, 20 );

	protected override void OnAfterStep( float delta )
	{
		var camera = Scene.Camera;
		if ( !camera.IsValid() ) return;
		var eye = camera.View.Position;
		foreach ( var particle in ParticleEffect.Particles )
		{
			var diameter = particle.Size.x;
			if ( diameter <= 0 ) continue;
			var distance = particle.Position.Distance( eye ) * 2;
			var size = MathF.Min( MathF.Max( diameter, RadiusRange.x * distance ), RadiusRange.y * distance );
			particle.Size *= size / diameter;
		}
	}
}
