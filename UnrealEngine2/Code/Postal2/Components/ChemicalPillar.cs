using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class ChemicalPillar : Component
{
	[Property] public Vector3 Velocity { get; set; }
	[Property] public GameObject Ball { get; set; }
	float remaining = 0.3f;

	protected override void OnUpdate()
	{
		var step = System.MathF.Min( remaining, Time.Delta );
		var end = WorldPosition + Velocity * step;
		var hit = Scene.Trace.Ray( WorldPosition, end ).WithoutTags( "trigger" ).Run();
		WorldPosition = hit.Hit ? hit.EndPosition : end;
		remaining -= step;
		if ( remaining > 0 && !hit.Hit && !hit.StartedSolid ) return;
		Ball.Clone( WorldPosition );
		Enabled = false;
	}
}
