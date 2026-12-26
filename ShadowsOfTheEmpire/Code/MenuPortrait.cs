using Sandbox;

namespace ShadowsOfTheEmpire;

internal static class MenuPortrait
{
	// Only prefab builders choose a view. Troopers and Fett already have
	// the 135 degree turn in Rig.Preview. Leave gameplay transforms alone.
	internal static void Frame( GameObject root, float yaw, float pitch = 8 )
	{
		var camera = new GameObject( root, true, "Thumbnail" );
		camera.LocalRotation = Rotation.From( pitch, yaw, 0 );
		camera.AddComponent<ThumbnailCamera>().FitToBounds = true;
	}
}
