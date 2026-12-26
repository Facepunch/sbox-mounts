using System;
using Sandbox.Rendering;

namespace Source1.Portals;

/// <summary>
/// One end of a portal pair. Draws what is beyond its linked portal into its oval, and carries the local player and
/// locally simulated props through to the linked portal with their momentum. The local frame faces out of the
/// surface: forward is the surface normal, up is the top of the oval.
/// </summary>
[Hide]
public sealed partial class PortalSurface : Component, ICameraModifier
{
	/// <summary>Half extents of the opening in world units.</summary>
	public const float HalfWidth = 32, HalfHeight = 54;

	/// <summary>Excluded from portal views, which would otherwise draw the oval at their own clip plane.</summary>
	public const string Tag = "source1_portal";

	/// <summary>How far in front of the wall the oval is drawn.</summary>
	const float SurfaceOffset = 0.025f;

	/// <summary>Time for the opening to expand to full size.</summary>
	const float OpenTime = 0.5f;
	const float StaticFadeTime = 1f;

	/// <summary>Brightness of the static overlay.</summary>
	const float ColorScale = 4f;

	public PortalSurface Linked { get; set; }
	public bool IsSecondary { get; set; }
	public string MountName { get; set; } = "portal";

	ModelRenderer _renderer;
	CommandList _refraction;
	TimeSince _opened;
	float _static;
	GameObject _rig;

	static Model _quad;
	static Material _material;

	bool IsLinked => Linked.IsValid() && Linked.Active;

	protected override void OnEnabled()
	{
		GameObject.Tags.Add( Tag );
		InstallCollisionRules( Scene );
		_opened = 0;
		if ( Application.IsDedicatedServer ) return;
		_renderer ??= GameObject.GetOrAddComponent<ModelRenderer>();
		_renderer.Model = Quad();
		_renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
		SetTextures( _renderer.Attributes );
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
		if ( Linked.IsValid() && Linked.Linked == this ) Linked.Linked = null;
		Linked = null;
	}

	protected override void OnDisabled()
	{
		Unlink();
		_viewer = null;
		_eyeOffset = default;
		ReleaseTravellers();
		ClearRemoteClones();
		DestroyEnvironments();
		if ( _rig.IsValid() ) _rig.Destroy();
		_rig = null;
		ReleaseViews();
		if ( _renderer.IsValid() ) _renderer.ExecuteBefore = null;
		_refraction = null;
	}

	/// <summary>
	/// Briefly restore static when the other end moves.
	/// </summary>
	public void Disturb()
	{
		_static = 1;
		_historyValid = false;
	}

	/// <summary>The portal was shot onto a new spot: open it again there.</summary>
	public void Reopen()
	{
		_opened = 0;
		_historyValid = false;
		if ( _rig.IsValid() )
			foreach ( var effect in _rig.GetComponentsInChildren<ParticleEffect>() ) effect.Clear();
		ReleaseTravellers();
		ClearRemoteClones();
		DestroyEnvironments();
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
		var local = WorldTransform.ToLocal( world );
		var flip = Rotation.FromYaw( 180 );
		return Linked.WorldTransform.ToWorld( new Transform( flip * local.Position, flip * local.Rotation, local.Scale ) );
	}

	Rotation ThroughRotation => Linked.WorldRotation * Rotation.FromYaw( 180 ) * WorldRotation.Inverse;

	public Vector3 ThroughDirection( Vector3 direction ) => ThroughRotation * direction;

	bool Intersects( in Ray ray, float distance, out float along )
	{
		along = 0;
		if ( !IsLinked ) return false;

		var normal = WorldRotation.Forward;
		var approach = -Vector3.Dot( normal, ray.Forward );
		if ( approach <= 0 ) return false;
		along = Vector3.Dot( ray.Position - WorldPosition, normal ) / approach;
		if ( along <= 0 || along >= distance ) return false;

		// The collision environment is rectangular. Only the visible oval passes a ray.
		var entry = ray.Position + ray.Forward * along;
		var local = WorldTransform.PointToLocal( entry );
		var uv = new Vector2( local.y / HalfWidth, local.z / HalfHeight );
		var open = Math.Clamp( _opened / OpenTime, 0, 1 );
		return uv.LengthSquared <= open * open * open * open;
	}

	protected override void OnPreRender()
	{
		if ( !_renderer.IsValid() || Application.IsDedicatedServer ) return;
		UpdateClones();

		_static = Math.Max( 0, _static - Time.Delta / StaticFadeTime );
		if ( _opened < OpenTime && _refraction is null )
		{
			_refraction = new CommandList( "Portal opening" );
			var behind = _refraction.Attributes.GrabFrameTexture( "PortalRefraction" );
			_refraction.Attributes.Set( "PortalRefractionIndex", behind.ColorIndex );
		}
		if ( !IsLinked && _views.Count > 0 ) ReleaseViews();
		var near = false;
		var image = IsLinked ? RenderViews( Scene.Camera, out near ) : null;
		_renderer.ExecuteBefore = _opened < OpenTime ? _refraction : null;
		SetSurfaceAttributes( _renderer.Attributes, image );
		if ( _cap.IsValid() ) _cap.RenderOptions.Game = near;
		if ( near )
		{
			_cap.ExecuteBefore = _renderer.ExecuteBefore;
			SetSurfaceAttributes( _cap.Attributes, image );
		}
	}

	void SetSurfaceAttributes( RenderAttributes attributes, Texture image, bool history = false )
	{
		attributes.Set( "PortalOpen", Math.Clamp( _opened / OpenTime, 0, 1 ) );
		attributes.Set( "PortalStatic", image is null ? 1f : _static );
		attributes.Set( "PortalLeft", WorldRotation.Left );
		attributes.Set( "PortalUp", WorldRotation.Up );
		attributes.Set( "PortalHasView", image is not null );
		attributes.Set( "PortalHistory", history );
		if ( image is not null ) attributes.Set( "PortalView", image );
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
