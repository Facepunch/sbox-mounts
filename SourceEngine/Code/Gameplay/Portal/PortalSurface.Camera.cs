using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	(ulong Frame, float Distance) _captureNear = (ulong.MaxValue, 0);
	ulong _redirectFrame = ulong.MaxValue;
	bool RedirectingEye => _redirectFrame == Application.FrameCount;

	int ICameraModifier.CameraOrder => 150;

	// Redirect the eye before weapons capture their view. The eye and hull
	// center can be on opposite sides, particularly at a floor portal.
	void ICameraModifier.ModifyCamera( CameraComponent camera, ref CameraView view )
	{
		if ( camera != Scene.Camera || !IsLinked ) return;
		if ( !camera.RenderExcludeTags.Has( NestedTag ) ) camera.RenderExcludeTags.Add( NestedTag );
		RedirectEye( camera, ref view );
	}

	void RedirectEye( CameraComponent camera, ref CameraView view )
	{
		var local = Aperture.PointToLocal( view.Position );
		if ( local.x < -Size.HalfHeight ) return;

		// The hull can cross at its centre while the eye is above a curved
		// edge. Follow the travelling player even when the interpolated eye
		// is still on the entry side of the wall.
		PlayerController player = null;
		foreach ( var traveller in _owned.Values )
		{
			var candidate = traveller.Player;
			if ( !InsideViewer( candidate, view.Position, HalfHeight ) ) continue;
			player = candidate;
			FitEye( player, camera, ref view, ref local );
			break;
		}

		if ( local.x >= 0 )
		{
			FitNearPlane( camera, ref view, local );
			return;
		}
		if ( !player.IsValid() && local.x >= -view.ZNear && InsideOpening( local ) )
		{
			// The eye can cross between physics steps, before the body has a contact.
			foreach ( var candidate in Scene.GetAllComponents<PlayerController>() )
			{
				if ( candidate.IsProxy || candidate.ThirdPerson || candidate.EyeTransform.Position.Distance( view.Position ) > view.ZNear ) continue;
				player = candidate;
				break;
			}
		}
		if ( !player.IsValid() ) return;
		_redirectFrame = Application.FrameCount;
		player.GetComponent<ViewModelMotion>()?.RedirectView( ThroughRotation );
		var through = Through( view.Transform );
		view.Position = through.Position;
		view.Rotation = through.Rotation;
		Linked.FitNearPlane( camera, ref view, Linked.Aperture.PointToLocal( through.Position ) );
	}

	// Reserve space for the normal first-person near plane at the rim.
	// Ease in over a body width and apply the same correction on either
	// side. The portal transform preserves the normalized radius and depth.
	void FitEye( PlayerController player, CameraComponent camera, ref CameraView view, ref Vector3 eye )
	{
		var distance = MathF.Abs( eye.x );
		var width = player.BodyRadius * 2;
		if ( distance >= width ) return;

		var radius = new Vector2( eye.y / Size.HalfWidth, eye.z / Size.HalfHeight ).Length;
		if ( radius <= ViewRadius * ClearRadius ) return;
		var reach = PortalView.NearPlaneDiagonal( camera, view.FieldOfView );
		var limit = MathF.Max( ViewRadius * ClearRadius, ViewRadius - reach / Size.HalfWidth );
		if ( radius <= limit ) return;

		var t = 1 - distance / width;
		var scale = 1 - (1 - limit / radius) * t * t * (3 - 2 * t);
		eye.y *= scale;
		eye.z *= scale;
		view.Position = Aperture.PointToWorld( eye );
	}

	// Keep the near plane's farthest corner on this side of the wall.
	// Otherwise a strip of wall can pass the depth test in front of the cap.
	void FitNearPlane( CameraComponent camera, ref CameraView view, Vector3 eye )
	{
		if ( camera.Orthographic || camera.CustomProjectionMatrix.HasValue ) return;
		var diagonal = PortalView.NearPlaneDiagonal( camera, view.FieldOfView );
		var radius = view.ZNear * diagonal;
		if ( eye.x >= radius || MathF.Abs( eye.y ) > Size.HalfWidth + radius || MathF.Abs( eye.z ) > Size.HalfHeight + radius ) return;

		// Only the main view needs to draw the opening this close. Preserve
		// the original depth range for the room beyond it.
		if ( _captureNear.Frame != Application.FrameCount || view.ZNear > _captureNear.Distance )
			_captureNear = (Application.FrameCount, view.ZNear);

		// Reserve half the separation between the aperture and its backing
		// surface for the cap, even when the eye is exactly on the aperture.
		view.ZNear = MathF.Min( view.ZNear, (MathF.Max( eye.x, 0 ) + SurfaceOffset * 0.5f) / diagonal );
	}
}
