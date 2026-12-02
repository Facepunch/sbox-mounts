namespace Source1;

/// <summary>Samples nearby surfaces at the emitter and shares its repulsion vector with authored children.</summary>
[Category( "Source 1" )]
public sealed class SourceParticleWorldRepulsion : SourceParticleInitializer
{
	[Property] public SourceParticleWorldRepulsion Source { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float Distance { get; set; }
	[Property] public Vector3 Minimum { get; set; }
	[Property] public Vector3 Maximum { get; set; }
	[Property] public bool OffsetOnly { get; set; }
	[Property] public bool ScaleWithRadius { get; set; }

	static readonly Vector3[] Directions = [Vector3.Forward, Vector3.Backward, Vector3.Left, Vector3.Right, Vector3.Up, Vector3.Down];
	float _lastSample = float.NegativeInfinity;
	Vector3 _repulsion;

	internal override void Initialize( Particle particle )
	{
		if ( !Source.IsValid() && _lastSample != Time.Now )
		{
			_lastSample = Time.Now;
			var origin = WorldTransform.PointToWorld( Offset );
			var direction = Vector3.Zero;
			float strength = 0;
			foreach ( var axis in Directions )
			{
				var hit = Scene.Trace.Ray( origin, origin + axis * Distance ).WithoutTags( "trigger" ).Run();
				var blocked = hit.StartedSolid ? 1 : 1 - hit.Fraction;
				direction -= axis * blocked;
				strength += blocked;
			}
			_repulsion = direction.Normal * strength;
		}

		var field = Source.IsValid() ? Source._repulsion : _repulsion;
		var offset = field * (Minimum + (Maximum - Minimum) * field.Length);
		if ( ScaleWithRadius ) offset *= particle.StartScale * 0.5f;
		particle.StartPosition += offset;
		particle.Position += offset;
		// Source adds a displacement without moving the previous position in acceleration mode.
		if ( !OffsetOnly && Time.Delta > 0 ) particle.Velocity += offset / Time.Delta;
	}
}
