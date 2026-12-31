using System;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	LightProbeVolume _lighting;
	bool _sampledLighting;

	void ClearLighting()
	{
		_sampledLighting = false;
		if ( !_lighting.IsValid() ) return;
		_lighting.Texture?.Dispose();
		_lighting.GameObject.Destroy();
		_lighting = null;
	}

	// A traveller's two halves sample the same strip of space. Take the
	// rear column from the other room and turn its directional lighting
	// into this room's axes. Hardware interpolation joins the two columns.
	void PrepareLighting()
	{
		if ( _sampledLighting || !IsLinked || Application.IsHeadless ) return;
		_sampledLighting = true;
		var field = Scene.GetAllComponents<SourceIrradiance>().FirstOrDefault();
		if ( !field.IsValid() ) return;

		// Probe selection uses the model's bounds center. At grazing angles
		// that can be outside the aperture even when the eye is inside.
		// Repeat one texel on each edge without stretching the inner grid.
		// Including the border, BSP grids support 32 probes per axis.
		var height = Math.Min( 7 * Size.Scale, 30 );
		var width = (int)MathF.Round( height * HalfWidth / HalfHeight );
		var spacing = new Vector2( 2 * Size.HalfWidth / width, 2 * Size.HalfHeight / height );
		var data = new BspProbeTextureData( new Vector3Int( 2, width + 2, height + 2 ) );
		Span<Vector3> cube = stackalloc Vector3[6];
		Span<Vector3> remote = stackalloc Vector3[6];
		ReadOnlySpan<int> indices = [-1, -1, -1, -1];
		ReadOnlySpan<float> strengths = [0, 0, 0, 0];
		var entrance = Aperture;
		var exit = Linked.Aperture;
		var rotation = ThroughRotation;
		var center = Vector3.Forward * (HalfWidth * 0.5f);
		for ( int z = -1; z <= height; z++ )
		for ( int y = -1; y <= width; y++ )
		{
			var point = new Vector3( center.x,
				(Math.Clamp( y, 0, width - 1 ) + 0.5f) * spacing.x - Size.HalfWidth,
				(Math.Clamp( z, 0, height - 1 ) + 0.5f) * spacing.y - Size.HalfHeight );
			// A corner can lie in a solid leaf beside the opening.
			if ( !field.SampleCube( entrance.PointToWorld( point ), cube )
				&& !field.SampleCube( entrance.PointToWorld( center ), cube ) ) return;
			if ( !field.SampleCube( exit.PointToWorld( point.WithY( -point.y ) ), remote )
				&& !field.SampleCube( exit.PointToWorld( center ), remote ) ) return;

			var index = ((z + 1) * (width + 2) + y + 1) * 2;
			data.Write( index + 1, cube, indices, strengths );
			for ( int side = 0; side < 6; side++ )
			{
				var axis = rotation * PropLightingState.Axes[side];
				var weight = axis * axis;
				cube[side] = remote[axis.x < 0 ? 1 : 0] * weight.x
					+ remote[axis.y < 0 ? 3 : 2] * weight.y + remote[axis.z < 0 ? 5 : 4] * weight.z;
			}
			data.Write( index, cube, indices, strengths );
		}

		var go = new GameObject( GameObject, false, "Portal light probes" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		_lighting = go.AddComponent<LightProbeVolume>();
		var extent = new Vector3( HalfWidth, Size.HalfWidth + spacing.x, Size.HalfHeight + spacing.y );
		_lighting.Bounds = new BBox( -extent, extent );
		_lighting.Texture = data.CreateAmbientTexture();
		go.Enabled = true;
	}
}
