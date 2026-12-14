using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleGroundPlacement : ParticleController
{
	[Property] public float Distance { get; set; } = 256;
	[Property] public float Offset { get; set; }
	[Property] public float RadiusOffset { get; set; }
	[Property] public bool AlignToNormal { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		var hit = Scene.Trace.Ray( p.Position, p.Position + Vector3.Down * Distance ).Run();
		if ( !hit.Hit ) return;
		p.StartPosition = p.Position = hit.EndPosition + hit.Normal * (Offset + p.StartScale * 0.5f * RadiusOffset);
		if ( AlignToNormal ) p.StartAngles = p.Angles = Rotation.LookAt( hit.Normal ).Angles();
	}
}
