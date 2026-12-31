namespace CallOfDuty;

/// <summary>Smoke that nobody can look through, on the host. What it looks like is an effect that everyone plays.</summary>
[Hide]
public sealed class SmokeCloud : Component
{
	/// <summary>Seconds until it's thick, and until it's gone.</summary>
	const float Grows = 2, Lasts = 24;
	const float Radius = 170, Lift = 60;

	TimeSince _age = 0;

	protected override void OnFixedUpdate()
	{
		if ( Networking.IsHost && _age > Lasts ) GameObject.Destroy();
	}

	/// <summary>Whether smoke is between two places.</summary>
	internal static bool Hides( Scene scene, Vector3 from, Vector3 to )
	{
		foreach ( var cloud in scene.GetAllComponents<SmokeCloud>() )
		{
			var middle = cloud.WorldPosition + Vector3.Up * Lift;
			var way = to - from;
			float along = way.LengthSquared > 0.01f ? Math.Clamp( Vector3.Dot( middle - from, way ) / way.LengthSquared, 0, 1 ) : 0;
			if ( (from + way * along).Distance( middle ) < Radius * MathF.Min( 1, cloud._age / Grows ) ) return true;
		}
		return false;
	}
}
