using System.Linq;
using Sandbox;

namespace Mgs2Tanker;

/// <summary>
/// A door that opens when someone walks up to it, as MGS2's do: within <see cref="Reach"/> of a player (or, with
/// none, the camera) it is hidden and lets them through; it shuts again once they've gone. The game's door motions
/// aren't decoded, so it doesn't swing or slide: it simply opens.
/// </summary>
public sealed class Mgs2Door : Component
{
	/// <summary>How near (inches, about 2.5 m across and 2 m up or down) someone opens the door.</summary>
	[Property] public float Reach { get; set; } = 100;

	bool _open;
	Vector3? _centre;   // taken while shown: a hidden renderer's bounds can't be relied on

	protected override void OnFixedUpdate()
	{
		var people = Scene.GetAllComponents<PlayerController>().Select( p => p.WorldPosition + Vector3.Up * 32 ).ToList();
		if ( people.Count == 0 && Scene.Camera is { } cam ) people.Add( cam.WorldPosition );
		Check( people );
	}

	/// <summary>Where the door is (world space, its model's centre), or null before it has a model.</summary>
	public Vector3? Centre
	{
		get
		{
			if ( _centre is null && GetComponentInChildren<ModelRenderer>( true ) is { Enabled: true } r ) _centre = r.Bounds.Center;
			return _centre;
		}
	}

	/// <summary>Opens the door if any of <paramref name="people"/> (world positions) is within reach, else shuts it.</summary>
	public void Check( System.Collections.Generic.IEnumerable<Vector3> people )
	{
		if ( Centre is not { } centre ) return;
		bool near = people.Any( p => (p - centre).WithZ( 0 ).Length < Reach && System.MathF.Abs( p.z - centre.z ) < Reach );
		if ( near == _open ) return;
		_open = near;
		foreach ( var r in GetComponentsInChildren<ModelRenderer>( true ) ) r.Enabled = !near;
		foreach ( var c in GetComponentsInChildren<Collider>( true ) ) c.Enabled = !near;
	}

	/// <summary>Whether the door is open now.</summary>
	public bool IsOpen => _open;
}
