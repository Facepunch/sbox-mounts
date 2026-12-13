using Sandbox.Rendering;
using System;

namespace Quake;

internal struct IntermissionView
{
	private CameraComponent filtered;

	internal static void Apply( GameObject viewpoint, ref CameraView view )
	{
		float time = Time.Now;
		var sway = new Angles( 0.3f * MathF.Sin( time ), 0.3f * MathF.Sin( 2 * time ), 0.1f * MathF.Sin( 0.5f * time ) );
		view.Position = viewpoint.WorldPosition;
		view.Rotation = Rotation.From( viewpoint.WorldRotation.Angles() + sway );
	}

	internal void SetCamera( CameraComponent camera )
	{
		if ( filtered == camera ) return;
		if ( filtered.IsValid() ) filtered.RenderExcludeTags.Remove( "viewmodel" );
		filtered = null;
		if ( !camera.IsValid() || camera.RenderExcludeTags.Has( "viewmodel" ) ) return;
		camera.RenderExcludeTags.Add( "viewmodel" );
		filtered = camera;
	}
}
