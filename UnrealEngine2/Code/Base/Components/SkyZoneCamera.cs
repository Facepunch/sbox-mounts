using Sandbox;

namespace UnrealEngine2.Base;

public sealed class SkyZoneCamera : Component, ICameraModifier
{
	[Property] public Vector3 Origin { get; set; }

	void ICameraModifier.PostCameraSetup( CameraComponent camera, in CameraView view )
	{
		// A sky zone follows view rotation while its viewpoint stays at the authored origin.
		if ( camera == Scene.Camera ) WorldPosition = view.Position - Origin;
	}
}
