using Sandbox;

namespace Mgs2Tanker;

/// <summary>
/// Puts a player who has fallen out of the map (overboard, or through a gap in it) back at the map's start point, at
/// rest. The limit sits well below the bottom of the whole map, level and props together, so dropping to a lower
/// deck never triggers it.
/// </summary>
public sealed class Mgs2FallGuard : Component
{
	/// <summary>World height (inches) below which a player has left the map.</summary>
	[Property] public float Limit { get; set; }

	/// <summary>Where a fallen player goes back to: the map's start point.</summary>
	[Property] public Vector3 Home { get; set; }

	protected override void OnFixedUpdate()
	{
		foreach ( var player in Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.WorldPosition.z >= Limit ) continue;
			var body = player.GameObject;
			body.WorldPosition = Home;
			if ( body.GetComponent<Rigidbody>() is { } rb ) { rb.Velocity = Vector3.Zero; rb.AngularVelocity = Vector3.Zero; }
			body.Transform.ClearInterpolation();
			Log.Info( $"Fell out of the map: back to the start at {Home}" );
		}
	}
}
