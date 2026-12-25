using Sandbox;

namespace SourceEngine2.Base;

[Hide]
sealed class ParticleGroundPlacement : ParticleController
{
	public enum TraceMiss { TraceEnd, KeepPosition, Kill }

	[Property] public TraceMiss OnMiss { get; set; }
	[Property] public float Distance { get; set; } = 128;
	[Property] public bool OffsetOnHitOnly { get; set; }
	[Property] public float Offset { get; set; }
	[Property] public float RadiusOffset { get; set; }
	[Property] public bool AlignToNormal { get; set; }

	protected override void OnParticleCreated( Particle p )
	{
		var end = p.Position + Vector3.Down * Distance;
		var hit = Scene.Trace.Ray( p.Position, end ).Run();
		if ( !hit.Hit && OnMiss != TraceMiss.TraceEnd )
		{
			if ( OnMiss == TraceMiss.Kill ) p.Kill();
			return;
		}

		var position = hit.Hit ? hit.EndPosition : end;
		if ( hit.Hit || !OffsetOnHitOnly )
			position += (hit.Hit ? hit.Normal : Vector3.Up) * (Offset + p.StartScale * 0.5f * RadiusOffset);

		p.StartPosition = p.Position = position;
		if ( hit.Hit && AlignToNormal ) p.StartAngles = p.Angles = Rotation.LookAt( hit.Normal ).Angles();
	}
}
