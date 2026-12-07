using Sandbox;

namespace UnrealEngine2.KillingFloor.Components;

/// <summary>
/// Marks a weapon prefab's icon-only model: the gun's upright third-person mesh, turned side-on to the spawn menu's
/// thumbnail camera. KF's pickup meshes lie flat and point every which way, so they make poor icons.
/// <para>
/// The engine renders a prefab's thumbnail by spawning it into a scene of its own (<see cref="ThumbnailScene"/>), with
/// its components running. There this removes the root's pickup mesh and keeps the icon; anywhere else (a spawned
/// weapon) it removes the icon, and <see cref="KfWeapon"/> shows the pickup mesh, which the prefab leaves hidden so the
/// spawn menu's placement preview draws only the icon.
/// </para>
/// </summary>
[Title( "Killing Floor Spawn Menu Icon" )]
[Category( "Killing Floor" )]
[Icon( "photo_camera" )]
public sealed class KfSpawnMenuIcon : Component
{
	/// <summary>The name of the scene the engine renders prefab thumbnails in (<c>RenderGameObjectToBitmap</c>).</summary>
	const string ThumbnailScene = "RenderGameObjectToBitmap";

	protected override void OnAwake()
	{
		if ( Scene?.Name != ThumbnailScene )
		{
			GameObject.Destroy();
			return;
		}
		foreach ( var pickup in GameObject.Root.Components.GetAll<ModelRenderer>( FindMode.InSelf ) )
			pickup.Destroy();
	}
}
