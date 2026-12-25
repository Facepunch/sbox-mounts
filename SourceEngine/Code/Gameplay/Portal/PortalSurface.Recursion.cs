using System;
using Sandbox.Rendering;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	[ConVar( "portal_recursion_depth", ConVarFlags.Saved, Min = 1, Max = 8, Help = "Live portal views per frame. Deeper views reuse the previous frame." )]
	public static int RecursionDepth { get; set; } = 3;

	const string NestedTag = "source1_portal_nested";
	CameraComponent _camera;
	AmbientOcclusion _occlusion;
	ModelRenderer _nested, _cap;
	readonly List<Texture> _views = [];
	readonly TagSet _excluded = new();
	Texture _history;
	Transform _previousEye;
	Vector2 _previousLens;
	bool _historyValid;
	int _previousDepth;

	void ReleaseViews()
	{
		// The render thread can still be consuming the previous frame's view.
		// Keep the camera with its owner when the link closes.
		if ( _camera.IsValid() )
		{
			_camera.Enabled = false;
			_camera.RenderTarget = null;
		}
		if ( _nested.IsValid() ) _nested.GameObject.Destroy();
		if ( _cap.IsValid() ) _cap.GameObject.Destroy();
		foreach ( var view in _views ) view.Dispose();
		_views.Clear();
		_history?.Dispose();
		_history = null;
		_historyValid = false;
	}

	void EnsureCamera()
	{
		if ( _camera.IsValid() ) return;
		var go = new GameObject( GameObject, false, "Portal camera" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_camera = go.AddComponent<CameraComponent>( false );
		_camera.IsMainCamera = false;
		_camera.EnablePostProcessVolumes = false;
		go.Enabled = true;
	}

	// Only the entrance can be seen again through its partner. One separate surface
	// lets the portal camera see it without drawing the main view into itself.
	void EnsureNested()
	{
		if ( !_nested.IsValid() )
		{
			var go = new GameObject( false, "Portal in portal" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.NetworkMode = NetworkMode.Never;
			go.Tags.Add( NestedTag );
			_nested = go.AddComponent<ModelRenderer>();
			_nested.Model = Quad();
			_nested.RenderType = ModelRenderer.ShadowRenderType.Off;
			SetTextures( _nested.Attributes );
			_nested.RenderOptions.Game = false;
			go.Enabled = true;
		}
		_nested.WorldTransform = WorldTransform;
	}

	// The scene builds ambient occlusion for active cameras. Leave final colour
	// grading and bloom to the main view after composition.
	void PrepareCapture( CameraComponent camera, Texture target, Matrix projection )
	{
		_camera.RenderTarget = target;
		_camera.CustomProjectionMatrix = projection;
		_camera.Priority = camera.Priority;
		_camera.RenderTags.SetFrom( camera.RenderTags );
		_camera.RenderExcludeTags.SetFrom( _excluded );
		_camera.EnablePostProcessing = camera.EnablePostProcessing;
		if ( camera.GetComponent<AmbientOcclusion>() is { Active: true } ao )
		{
			_occlusion ??= _camera.GameObject.AddComponent<AmbientOcclusion>();
			_occlusion.Intensity = ao.Intensity;
			_occlusion.Radius = ao.Radius;
			_occlusion.FalloffRange = ao.FalloffRange;
			_occlusion.ThinCompensation = ao.ThinCompensation;
			_occlusion.Enabled = true;
		}
		else if ( _occlusion.IsValid() ) _occlusion.Enabled = false;
		_camera.Enabled = true;
	}

	// Cover the clipped portion of the opening without moving the camera
	// or changing the depth range of the rest of the scene.
	bool UseNearSurface( CameraComponent camera, Vector3 eye )
	{
		var view = camera.View;
		var ray = view.Rotation.Inverse * camera.ScreenNormalToRay( Vector2.One ).Forward;
		var radius = view.ZNear / ray.x;
		if ( eye.x > radius + SurfaceOffset || MathF.Abs( eye.y ) > HalfWidth + radius || MathF.Abs( eye.z ) > HalfHeight + radius )
			return false;

		if ( !_cap.IsValid() )
		{
			var go = new GameObject( GameObject, false, "Portal near plane" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.Tags.Add( Tag );
			_cap = go.AddComponent<ModelRenderer>();
			_cap.Model = Quad();
			_cap.RenderType = ModelRenderer.ShadowRenderType.Off;
			SetTextures( _cap.Attributes );
			_cap.Attributes.Set( "PortalCapSize", new Vector2( HalfWidth, HalfHeight ) * 2 );
			go.Enabled = true;
		}

		// Leave only enough clearance for rounding. Any deeper and a strip
		// of the wall between the near plane and this face wins the depth test.
		var depth = view.ZNear * 1.0005f;
		var position = view.Position + view.Rotation.Forward * (depth + SurfaceOffset);
		var corner = ray * (depth / ray.x);
		var scale = new Vector3( 1, MathF.Abs( corner.y ) / HalfWidth, MathF.Abs( corner.z ) / HalfHeight );
		_cap.WorldTransform = new Transform( position, view.Rotation * Rotation.FromYaw( 180 ), scale );
		_cap.Attributes.Set( "PortalCapCenter", WorldPosition + WorldRotation.Forward * SurfaceOffset );
		return true;
	}

	bool VisibleFrom( CameraComponent camera, out bool near )
	{
		var eye = WorldTransform.PointToLocal( camera.View.Position );
		// A weapon's camera bone can move the final view just behind the wall.
		near = eye.x >= -SurfaceOffset && UseNearSurface( camera, eye );
		return near || (eye.x >= 0 && camera.GetFrustum().IsInside( _renderer.Bounds, partially: true ));
	}

	Texture RenderViews( CameraComponent camera, out bool near )
	{
		near = false;
		if ( !camera.IsValid() || camera.Orthographic || camera.ScreenRect.Width < 2 || camera.ScreenRect.Height < 2 ||
			!VisibleFrom( camera, out near ) )
		{
			if ( _camera.IsValid() ) _camera.Enabled = false;
			if ( _nested.IsValid() ) _nested.RenderOptions.Game = false;
			_historyValid = false;
			return null;
		}

		var view = camera.View;
		EnsureCamera();
		_camera.FieldOfView = view.FieldOfView;
		_camera.FovAxis = camera.FovAxis;
		_camera.DisableAntiAliasing = camera.DisableAntiAliasing;
		_camera.ZNear = view.ZNear;
		_camera.ZFar = view.ZFar;
		_excluded.SetFrom( camera.RenderExcludeTags );
		_excluded.Remove( "viewer" );
		_excluded.Add( "viewmodel" );
		_excluded.Add( Tag );

		var normal = Linked.WorldRotation.Forward;
		var clip = new Plane( Linked.WorldPosition + normal * (SurfaceOffset * 2), normal );
		var size = new Vector2( (int)camera.ScreenRect.Width, (int)camera.ScreenRect.Height );
		var eye = view.Transform;
		var depth = 0;
		bool repeats;
		do
		{
			eye = Through( eye );
			_camera.WorldTransform = eye;
			depth++;
			repeats = clip.GetDistance( WorldPosition ) > 0 && WorldTransform.PointToLocal( eye.Position ).x > 0
				&& _camera.GetFrustum().IsInside( _renderer.Bounds, partially: true );
		} while ( repeats && depth < Math.Clamp( RecursionDepth, 1, 8 ) );

		if ( repeats || depth > 1 )
		{
			EnsureNested();
			_excluded.Remove( NestedTag );
		}
		if ( depth != _previousDepth ) _historyValid = false;
		_previousDepth = depth;

		// Render deepest first. Each pass samples a completed view, never its own target.
		Texture image = null;
		for ( int i = depth - 1; i >= 0; i-- )
		{
			var resolution = i == 0 ? size : new Vector2( (int)size.x / 2, (int)size.y / 2 );
			while ( _views.Count <= i ) _views.Add( null );
			var target = _views[i];
			if ( target is null || target.Size != resolution )
			{
				target?.Dispose();
				_views[i] = target = Texture.CreateRenderTarget( "Portal view", ImageFormat.RGBA16161616F, resolution );
				_historyValid = false;
			}

			_camera.WorldTransform = eye;
			var deepest = i == depth - 1;
			if ( _nested.IsValid() )
			{
				_nested.RenderOptions.Game = !deepest || repeats;
				if ( deepest && repeats && _historyValid )
				{
					SetHistoryProjection( Through( eye ) );
					SetSurfaceAttributes( _nested.Attributes, _history, true );
				}
				else SetSurfaceAttributes( _nested.Attributes, image );
			}

			var projection = Matrix.CreateObliqueProjection( eye, clip, _camera.ProjectionMatrix );
			if ( i == 0 )
			{
				PrepareCapture( camera, target, projection );
			}
			else if ( !_camera.RenderToTexture( target, new ViewSetup
			{
				Transform = eye,
				ProjectionMatrix = projection,
				FieldOfView = view.FieldOfView,
				ZNear = view.ZNear,
				ZFar = view.ZFar,
				EnablePostprocessing = false,
				EnableUI = false,
				EnableDebugOverlays = false,
				RenderTags = camera.RenderTags,
				ExcludeTags = _excluded,
				ClearColor = Color.Black,
				ViewHash = HashCode.Combine( Id, i )
			} ) )
			{
				_camera.Enabled = false;
				_nested.RenderOptions.Game = false;
				_historyValid = false;
				image = null;
				break;
			}
			image = target;
			if ( deepest && repeats )
			{
				if ( _history is null || _history.Size != resolution )
				{
					_history?.Dispose();
					_history = Texture.CreateRenderTarget( "Portal history", ImageFormat.RGBA16161616F, resolution );
				}
				_views[i] = _history;
				_history = target;
				_previousEye = eye;
				var ray = camera.ScreenNormalToRay( Vector2.One ).Forward;
				var basis = view.Rotation;
				_previousLens = new Vector2( ray.Dot( basis.Right ), -ray.Dot( basis.Up ) ) / ray.Dot( basis.Forward );
				_historyValid = true;
			}
			else if ( deepest ) _historyValid = false;
			if ( i > 0 ) eye = Linked.Through( eye );
		}
		return image;
	}

	// Intersect the next portal rays with the entrance plane and project into the
	// last capture. Keep the homogeneous divisor until the pixel shader so oblique
	// views stay projective. Sampling the same screen UV here would freeze the center.
	void SetHistoryProjection( Transform eye )
	{
		var previous = _previousEye;
		var normal = WorldRotation.Forward;
		var distance = (eye.Position - WorldPosition).Dot( normal );
		Vector3 Project( float u, float v )
		{
			var point = Linked.WorldTransform.PointToWorld( new Vector3( 0, (2 * u - 1) * HalfWidth, (1 - 2 * v) * HalfHeight ) );
			var ray = point - eye.Position;
			var delta = ray * distance - (eye.Position - previous.Position) * ray.Dot( normal );
			var z = delta.Dot( previous.Rotation.Forward );
			return new Vector3( (z + delta.Dot( previous.Rotation.Right ) / _previousLens.x) * 0.5f,
				(z - delta.Dot( previous.Rotation.Up ) / _previousLens.y) * 0.5f, z );
		}
		var origin = Project( 0, 0 );
		_nested.Attributes.Set( "PortalUvOrigin", origin );
		_nested.Attributes.Set( "PortalUvDx", Project( 1, 0 ) - origin );
		_nested.Attributes.Set( "PortalUvDy", Project( 0, 1 ) - origin );
	}
}
