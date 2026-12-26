using System;

namespace CrueltySquad;

/// <summary>
/// The fish tank at headquarters (Fish_Mesh.gd with aquarium on): each fish drifts at random within 2.5 m of the middle
/// and always faces the player, a little unsteadily.
/// </summary>
public sealed partial class CrueltySquadAquarium : Component
{
	public const float Bounds = 2.5f * 39.3701f;

	/// <summary>How many kinds of fish are in it.</summary>
	public const int Kinds = 8;

	[Property] public List<GameObject> Fish { get; set; } = [];

	float _time;

	protected override void OnUpdate()
	{
		if ( !Scene.Camera.IsValid() )
			return;
		_time += Time.Delta;
		var (sin, cos) = MathF.SinCos( _time );
		var target = Scene.Camera.WorldPosition + new Vector3( -sin, -sin, cos ) * 39.3701f;

		foreach ( var fish in Fish )
		{
			if ( !fish.IsValid() )
				continue;
			var step = new Vector3( Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ), Random.Shared.Float( -1, 1 ) ) * 39.3701f * Time.Delta * 0.1f;
			fish.LocalPosition = (fish.LocalPosition + step).Clamp( -Vector3.One * Bounds, Vector3.One * Bounds );
			fish.WorldRotation = Rotation.LookAt( target - fish.WorldPosition );
		}
	}
}
