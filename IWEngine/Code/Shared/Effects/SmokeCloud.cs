namespace IWEngine;

/// <summary>Smoke that soldiers can't see through. What it looks like is up to its effect.</summary>
[Hide]
public sealed class SmokeCloud : Component
{
	const float UsualLift = 60;

	/// <summary>How far it reaches, and how high above this place its middle is.</summary>
	internal float Radius { get; set; } = 130;
	internal float Lift { get; set; }
	/// <summary>Seconds until it's thick, and until it's gone.</summary>
	internal float GrowTime { get; set; } = 2.5f;
	internal float LifeTime { get; set; } = 32;

	TimeSince _age;

	internal static void Add( Scene scene, Vector3 at )
	{
		var place = scene.CreateObject( true );
		place.Name = "Smoke";
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		place.WorldPosition = at + Vector3.Up * UsualLift;
		place.AddComponent<SmokeCloud>();
	}

	protected override void OnStart() => _age = 0;

	protected override void OnUpdate()
	{
		if ( _age > LifeTime ) GameObject.Destroy();
	}

	/// <summary>Whether there's smoke between two places.</summary>
	internal static bool Hides( Scene scene, Vector3 from, Vector3 to )
	{
		foreach ( var cloud in scene.GetAllComponents<SmokeCloud>() )
		{
			var middle = cloud.WorldPosition + Vector3.Up * cloud.Lift;
			var way = to - from;
			float along = way.LengthSquared > 1 ? Math.Clamp( Vector3.Dot( middle - from, way ) / way.LengthSquared, 0, 1 ) : 0;
			if ( (from + way * along).Distance( middle ) < cloud.Radius * MathF.Min( 1, cloud._age / cloud.GrowTime ) ) return true;
		}
		return false;
	}
}
