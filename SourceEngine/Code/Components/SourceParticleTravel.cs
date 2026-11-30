namespace Source1;

/// <summary>Sets a particle's velocity and lifetime to travel from its spawn position to control point one.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleTravel : Component
{
	[Property] public float Speed { get; set; }
	[Property] public float StartOffset { get; set; }
	[Property] public float EndOffset { get; set; }
	internal void SetEndPoint( Vector3 end )
	{
		var effect = GetComponent<ParticleEffect>( true );
		var direction = (end - WorldPosition).Normal;
		end += direction * EndOffset;
		WorldPosition += (end - WorldPosition).Normal * StartOffset;
		var delta = end - WorldPosition;
		effect.InitialVelocity = delta.Normal * Speed;
		effect.Lifetime = delta.Length / Speed;
	}
}
