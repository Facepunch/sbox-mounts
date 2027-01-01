using System;
using Sandbox.Rendering;

namespace Source1.Portals;

/// <summary>
/// One end of a portal pair. Draws what is beyond its linked portal into its oval, and carries the local player and
/// locally simulated props through to the linked portal with their momentum. The local frame faces out of the
/// surface: forward is the surface normal, up is the top of the oval.
/// </summary>
[Hide]
public sealed partial class PortalSurface : Component, ICameraModifier, IVisibilitySource, Component.ISceneStage
{
	/// <summary>Half extents of the opening in world units.</summary>
	public const float HalfWidth = 32, HalfHeight = 54;

	/// <summary>Excluded from portal views, which would otherwise draw the oval at their own clip plane.</summary>
	public const string Tag = "source1_portal";

	/// <summary>How far in front of the wall the oval is drawn.</summary>
	const float SurfaceOffset = 0.025f;

	// The transform is anchored to the supporting wall. The visible opening
	// sits just in front of it. Map that plane exactly onto its partner so
	// the main depth test and the capture's near clip meet on the same edge.
	Transform Aperture => WorldTransform.WithPosition( WorldTransform.PointToWorld( Vector3.Forward * SurfaceOffset ) );
	static readonly Rotation HalfTurn = new( 0, 0, 1, 0 );

	/// <summary>Time for the opening to expand to full size.</summary>
	const float OpenTime = 0.5f;
	const float StaticFadeTime = 1f;

	/// <summary>Brightness of the static overlay.</summary>
	const float ColorScale = 4f;

	internal PortalSize Size { get; set; } = new( 1 );
	public PortalSurface Linked { get; set; }
	public int LinkageGroup { get; set; }
	public bool IsSecondary { get; set; }
	const string MountName = "portal";

	SkinnedModelRenderer _renderer;
	CommandList _refraction;
	TimeSince _opened;
	float _static;
	GameObject _rig;

	static Model _quad;
	static Material _material;

	// The owning gun or map entity holds the replicated activation state.
	internal Action Fizzle { get; set; }
	internal int LinkVersion { get; private set; }
	internal bool IsLinked => Linked.IsValid() && Linked.Active && Linked.Size == Size;

	internal readonly List<(PhysicsBody Body, Transform Pose)> Supports = [];

	internal void SetSupports( IEnumerable<PhysicsBody> panels )
	{
		Supports.Clear();
		foreach ( var panel in panels.Distinct() )
			if ( panel is { IsValid: true } ) Supports.Add( (panel, panel.Transform) );
	}

	bool LostSupport()
	{
		foreach ( var (body, pose) in Supports )
			if ( !body.IsValid || body.Transform != pose ) return true;
		return false;
	}

	IDisposable _contactHook, _crossingHook;

	protected override void OnEnabled()
	{
		GameObject.Tags.Add( Tag );
		InstallCollisionRules( Scene );
		_layer = ((Rules)Scene.PhysicsWorld.CollisionRules).AcquireLayer();
		_contactHook = Scene.AddHook( GameObjectSystem.Stage.PhysicsStep, -1, ResolveContacts,
			nameof( PortalSurface ), "Resolve contacts through linked portals" );
		_crossingHook = Scene.AddHook( GameObjectSystem.Stage.PhysicsStep, 1, FinishCrossings,
			nameof( PortalSurface ), "Resolve portal crossings after the movement step" );
		PortalWorldGeometry.Invalidate( Scene );
		_opened = 0;
		if ( Application.IsDedicatedServer ) return;
		var face = new GameObject( GameObject, false, "Portal face" );
		face.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		face.NetworkMode = NetworkMode.Never;
		face.Tags.Add( Tag );
		_renderer = face.AddComponent<SkinnedModelRenderer>();
		_renderer.UseAnimGraph = false;
		_renderer.Model = Quad();
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		SetTextures( _renderer.Attributes );
		face.Enabled = true;
		StartAmbientEffects();
	}

	internal void Link( PortalSurface other )
	{
		if ( Linked == other ) return;
		Unlink();
		other.Unlink();
		Linked = other;
		other.Linked = this;
	}

	void Unlink()
	{
		if ( Linked.IsValid() && Linked.Linked == this )
		{
			ResetCrossings();
			Linked.ResetCrossings();
			Linked.Linked = null;
		}
		Linked = null;
	}

	void ResetCrossings()
	{
		InvalidateExit();
		ReleaseTravellers();
		SetEnvironmentActive( false );
	}

	void InvalidateExit()
	{
		LinkVersion++;
		RemoveWalkLink();
		ClearLighting();
		ClearRemoteClones();
		_previous = default;
		DestroyEnvironment();
	}

	protected override void OnDisabled()
	{
		_contactHook?.Dispose();
		_contactHook = null;
		_crossingHook?.Dispose();
		_crossingHook = null;
		if ( Supports.Count > 0 ) PortalWorldGeometry.Invalidate( Scene );
		Supports.Clear();
		Unlink();
		ResetCrossings();
		DestroyEnvironment();
		if ( _layer is not null ) _layer.InUse = false;
		_layer = null;
		if ( _rig.IsValid() ) _rig.Destroy();
		_rig = null;
		ReleaseViews();
		if ( _renderer.IsValid() ) _renderer.GameObject.Destroy();
		_renderer = null;
		_refraction = null;
	}

	/// <summary>
	/// Briefly restore static when the other end moves.
	/// </summary>
	public void Disturb()
	{
		_static = 1;
		_previous = default;
	}

	/// <summary>The portal was shot onto a new spot: open it again there.</summary>
	public void Reopen()
	{
		PortalWorldGeometry.Invalidate( Scene );
		_opened = 0;
		if ( _rig.IsValid() )
			foreach ( var effect in _rig.GetComponentsInChildren<ParticleEffect>() ) effect.Clear();
		ResetCrossings();

		// The other opening is still passable. Retain its travellers and
		// their swept positions while the exit moves during a fling.
		if ( IsLinked ) Linked.InvalidateExit();
		DestroyEnvironment();
	}

	/// <summary>
	/// The hidden model's idle animation drives the attachments for the ambient and edge effects.
	/// </summary>
	void StartAmbientEffects()
	{
		var number = IsSecondary ? 2 : 1;
		var model = Model.Load( $"mount://{MountName}/models/portals/portal{number}.mdl.vmdl" );
		if ( model is not { IsValid: true, IsError: false } ) return;

		_rig = new GameObject( GameObject, false, "Portal effects" );
		_rig.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		_rig.NetworkMode = NetworkMode.Never;
		_rig.LocalScale = Vector3.One * Size.Scale;
		var renderer = _rig.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.CreateAttachments = true;
		renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		// The MDL supplies animated particle attachments. The quad draws the portal itself.
		renderer.RenderOptions.Game = false;
		_rig.AddComponent<PropAnimation>().Sequence = "idle";
		_rig.Enabled = true;

		Attach( renderer, $"portal_{number}_particles", "particles_2" );
		Attach( renderer, $"portal_{number}_edge", "particlespin" );
	}

	void Attach( SkinnedModelRenderer renderer, string effect, string attachment )
	{
		var prefab = MountedEffects.Prefab( effect, MountName );
		var parent = renderer.GetAttachmentObject( attachment ) ?? renderer.GameObject;
		if ( !prefab.IsValid() ) return;
		var clone = prefab.Clone( new CloneConfig { Parent = parent, Transform = global::Transform.Zero, StartEnabled = false } );
		clone.NetworkMode = NetworkMode.Never;
		clone.Flags |= GameObjectFlags.NotSaved;
		// Scale attachment positions with the opening, keeping individual
		// particles at their authored size as the camera passes the rim.
		clone.WorldScale = Vector3.One;
		// They play for as long as the portal is open.
		foreach ( var temporary in clone.GetComponentsInChildren<TemporaryEffect>( true ) ) temporary.Destroy();
		clone.Enabled = true;
	}

	static Model Quad()
	{
		if ( _quad is { IsValid: true } ) return _quad;
		_material ??= Material.Create( "source1_portal_surface", "shaders/source1/portal.shader" );
		var mesh = new Mesh( _material );
		const float w = HalfWidth, h = HalfHeight;
		// Forward is the normal, so the oval spans left (y) and up (z), drawn just off the wall.
		Vertex Corner( float u, float v ) => new( new Vector3( SurfaceOffset, (0.5f - u) * w * 2, (0.5f - v) * h * 2 ),
			Vector3.Forward, Vector3.Right, new Vector2( u, v ) );
		var corners = new[] { Corner( 0, 0 ), Corner( 1, 0 ), Corner( 1, 1 ), Corner( 0, 0 ), Corner( 1, 1 ), Corner( 0, 1 ) };
		var bounds = new BBox( new Vector3( 0, -w, -h ), new Vector3( SurfaceOffset * 2, w, h ) );
		mesh.CreateVertexBuffer( corners.Length, corners );
		mesh.Bounds = bounds;
		return _quad = Model.Builder.AddMesh( mesh ).WithViewBounds( bounds ).Create();
	}

	/// <summary>Through this portal and out of the linked one: turned half way around the portal's up axis.</summary>
	public Transform Through( Transform world )
	{
		var local = Aperture.ToLocal( world );
		return Linked.Aperture.ToWorld( new Transform( HalfTurn * local.Position, HalfTurn * local.Rotation, local.Scale ) );
	}

	Rotation ThroughRotation => Linked.WorldRotation * HalfTurn * WorldRotation.Inverse;

	public Vector3 ThroughDirection( Vector3 direction ) => ThroughRotation * direction;

	// A linked portal can already carry the eye through while it is opening.
	// Finish the transition within a quarter-width of the aperture, easing
	// back to the normal animation one width away. Evaluate per viewpoint
	// so a close pass doesn't change the view from another room.
	(float Open, float Static) TransitionAt( Vector3 eye )
	{
		var open = Math.Clamp( _opened / OpenTime, 0, 1 );
		if ( (open >= 1 && _static <= 0) || !IsLinked ) return (open, _static);

		var local = Aperture.PointToLocal( eye );
		var distance = local.Distance( HoleBox.ClosestPoint( local ).WithX( 0 ) ) / Size.HalfWidth;
		var t = ((1 - distance) / 0.75f).Clamp( 0, 1 );
		var clear = t * t * (3 - 2 * t);
		return (open + (1 - open) * clear, _static * (1 - clear));
	}

	// Match the surface's eased radius and 1.075 UV scale so a shot or
	// grab aimed into the glowing rim still hits the wall.
	bool InsideView( Vector3 local, float amount )
	{
		var open = amount * amount * (3 - 2 * amount);
		var radius = open * open * ViewRadius;
		var uv = new Vector2( local.y / Size.HalfWidth, local.z / Size.HalfHeight );
		return radius > 0 && uv.LengthSquared <= radius * radius;
	}

	internal bool Intersects( in Ray ray, float distance, out float along )
	{
		along = 0;
		if ( !IsLinked ) return false;

		var normal = WorldRotation.Forward;
		var approach = -Vector3.Dot( normal, ray.Forward );
		if ( approach <= 0 ) return false;
		along = Vector3.Dot( ray.Position - Aperture.Position, normal ) / approach;
		if ( along <= 0 || along >= distance ) return false;

		// The collision environment is rectangular. Only the visible oval passes a ray.
		var entry = ray.Position + ray.Forward * along;
		return InsideView( Aperture.PointToLocal( entry ), TransitionAt( ray.Position ).Open );
	}

	protected override void OnPreRender()
	{
		if ( !_renderer.IsValid() || Application.IsDedicatedServer ) return;
		PrepareLighting();
		UpdateClones();

		_static = Math.Max( 0, _static - Time.Delta / StaticFadeTime );
		var camera = Scene.Camera;
		var transition = TransitionAt( camera.IsValid() ? camera.View.Position : WorldPosition );
		if ( transition.Open < 1 && _refraction is null )
		{
			_refraction = new CommandList( "Portal opening" );
			var behind = _refraction.Attributes.GrabFrameTexture( "PortalRefraction" );
			_refraction.Attributes.Set( "PortalRefractionIndex", behind.ColorIndex );
		}
		if ( !IsLinked && _views.Count > 0 ) ReleaseViews();
		var near = false;
		var cropped = false;
		_clearRadius = ClearRadius;
		var image = IsLinked ? RenderViews( camera, out near, out cropped ) : null;
		_renderer.Model = _clearRadius > ClearRadius ? Rim() : Quad();
		if ( _clearRadius > ClearRadius && _renderer.SceneModel.IsValid() )
			_renderer.SceneModel.Morphs.Set( 0, (_clearRadius - ClearRadius) / (1 - ClearRadius), 0 );
		_renderer.LocalScale = new Vector3( 1, Size.Scale, Size.Scale );
		_renderer.ExecuteBefore = transition.Open < 1 ? _refraction : null;
		SetSurfaceAttributes( _renderer.Attributes, image, transition, cropped );
		if ( _cap.IsValid() && _cap.RenderOptions.Game != near )
		{
			_cap.RenderOptions.Game = near;
			if ( !near ) _cap.Attributes.Set( "PortalView", (Texture)null );
		}
		if ( near )
		{
			_cap.Attributes.Set( "PortalCapSize", new Vector2( HalfWidth, HalfHeight ) * (2 * Size.Scale * _clearRadius / ClearRadius) );
			_cap.ExecuteBefore = _renderer.ExecuteBefore;
			SetSurfaceAttributes( _cap.Attributes, image, transition );
		}
	}

	void SetSurfaceAttributes( RenderAttributes attributes, Texture image, (float Open, float Static) transition, bool projected = false )
	{
		attributes.Set( "PortalOpen", transition.Open );
		attributes.Set( "PortalStatic", image is null ? 1f : transition.Static );
		attributes.Set( "PortalLeft", WorldRotation.Left );
		attributes.Set( "PortalUp", WorldRotation.Up );
		attributes.Set( "PortalHasView", image is not null );
		attributes.Set( "PortalHistory", projected );
		attributes.Set( "PortalView", image );
	}

	void SetTextures( RenderAttributes attributes )
	{
		attributes.Set( "PortalColorScale", ColorScale );
		if ( PortalTexture( IsSecondary ? "portal-orange-color" : "portal-blue-color" ) is { } color ) attributes.Set( "PortalColor", color );
		if ( PortalTexture( "noise-blur-256x256" ) is { } noise ) attributes.Set( "PortalNoise", noise );
	}

	Texture PortalTexture( string name ) =>
		Sandbox.Mounting.Directory.Get( MountName ) is { IsMounted: true }
			? Texture.Load( $"mount://{MountName}/materials/models/portals/{name}.vtf.vtex" ) : null;
}
