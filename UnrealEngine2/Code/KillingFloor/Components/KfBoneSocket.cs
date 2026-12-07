using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// A point on one of a weapon model's bones (a muzzle or shell port), at a position in that bone's own space. It is a
/// child of the renderer's object, not of the bone object, and is placed from the renderer's own bone transform.
/// <para>
/// The view model is drawn squashed by a non-uniform scale (<see cref="KfWeapon"/>'s <c>PlaceViewModel</c>). The renderer
/// skins with that scale applied once, in the model's frame. Bone objects are nested, though, so the scale is applied
/// again in each rotated bone's frame. On the Single at 1.5× that put <c>tip</c> 50 in. ahead of the drawn barrel.
/// Working in model space applies the scale only once.
/// </para>
/// </summary>
[Title( "Killing Floor Bone Socket" )]
[Category( "Killing Floor" )]
[Icon( "push_pin" )]
public class KfBoneSocket : Component
{
	/// <summary>The weapon mesh this socket sits on. The socket is a child of its object.</summary>
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	/// <summary>KF's bone this socket follows.</summary>
	[Property] public string Bone { get; set; }
	/// <summary>The socket's position in the bone's own space, in the mesh's units.</summary>
	[Property] public Vector3 Offset { get; set; }

	/// <summary>Moves the socket onto its bone's current pose. Called each frame, and before anything reads it.</summary>
	public void Place()
	{
		if ( !Renderer.IsValid() || string.IsNullOrEmpty( Bone ) || !Renderer.TryGetBoneTransform( Bone, out var world ) ) return;
		// The native bone transform is right: back it into the renderer's model space, add the offset there, and let the
		// renderer's object apply its scale once.
		var frame = Renderer.WorldTransform;
		var position = frame.PointToLocal( world.Position );
		var rotation = frame.Rotation.Inverse * world.Rotation;
		LocalTransform = new Transform( position + rotation * Offset, rotation );
	}

	protected override void OnPreRender() => Place();
}
