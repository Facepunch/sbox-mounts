using System;
using Sandbox.Rendering;

namespace Source1.Portals;

public sealed partial class PortalSurface
{
	[ConVar( "portal_recursion_depth", ConVarFlags.Saved, Min = 1, Max = 8, Help = "Maximum live views per visible entrance. The largest remaining repeat can reuse the previous frame." )]
	public static int RecursionDepth { get; set; } = 3;

	const string ViewerCloneTag = "source1_portal_viewer_clone";
	const string NestedTag = "source1_portal_nested";

	// Custom draws are recorded for a particular camera and destination.
	// Keep the two together when the projected size of the portal changes.
	sealed class ViewTarget : IDisposable
	{
		public CameraComponent Camera;
		public AmbientOcclusion Occlusion;
		public Texture Texture;
		public ulong LastFrame;
		public bool Expired => Application.FrameCount - LastFrame >= 60;

		public void Dispose()
		{
			if ( Camera.IsValid() )
			{
				Camera.Enabled = false;
				Camera.RenderTarget = null;
				Camera.GameObject.Destroy();
			}
			Texture.Dispose();
		}
	}

	sealed class Opening( Capture parent, ModelRenderer renderer )
	{
		public readonly Capture Parent = parent;
		public readonly ModelRenderer Renderer = renderer;
		public bool? Secondary;
		public PortalSurface Surface;
		public Vector2 Min, Max;
		public Capture Child;
	}

	sealed class Capture
	{
		public Capture Parent;
		public PortalSurface Entry;
		public ViewTarget Output;
		public Transform Eye;
		public Plane Clip;
		public Matrix Projection;
		public bool Cropped;
		public Vector2 WindowMin, WindowMax;
		public string Layer;
		public readonly List<Opening> Openings = [];
		public int Visible;

		public void HideUnused()
		{
			for ( int i = Visible; i < Openings.Count; i++ )
			{
				var opening = Openings[i];
				if ( opening.Surface is null ) break;
				if ( opening.Renderer.IsValid() )
				{
					opening.Renderer.RenderOptions.Game = false;
					opening.Renderer.Attributes.Set( "PortalView", (Texture)null );
				}
				opening.Surface = null;
				opening.Child = null;
			}
		}

		public void Hide()
		{
			if ( Output?.Camera is { Enabled: true } camera ) camera.Enabled = false;
			Entry = null;
			Parent = null;
			Visible = 0;
			HideUnused();
		}
	}

	readonly record struct History( Capture View, PortalSurface Entry, int Version, Transform Eye, Matrix Projection )
	{
		public bool Matches( Capture view ) => view != null && View == view && Entry == view.Entry && Version == Entry.LinkVersion;
	}

	ModelRenderer _cap;
	PostProcessVolume _occlusionVolume;
	readonly List<Capture> _views = [];
	readonly List<ViewTarget> _idleTargets = [];
	readonly List<PortalSurface> _surfaces = [];
	readonly TagSet _excluded = new();
	ViewTarget _history;
	History _previous;
	int _viewCount;

	// The capture eye can be inside the wall. Sample just inside the room
	// and include the edges when the opening straddles a BSP cluster.
	void IVisibilitySource.AddVisibilityOrigins( List<Vector3> origins )
	{
		if ( !IsLinked ) return;
		var center = WorldPosition + WorldRotation.Forward * 2;
		origins.Add( center );
		origins.Add( center + WorldRotation.Up * (48 * Size.Scale) );
		origins.Add( center - WorldRotation.Up * (48 * Size.Scale) );
		origins.Add( center + WorldRotation.Left * (28 * Size.Scale) );
		origins.Add( center - WorldRotation.Left * (28 * Size.Scale) );
	}

	// A resize can be followed by its inverse a few frames later. Keep a
	// small working set, dropping the oldest targets first. Never recycle
	// or release a target in the frame that stopped drawing into it.
	void TrimTargets()
	{
		// Hidden views keep their last size across short turns. Give their
		// targets and the recursion history the same lifetime as resized ones.
		static void ReleaseIfIdle( ref ViewTarget target )
		{
			if ( target is not { Expired: true } ) return;
			target.Dispose();
			target = null;
		}

		for ( int i = _viewCount; i < _views.Count; i++ )
			ReleaseIfIdle( ref _views[i].Output );
		ReleaseIfIdle( ref _history );

		const int maxPixels = 2 * 1024 * 1024;
		int pixels = 0;
		for ( int i = _idleTargets.Count - 1; i >= 0; i-- )
		{
			var target = _idleTargets[i];
			pixels += target.Texture.Width * target.Texture.Height;
			if ( target.LastFrame == Application.FrameCount ) continue;
			if ( pixels <= maxPixels && !target.Expired ) continue;
			_idleTargets.RemoveAt( i );
			target.Dispose();
		}
	}

	ViewTarget Resize( ViewTarget current, Vector2 size )
	{
		if ( current is not null )
		{
			if ( current.Texture.Size == size ) return current;
			current.Camera.Enabled = false;
			current.LastFrame = Application.FrameCount;
			_idleTargets.Add( current );
		}

		for ( int i = _idleTargets.Count - 1; i >= 0; i-- )
		{
			var target = _idleTargets[i];
			if ( target.LastFrame == Application.FrameCount || target.Texture.Size != size ) continue;
			_idleTargets.RemoveAt( i );
			return target;
		}

		var go = new GameObject( GameObject, false, "Portal camera" );
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.NetworkMode = NetworkMode.Never;
		var camera = go.AddComponent<CameraComponent>( false );
		camera.IsMainCamera = false;
		camera.EnablePostProcessVolumes = false;
		camera.RenderTarget = Texture.CreateRenderTarget( "Portal view", ImageFormat.RGBA16161616F, size );
		go.Enabled = true;
		return new ViewTarget { Camera = camera, Texture = camera.RenderTarget };
	}

	void ReleaseViews()
	{
		foreach ( var target in _idleTargets ) target.Dispose();
		_idleTargets.Clear();
		foreach ( var view in _views )
		{
			view.Hide();
			view.Output?.Dispose();
			foreach ( var opening in view.Openings )
				if ( opening.Renderer.IsValid() ) opening.Renderer.GameObject.Destroy();
		}
		if ( _cap.IsValid() ) _cap.GameObject.Destroy();
		if ( _occlusionVolume.IsValid() ) _occlusionVolume.GameObject.Destroy();
		_views.Clear();
		_viewCount = 0;
		_history?.Dispose();
		_history = null;
		_previous = default;
	}

	Capture GetCapture( int index )
	{
		if ( index < _views.Count ) return _views[index];
		var capture = new Capture { Layer = $"portal_level_{index}" };
		_views.Add( capture );
		return capture;
	}

	// A nested opening is specific to both the root view and the camera
	// drawing it. Two players can have portals of the same colour in sight.
	Opening GetOpening( Capture capture, PortalSurface surface )
	{
		if ( capture.Visible == capture.Openings.Count )
		{
			var go = new GameObject( false, "Portal in portal" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.NetworkMode = NetworkMode.Never;
			go.Tags.Add( NestedTag );
			go.Tags.Add( capture.Layer );
			go.Tags.Add( _layer.Nested );
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = Quad();
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			capture.Openings.Add( new Opening( capture, renderer ) );
			go.Enabled = true;
		}
		var opening = capture.Openings[capture.Visible++];
		if ( opening.Secondary != surface.IsSecondary )
		{
			surface.SetTextures( opening.Renderer.Attributes );
			opening.Secondary = surface.IsSecondary;
		}
		opening.Surface = surface;
		opening.Child = null;
		opening.Renderer.WorldTransform = surface.WorldTransform.WithScale( new Vector3( 1, surface.Size.Scale, surface.Size.Scale ) );
		opening.Renderer.RenderOptions.Game = true;
		return opening;
	}

	Capture AddView( int index, PortalSurface entry, Transform eye, Vector2 lens, Vector2 min, Vector2 max, Capture parent = null )
	{
		var view = GetCapture( index );
		if ( view.Entry != entry || view.Parent != parent ) _previous = default;
		view.Parent = parent;
		view.Entry = entry;
		view.Eye = entry.Through( eye );
		view.Clip = new Plane( entry.Linked.Aperture.Position, entry.Linked.WorldRotation.Forward );
		view.WindowMin = min;
		view.WindowMax = max;
		view.Visible = 0;
		foreach ( var surface in _surfaces )
		{
			if ( surface == entry.Linked ) continue;
			var aperture = surface.Aperture;
			if ( aperture.PointToLocal( view.Eye.Position ).x <= 0 ) continue;
			// An angled opening can straddle the exit plane.
			var extent = surface.Size.HalfWidth * MathF.Abs( view.Clip.Normal.Dot( aperture.Rotation.Left ) )
				+ surface.Size.HalfHeight * MathF.Abs( view.Clip.Normal.Dot( aperture.Rotation.Up ) );
			if ( view.Clip.GetDistance( aperture.Position ) + extent <= 0 ) continue;
			var lo = min;
			var hi = max;
			if ( !surface.NarrowWindow( view.Eye, lens, ref lo, ref hi ) ) continue;
			var opening = GetOpening( view, surface );
			opening.Min = lo;
			opening.Max = hi;
		}
		view.HideUnused();
		return view;
	}

	// A second pair can branch the view. Spend the same bounded number
	// of cameras on the largest remaining screen regions across all paths.
	Opening NextOpening( int count )
	{
		Opening best = null;
		float largest = 0;
		for ( int i = 0; i < count; i++ )
		{
			var view = _views[i];
			for ( int j = 0; j < view.Visible; j++ )
			{
				var opening = view.Openings[j];
				if ( opening.Child != null || !opening.Surface.IsLinked ) continue;
				var span = opening.Max - opening.Min;
				var area = span.x * span.y;
				if ( area <= largest ) continue;
				best = opening;
				largest = area;
			}
		}
		return best;
	}

	static bool InsideViewer( PlayerController player, Vector3 eye, float near ) =>
		player.IsValid() && !player.ThirdPerson && player.BodyBox().Translate( player.WorldPosition ).Grow( near ).Contains( eye );

	void PrepareCapture( Capture capture, int index, CameraComponent main, Matrix projection, float zNear )
	{
		var camera = capture.Output.Camera;
		camera.WorldTransform = capture.Eye;
		camera.FieldOfView = main.View.FieldOfView;
		camera.FovAxis = main.FovAxis;
		camera.BackgroundColor = main.BackgroundColor;
		camera.DisableAntiAliasing = main.DisableAntiAliasing;
		camera.ZNear = zNear;
		camera.ZFar = main.View.ZFar;
		camera.CustomProjectionMatrix = projection;
		camera.Priority = main.Priority - 1 - index;
		camera.RenderTags.SetFrom( main.RenderTags );
		var tags = camera.RenderExcludeTags;
		tags.SetFrom( _excluded );
		// When the eye and the body are on different sides, the first
		// capture through the opening is the player's own view. Its eye can
		// be well outside the upright hull after a floor-to-wall transfer.
		if ( index == 0 && Linked.RedirectingEye ) tags.Add( "viewer" );
		foreach ( var traveller in capture.Entry.Linked._owned.Values )
			if ( InsideViewer( traveller.Player, capture.Eye.Position, camera.ZNear ) ) tags.Add( "viewer" );
		foreach ( var traveller in capture.Entry._owned.Values )
			if ( traveller.Player.IsValid() && InsideViewer( traveller.Player, capture.Entry.Linked.ThroughPoint( capture.Eye.Position ), camera.ZNear ) )
				tags.Add( ViewerCloneTag );
		for ( int j = 0; j < _views.Count; j++ )
			if ( j != index ) tags.Add( _views[j].Layer );

		// Leave final colour grading and bloom to the main view after composition.
		camera.EnablePostProcessing = index == 0 && main.EnablePostProcessing;
		if ( camera.EnablePostProcessing && _cutOcclusion < 1 && main.GetComponent<AmbientOcclusion>() is { Active: true } ao )
		{
			var occlusion = capture.Output.Occlusion ??= camera.GameObject.AddComponent<AmbientOcclusion>();
			// With an oblique near plane the inverse-depth term (M34)
			// approaches zero at the crossing. Reconstructing depths for SSAO
			// then produces false edges on flat surfaces. Fade only this
			// capture's occlusion as it loses depth precision.
			var depth = (MathF.Abs( projection.M34 ) / zNear).Clamp( 0, 1 );
			occlusion.Intensity = ao.Intensity * (1 - _cutOcclusion) * depth * depth * (3 - 2 * depth);
			occlusion.Radius = ao.Radius;
			occlusion.FalloffRange = ao.FalloffRange;
			occlusion.ThinCompensation = ao.ThinCompensation;
			occlusion.Enabled = true;
		}
		else if ( capture.Output.Occlusion.IsValid() ) capture.Output.Occlusion.Enabled = false;
		camera.Enabled = true;
	}

	// Cover the clipped portion of the opening without moving the camera
	// or changing the depth range of the rest of the scene.
	bool UseNearSurface( CameraComponent camera, Vector3 eye, Transform renderEye, Vector3 ray )
	{
		var view = camera.View;
		var radius = view.ZNear / ray.x;
		if ( eye.x > radius || MathF.Abs( eye.y ) > Size.HalfWidth + radius || MathF.Abs( eye.z ) > Size.HalfHeight + radius )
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
			go.Enabled = true;
		}

		// Place the cap halfway into the clearance reserved by FitNearPlane.
		// A relative bias alone can round to zero at very short distances.
		var depth = view.ZNear + SurfaceOffset * 0.25f * ray.x;
		var position = renderEye.Position + renderEye.Rotation.Forward * (depth + SurfaceOffset);
		// Keep the original viewport coverage as the near plane moves. At
		// crossing distances, changes in scale can be smaller than the
		// transform tolerance and leave the edges of the screen uncovered.
		var corner = ray * (MathF.Max( depth, camera.ZNear ) / ray.x);
		var scale = new Vector3( 1, MathF.Abs( corner.y ) * 1.002f / HalfWidth, MathF.Abs( corner.z ) * 1.002f / HalfHeight );
		_cap.WorldTransform = new Transform( position, renderEye.Rotation * Rotation.FromYaw( 180 ), scale );
		_cap.Attributes.Set( "PortalCapCenter", Aperture.Position );
		return true;
	}

	// Intersect the screen bounds of every opening along the ray. A portal
	// inside the frustum can still be invisible through the previous opening.
	bool NarrowWindow( Transform eye, Vector2 lens, ref Vector2 min, ref Vector2 max )
	{
		var local = eye.ToLocal( Aperture );
		return IntersectWindow( local.Position, local.Rotation.Left * Size.HalfWidth, local.Rotation.Up * Size.HalfHeight, lens, ref min, ref max, oval: true );
	}

	static bool IntersectWindow( Vector3 center, Vector3 u, Vector3 v, Vector2 lens, ref Vector2 min, ref Vector2 max, bool oval = false )
	{
		if ( center.x + MathF.Abs( u.x ) + MathF.Abs( v.x ) <= 0 ) return false;

		// Clip before dividing by depth. When the eye plane cuts the portal,
		// the four projected corners no longer bound the visible portion.
		// Each window edge can add one vertex to a convex polygon.
		Span<Vector3> a = stackalloc Vector3[12];
		Span<Vector3> b = stackalloc Vector3[12];
		int count;
		if ( oval )
		{
			// Tangents at 45 degrees trim the empty corners of the quad
			// while conservatively enclosing the entire oval and its rim.
			var du = u * (MathF.Sqrt( 2 ) - 1);
			var dv = v * (MathF.Sqrt( 2 ) - 1);
			a[0] = center + u + dv;
			a[1] = center + du + v;
			a[2] = center - du + v;
			a[3] = center - u + dv;
			a[4] = center - u - dv;
			a[5] = center - du - v;
			a[6] = center + du - v;
			a[7] = center + u - dv;
			count = 8;
		}
		else
		{
			a[0] = center + u + v;
			a[1] = center - u + v;
			a[2] = center - u - v;
			a[3] = center + u - v;
			count = 4;
		}

		var leftTop = (Vector2.One - min * 2) * lens;
		var rightBottom = (Vector2.One - max * 2) * lens;
		count = Clip( a[..count], b, new Vector3( leftTop.x, -1, 0 ) );
		count = Clip( b[..count], a, new Vector3( -rightBottom.x, 1, 0 ) );
		count = Clip( a[..count], b, new Vector3( leftTop.y, 0, -1 ) );
		count = Clip( b[..count], a, new Vector3( -rightBottom.y, 0, 1 ) );
		if ( count < 3 ) return false;

		var lo = Vector2.One;
		var hi = Vector2.Zero;
		foreach ( var p in a[..count] )
		{
			if ( p.x <= 0.0001f ) return true;
			var uv = 0.5f - new Vector2( p.y, p.z ) / (lens * (2 * p.x));
			lo = Vector2.Min( lo, uv );
			hi = Vector2.Max( hi, uv );
		}
		// A rejected nested opening must leave its parent's capture bounds intact.
		lo = Vector2.Max( min, lo );
		hi = Vector2.Min( max, hi );
		if ( hi.x <= lo.x || hi.y <= lo.y ) return false;
		min = lo;
		max = hi;
		return true;
	}

	static int Clip( ReadOnlySpan<Vector3> polygon, Span<Vector3> output, Vector3 inward )
	{
		if ( polygon.IsEmpty ) return 0;
		var count = 0;
		var previous = polygon[^1];
		var from = previous.Dot( inward );
		foreach ( var point in polygon )
		{
			var to = point.Dot( inward );
			if ( (from < 0 && to > 0) || (from > 0 && to < 0) )
				output[count++] = previous + (point - previous) * (from / (from - to));
			if ( to >= 0 ) output[count++] = point;
			previous = point;
			from = to;
		}
		return count;
	}

	// The two depth buffers end at the cut. SSAO sees a wall behind one
	// half of the object and empty space behind the other. Fade that pass
	// in both views as the projected cut grows, retaining baked lighting.
	AmbientOcclusion _localOcclusion;
	float _cutOcclusion;

	float CutWeight( Transform eye, Vector2 lens )
	{
		if ( _images.Count == 0 ) return 0;
		var aperture = Aperture;
		var inverse = aperture.ToLocal( global::Transform.Zero );
		var view = eye.ToLocal( aperture );
		var open = TransitionAt( eye.Position ).Open;
		var weight = 0f;
		foreach ( var image in _images.Values )
		{
			if ( image.Viewer is { ThirdPerson: false } ) continue;
			foreach ( var visual in image.Visuals )
			{
				var source = visual.Source;
				if ( !source.IsValid() || !source.Active || !source.RenderOptions.Game ) continue;
				var bounds = visual.Bounds( inverse );
				var gap = MathF.Max( bounds.Mins.x, -bounds.Maxs.x );
				var approach = 1 - (gap / (Size.HalfWidth * 0.5f)).Clamp( 0, 1 );
				if ( approach <= 0 ) continue;

				var min = Vector3.Max( bounds.Mins, HoleBox.Mins );
				var max = Vector3.Min( bounds.Maxs, HoleBox.Maxs );
				if ( min.y >= max.y || min.z >= max.z ) continue;
				if ( !InsideView( bounds.ClosestPoint( Vector3.Zero ), open ) ) continue;
				var center = view.PointToWorld( ((min + max) * 0.5f).WithX( 0 ) );
				var half = (max - min) * 0.5f;
				var lo = Vector2.Zero;
				var hi = Vector2.One;
				if ( !IntersectWindow( center, view.Rotation.Left * half.y, view.Rotation.Up * half.z, lens, ref lo, ref hi ) ) continue;

				// Reach full strength at a quarter of the viewport in each dimension.
				var span = hi - lo;
				weight = MathF.Max( weight, approach * MathF.Min( 1, 4 * MathF.Sqrt( span.x * span.y ) ) );
				if ( weight >= 1 ) return 1;
			}
		}
		return weight;
	}

	// The linked view has its own occlusion. In the main view the opening
	// writes the wall's depth, so SSAO darkens the gun against a solid wall
	// even when the whole screen looks through the hole. Blend out that
	// second pass locally as the opening covers the camera's field of view.
	float ViewCoverage( Vector3 local, Transform eye, Vector2 lens, float nearReach )
	{
		var weight = 0f;
		var open = TransitionAt( eye.Position ).Open;
		if ( local.x >= Size.HalfWidth ) return 0;
		var extent = float.PositiveInfinity;
		if ( InsideView( local, open ) )
		{
			var basis = WorldRotation.Inverse * eye.Rotation;
			extent = 0f;
			for ( var i = 0; i < 4; i++ )
			{
				var ray = basis * new Vector3( 1, (i & 1) == 0 ? lens.x : -lens.x, i < 2 ? lens.y : -lens.y );
				if ( ray.x >= 0 )
				{
					extent = float.PositiveInfinity;
					break;
				}

				var hit = local - ray * (local.x / ray.x);
				extent = Math.Max( extent, new Vector2( hit.y / Size.HalfWidth, hit.z / Size.HalfHeight ).LengthSquared );
			}
			weight = (2 - 2 * local.x / Size.HalfWidth).Clamp( 0, 1 ) / MathF.Max( extent, 1 );
		}
		if ( open >= 1 ) FitRim( local, MathF.Sqrt( extent ), nearReach );
		return weight;
	}

	void UpdateOcclusion( CameraComponent camera, Vector3 local, Transform eye, Vector2 lens, float nearReach )
	{
		var weight = ViewCoverage( local, eye, lens, nearReach );
		var range = Size.HalfHeight * 4;
		_cutOcclusion = 0;
		if ( !camera.EnablePostProcessing || !camera.EnablePostProcessVolumes || local.LengthSquared >= range * range
			|| camera.GetComponent<AmbientOcclusion>() is not { Active: true } ao )
		{
			if ( _occlusionVolume.IsValid() ) _occlusionVolume.BlendWeight = 0;
			return;
		}

		var cut = CutWeight( eye, lens );
		if ( cut < 1 && Linked._images.Count > 0 )
			cut = MathF.Max( cut, Linked.CutWeight( Through( eye ), lens ) );
		cut *= (2 - 2 * local.Length / range).Clamp( 0, 1 );
		_cutOcclusion = cut * cut * (3 - 2 * cut);

		weight = MathF.Max( weight, _cutOcclusion );
		if ( weight > 0 && !_occlusionVolume.IsValid() )
		{
			var go = new GameObject( GameObject, false, "Portal occlusion" );
			go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
			go.NetworkMode = NetworkMode.Never;
			_occlusionVolume = go.AddComponent<PostProcessVolume>();
			var size = Vector3.One * range;
			_occlusionVolume.SceneVolume = new Sandbox.Volumes.SceneVolume { Box = new BBox( -size, size ) };
			_occlusionVolume.BlendDistance = 0;
			_localOcclusion = go.AddComponent<AmbientOcclusion>();
			_localOcclusion.Intensity = 0;
			go.Enabled = true;
		}
		if ( !_occlusionVolume.IsValid() ) return;
		_occlusionVolume.BlendWeight = weight;
		_localOcclusion.Radius = ao.Radius;
		_localOcclusion.FalloffRange = ao.FalloffRange;
		_localOcclusion.ThinCompensation = ao.ThinCompensation;
	}

	Texture CullViews()
	{
		if ( _occlusionVolume.IsValid() ) _occlusionVolume.BlendWeight = 0;
		for ( int i = 0; i < _viewCount; i++ ) _views[i].Hide();
		_viewCount = 0;
		_previous = default;
		return null;
	}

	// Keep a one-to-one pixel grid, including when the portal moves. Round up
	// in tiles and leave room for filtering so small changes don't resize a target.
	static float CaptureExtent( float visible, float screen, float current )
	{
		const float tile = 256;
		var required = visible + 32;
		if ( current <= screen && current >= required && current - required < tile * 1.25f ) return current;
		return MathF.Min( screen, MathF.Ceiling( required / tile ) * tile );
	}

	// Crop in clip space after applying the exit plane, preserving depth.
	// The quad uses the same projective UV mapping as the recursion history.
	static Vector2 CropView( Capture capture, Vector2 screen, ref Matrix projection )
	{
		var min = capture.WindowMin;
		var max = capture.WindowMax;
		var current = capture.Output?.Texture.Size ?? default;
		var visible = (max - min) * screen;
		var size = new Vector2( CaptureExtent( visible.x, screen.x, current.x ), CaptureExtent( visible.y, screen.y, current.y ) );
		if ( size == screen ) return size;

		var origin = Vector2.Max( Vector2.Zero, Vector2.Min( screen - size, ((min + max) * screen - size) * 0.5f ) );
		var offset = (new Vector2( MathF.Round( origin.x ), MathF.Round( origin.y ) ) * 2 + size - screen) / size;
		projection.M11 *= screen.x / size.x;
		projection.M22 *= screen.y / size.y;
		projection.M13 = offset.x;
		projection.M23 = -offset.y;

		return size;
	}

	// A nested portal is sampled in its parent's viewport. Project the
	// opening into the child's pixel grid, including that level's crop.
	static Vector3 Project( in Matrix matrix, Vector3 p ) => new(
		(p.x * (1 - matrix.M13) - p.y * matrix.M11) * 0.5f,
		(p.x * (1 + matrix.M23) - p.z * matrix.M22) * 0.5f, p.x );

	void SetViewProjection( RenderAttributes attributes, Transform eye, in Matrix projection )
	{
		var local = eye.ToLocal( Aperture );
		var left = local.Rotation.Left * Size.HalfWidth;
		var up = local.Rotation.Up * Size.HalfHeight;
		SetProjection( attributes, Project( projection, local.Position + left + up ),
			Project( projection, -2 * left ), Project( projection, -2 * up ) );
	}

	static void SetProjection( RenderAttributes attributes, Vector3 origin, Vector3 dx, Vector3 dy )
	{
		attributes.Set( "PortalUvOrigin", origin );
		attributes.Set( "PortalUvDx", dx );
		attributes.Set( "PortalUvDy", dy );
	}

	Opening BuildViews( Transform eye, Vector2 lens, Vector2 min, Vector2 max )
	{
		_surfaces.Clear();
		foreach ( var surface in Scene.GetAllComponents<PortalSurface>() )
		{
			if ( !surface.Active || surface._layer is null ) continue;
			_surfaces.Add( surface );
			if ( surface != this ) _excluded.Add( surface._layer.Nested );
		}

		AddView( 0, this, eye, lens, min, max );
		var count = 1;
		var limit = Math.Clamp( RecursionDepth, 1, 8 );
		Opening next;
		while ( (next = NextOpening( count )) != null && count < limit )
			next.Child = AddView( count++, next.Surface, next.Parent.Eye, lens, next.Min, next.Max, next.Parent );
		_surfaces.Clear();

		for ( int i = count; i < _viewCount; i++ ) _views[i].Hide();
		_viewCount = count;

		return next;
	}

	// Only reuse a previous image along the same path. A sibling camera
	// looking through the same surface can have a different crop and eye.
	static Capture FindRepeat( Opening next )
	{
		for ( var view = next?.Parent; view != null; view = view.Parent )
			if ( view.Entry == next.Surface ) return view;
		return null;
	}

	Texture RenderViews( CameraComponent camera, out bool near, out bool cropped )
	{
		TrimTargets();
		near = cropped = false;
		if ( !camera.IsValid() || camera.Orthographic || camera.ScreenRect.Width < 2 || camera.ScreenRect.Height < 2 )
			return CullViews();

		// Use the final camera including weapon motion, shake and zoom.
		var center = camera.ScreenNormalToRay( new Vector2( 0.5f ) );
		var local = Aperture.PointToLocal( center.Position );
		if ( local.x < 0 ) return CullViews();
		var top = camera.ScreenNormalToRay( new Vector2( 0.5f, 0 ) );
		var eye = new Transform( center.Position, Rotation.LookAt( center.Forward, top.Forward ) );
		var ray = eye.Rotation.Inverse * camera.ScreenNormalToRay( Vector2.One ).Forward;
		var lens = new Vector2( -ray.y, -ray.z ) / ray.x;
		var facing = eye.Rotation.Inverse * WorldRotation.Forward;
		var spread = MathF.Abs( facing.y ) * lens.x + MathF.Abs( facing.z ) * lens.y;
		if ( facing.x >= spread ) return CullViews();
		// The cap only contributes if a near-plane corner crosses the opening.
		near = local.x + camera.View.ZNear * (facing.x - spread) <= 0
			&& UseNearSurface( camera, local, eye, ray );
		// If all four corners of the original near plane clear the wall,
		// the linked room needs no oblique clip. Keeping the main view's
		// shortened depth range here can cause bands in ambient occlusion.
		var zNear = _captureNear.Frame == Application.FrameCount ? _captureNear.Distance : camera.View.ZNear;
		var beyond = local.x + zNear * (facing.x + spread) < 0;
		var min = Vector2.Zero;
		var max = Vector2.One;
		if ( !near && !NarrowWindow( eye, lens, ref min, ref max ) ) return CullViews();

		UpdateOcclusion( camera, local, eye, lens, camera.ZNear / ray.x );
		_excluded.SetFrom( camera.RenderExcludeTags );
		_excluded.Remove( NestedTag );
		_excluded.Remove( "viewer" );
		_excluded.Add( "firstperson" );
		_excluded.Add( "viewmodel" );
		_excluded.Add( Tag );

		var size = new Vector2( (int)camera.ScreenRect.Width, (int)camera.ScreenRect.Height );
		var projection = camera.ProjectionMatrix;
		if ( zNear != camera.View.ZNear && !camera.CustomProjectionMatrix.HasValue )
		{
			// Preserve the exact screen rays while restoring perspective depth.
			var far = camera.View.ZFar;
			projection.M33 = float.IsPositiveInfinity( far ) ? -1 : far / (zNear - far);
			projection.M34 = zNear * projection.M33;
		}
		var next = BuildViews( eye, lens, min, max );
		var repeat = FindRepeat( next );
		var useHistory = _previous.Matches( repeat );
		if ( useHistory )
		{
			repeat.Output.Camera.Enabled = false;
			(repeat.Output, _history) = (_history, repeat.Output);
			_history.LastFrame = Application.FrameCount;
		}

		// Children always have a higher index than their parents. Lower
		// priorities render first so each sample reads a completed target.
		for ( int i = _viewCount - 1; i >= 0; i-- )
		{
			var capture = _views[i];
			var resolution = i == 0 ? size : new Vector2( (int)size.x / 2, (int)size.y / 2 );
			// At the crossing the clip plane runs through the eye, making the
			// oblique matrix singular. Rays already inside the room need no clip.
			var insideRoom = capture.Clip.GetDistance( capture.Eye.Position ) >= -SurfaceOffset;
			var matrix = insideRoom || (i == 0 && beyond) ? projection : Matrix.CreateObliqueProjection( capture.Eye, capture.Clip, projection );
			// The cap and the narrow rim need screen UVs. Their texture
			// coordinates no longer map linearly to a cropped viewport.
			var viewport = resolution;
			if ( !(i == 0 && (near || _clearRadius > ClearRadius)) && !camera.CustomProjectionMatrix.HasValue )
				resolution = CropView( capture, viewport, ref matrix );
			capture.Cropped = resolution != viewport;
			capture.Projection = matrix;
			capture.Output = Resize( capture.Output, resolution );
			capture.Output.LastFrame = Application.FrameCount;

			for ( int j = 0; j < capture.Visible; j++ )
			{
				var opening = capture.Openings[j];
				var entry = opening.Surface;
				var attributes = opening.Renderer.Attributes;
				var transition = entry.TransitionAt( capture.Eye.Position );
				if ( opening == next && useHistory )
				{
					SetHistoryProjection( entry, attributes, entry.Through( capture.Eye ) );
					entry.SetSurfaceAttributes( attributes, _history.Texture, transition, true );
				}
				else
				{
					var child = opening.Child;
					var projected = child != null && (capture.Cropped || child.Cropped);
					if ( projected ) entry.SetViewProjection( attributes, capture.Eye, child.Projection );
					entry.SetSurfaceAttributes( attributes, child?.Output.Texture, transition, projected );
				}
			}
			PrepareCapture( capture, i, camera, matrix, zNear );
		}
		_previous = repeat == null ? default : new History( repeat, repeat.Entry, repeat.Entry.LinkVersion, repeat.Eye, repeat.Projection );
		var root = _views[0];
		cropped = root.Cropped;
		if ( cropped ) SetViewProjection( _renderer.Attributes, eye, root.Projection );
		return root.Output.Texture;
	}

	// Intersect the next portal rays with the entrance plane and project into the
	// last capture. Keep the homogeneous divisor until the pixel shader so oblique
	// views stay projective. Sampling the same screen UV here would freeze the center.
	void SetHistoryProjection( PortalSurface entry, RenderAttributes attributes, Transform eye )
	{
		var previous = _previous.Eye;
		var normal = entry.WorldRotation.Forward;
		var distance = (eye.Position - entry.Aperture.Position).Dot( normal );
		Vector3 HistoryUv( float u, float v )
		{
			var point = entry.Linked.Aperture.PointToWorld( new Vector3( 0, (2 * u - 1) * entry.Size.HalfWidth, (1 - 2 * v) * entry.Size.HalfHeight ) );
			var ray = point - eye.Position;
			var delta = ray * distance - (eye.Position - previous.Position) * ray.Dot( normal );
			return Project( _previous.Projection, previous.Rotation.Inverse * delta );
		}
		var origin = HistoryUv( 0, 0 );
		SetProjection( attributes, origin, HistoryUv( 1, 0 ) - origin, HistoryUv( 0, 1 ) - origin );
	}
}
