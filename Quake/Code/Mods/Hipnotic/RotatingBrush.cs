namespace Quake.Mods.Hipnotic;

public abstract class RotatingBrush : Component
{
	[Property] public List<GameObject> Walls { get; set; } = [];
	[Property] public float ContactDamage { get; set; }
	internal TimeUntil NextDamage;
	private Vector3[] offsets;

	protected override void OnStart()
	{
		offsets = Walls.Select( wall => wall.IsValid() ? wall.WorldPosition - WorldPosition : Vector3.Zero ).ToArray();
	}

	protected void Turn( Angles angles )
	{
		WorldRotation = Rotation.From( angles );
		// Hipnotic moves each wall's center around the pivot while keeping the collision axes fixed.
		for ( int i = 0; i < Walls.Count; i++ )
			if ( Walls[i].IsValid() ) Walls[i].WorldPosition = WorldPosition + WorldRotation * offsets[i];
	}
}
