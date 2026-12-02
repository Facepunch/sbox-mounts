namespace Source1;

/// <summary>Sets the initial sprite size from its spawn distance to the effect origin.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleDistanceSize : SourceParticleInitializer
{
	[Property] public Vector2 Distance { get; set; }
	[Property] public Vector2 Radius { get; set; }
	[Property] public bool ScaleInitial { get; set; }
	[Property] public bool OnlyInRange { get; set; }

	internal override void Initialize( Particle particle )
	{
		var distance = particle.Position.Distance( WorldPosition );
		if ( OnlyInRange && (distance < Distance.x || distance > Distance.y) ) return;
		var radius = SourceParticleMath.RemapClamped( distance, Distance.x, Distance.y, Radius.x, Radius.y );
		// Source stores radius. A relative scale already includes the sprite's full width.
		particle.StartScale = radius * (ScaleInitial ? particle.StartScale : 2);
		particle.Size = particle.StartScale;
	}
}
