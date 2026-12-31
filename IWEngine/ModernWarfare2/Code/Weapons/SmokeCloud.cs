namespace ModernWarfareTwo;

/// <summary>Smoke that soldiers can't see through. What it looks like is up to its effect.</summary>
[Hide]
public sealed class SmokeCloud : Component
{
	const float Radius = 130, Height = 60, GrowTime = 2.5f, LifeTime = 32;

	TimeSince _age;

	internal static void Add( Scene scene, Vector3 at )
	{
		var place = scene.CreateObject( true );
		place.Name = "Smoke";
		place.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		place.WorldPosition = at + Vector3.Up * Height;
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
			var middle = cloud.WorldPosition;
			var way = to - from;
			float along = way.LengthSquared > 1 ? Math.Clamp( Vector3.Dot( middle - from, way ) / way.LengthSquared, 0, 1 ) : 0;
			if ( (from + way * along).Distance( middle ) < Radius * MathF.Min( 1, cloud._age / GrowTime ) ) return true;
		}
		return false;
	}
}
