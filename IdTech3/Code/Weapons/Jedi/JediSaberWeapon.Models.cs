namespace IdTech3.jedi;

public sealed partial class JediSaberWeapon
{
	private SceneWorld sampleWorld;
	private SceneModel sampler;
	private GhoulBolt handBolt, bladeBolt;
	private Model hiltModel;
	protected override Model PickupModel
	{
		get
		{
			EnsureSampling();
			return hiltModel ?? base.PickupModel;
		}
	}
	private string loadedHilt;
	private SoundHandle hum;
	private string activeSaberLoop;
	private bool wasLit;
	private int presentedSwing;
	private void EnsureSampling()
	{
		if ( Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount )
			return;
		if ( sampler == null )
		{
			sampleWorld = new SceneWorld();
			var character = Model.Load( "mount://jediacademy/models/players/kyle/model.glm.vmdl" );
			sampler = new SceneModel( sampleWorld, character, global::Transform.Zero ) { UseAnimGraph = false };
			handBolt = GhoulBolt.Load( mount, "models/players/kyle/model.glm", character, "*r_hand" );
		}
		if ( loadedHilt != Hilt )
		{
			SaberData = JediSaberDefinition.Load( mount, Hilt );
			loadedHilt = Hilt;
			var modelMount = ModelOverridePath?.StartsWith( "mount://jk2/", StringComparison.Ordinal ) == true
				? Sandbox.Mounting.Directory.Get( "jk2" ) as JediMount : mount;
			string source = modelMount is JediOutcastMount ? ModelOverridePath["mount://jk2/".Length..^5] : SaberData.Model;
			modelMount ??= mount;
			hiltModel = Model.Load( $"mount://{modelMount.Ident}/{source}.vmdl" );
			bladeBolt = GhoulBolt.Load( modelMount, source, hiltModel, "*blade1" ) ?? GhoulBolt.Load( modelMount, source, hiltModel, "*flash" );
		}
	}
	private Transform HiltPose( Transform eye )
	{
		EnsureSampling();
		if ( sampler == null || handBolt == null )
			return eye;
		sampler.CurrentSequence.Name = PoseSequence;
		sampler.CurrentSequence.Time = PoseTime;
		sampler.Update( 0 );
		var grip = handBolt.Evaluate( index => sampler.GetBoneWorldTransform( index ) );
		grip.Position -= Vector3.Up * 60;
		return eye.ToWorld( grip );
	}
	protected override void PlaceViewModel( CameraComponent camera, in CameraView view )
	{
		if ( ViewModel.IsValid() )
			ViewModel.WorldTransform = HiltPose( view.Transform );
	}
	public bool GetBlade( out Vector3 start, out Vector3 end )
	{
		EnsureSampling();
		start = end = Vector3.Zero;
		if ( bladeBolt == null )
			return false;
		Transform hilt;
		if ( SaberInFlight )
			hilt = ThrownHilt;
		else if ( Holder is PlayerController player )
			hilt = hasPlayerHilt ? playerHilt : HiltPose( player.EyeTransform );
		else if ( WorldModel.IsValid() )
			hilt = WorldModel.WorldTransform;
		else
			return false;
		var blade = bladeBolt.Evaluate( index => hiltModel.GetBoneTransform( index ) );
		start = hilt.PointToWorld( blade.Position );
		var direction = hilt.Rotation * (-(blade.Rotation * GhoulCharacter.ModelRotation).Forward);
		end = start + direction * SaberData.Length;
		return true;
	}
	protected override void OnUpdate()
	{
		UpdateCameraMode();
		UpdatePlayerMode();
		base.OnUpdate();
		EnsureSampling();
		UpdatePlayerMode();
		bool lit = IsHeld && IsActive && Ignited;
		if ( IsHeld && WorldModel.IsValid() && Holder is PlayerController player )
			WorldModel.WorldTransform = SaberInFlight ? ThrownHilt : hasPlayerHilt ? playerHilt : HiltPose( player.EyeTransform );
		foreach ( var model in new[] { WorldModel, ViewModel }.Where( m => m.IsValid() ) )
		{
			if ( model.GetComponent<SkinnedModelRenderer>() is { } render )
			{
				render.Model = hiltModel;
				if ( model == WorldModel && model != ViewModel )
					render.RenderOptions.Game = true;
			}
			var visual = model.GetOrAddComponent<JediSaberBladeVisual>();
			visual.Weapon = this;
			visual.FirstPerson = model == ViewModel;
		}
		string loop = lit ? (SaberInFlight && !ThrowReturning ? SaberData?.SpinSound : SaberData?.LoopSound) : null;
		if ( loop != activeSaberLoop )
		{
			hum?.Stop();
			activeSaberLoop = loop;
			hum = string.IsNullOrEmpty( loop ) ? null : JediWeaponEffects.Sound( loop, SaberInFlight ? ThrownHilt.Position : WorldPosition, true );
		}
		if ( !lit )
			hadBlade = false;
		if ( hum != null )
		{
			if ( SaberInFlight )
				hum.Position = ThrownHilt.Position;
			else if ( GetBlade( out var a, out _ ) )
				hum.Position = a;
		}
		if ( lit != wasLit )
			JediWeaponEffects.Sound( lit ? SaberData?.OnSound : SaberData?.OffSound, WorldPosition );
		wasLit = lit;
		if ( SwingNumber != presentedSwing )
		{
			presentedSwing = SwingNumber;
			SetNextFire( Math.Max( 0, SwingDuration + ReturnDuration - SwingAge ) );
		}
	}
	protected override void OnDisabled()
	{
		if ( Networking.IsHost )
			SaberInFlight = false;
		throwInputHeld = false;
		npcThrowHand = null;
		RestorePlayerMode();
		RestoreCameraMode();
		hum?.Stop();
		hum = null;
		activeSaberLoop = null;
		sampleWorld?.Delete();
		sampleWorld = null;
		sampler = null;
		base.OnDisabled();
	}
}

/// <summary>Camera-facing glow sprites, a separate hot core, and a trail swept by the blade.</summary>
[Hide]
public sealed class JediSaberBladeVisual : Component
{
	public JediSaberWeapon Weapon { get; set; }
	public bool FirstPerson { get; set; }

	private const float TrailLifetime = .08f;
	private readonly List<SpriteRenderer> glowSprites = [];
	private readonly List<TrailSegment> trail = [];
	private LineRenderer core;
	private PointLight light;
	private Sprite glowSprite;
	private JediSaberColor? lastColor;
	private float length;
	private float lastSample;
	private Vector3 lastBase, lastTip;
	private bool hasTrailSample;
	private int nextTrailSegment;

	private sealed class TrailSegment( ModelRenderer renderer, Mesh mesh )
	{
		public ModelRenderer Renderer { get; } = renderer;
		public Mesh Mesh { get; } = mesh;
		public float Created { get; set; }
	}

	protected override void OnUpdate()
	{
		if ( Application.IsDedicatedServer )
			return;
		if ( !Weapon.IsValid() || Weapon.SaberData == null || !Weapon.GetBlade( out var start, out var end ) ||
			Sandbox.Mounting.Directory.Get( "jediacademy" ) is not JediAcademyMount mount )
		{
			ClearPresentation();
			return;
		}

		bool active = Weapon.IsHeld && Weapon.IsActive && Weapon.Ignited;
		float target = active ? Weapon.SaberData.Length : 0;
		length += Math.Clamp( target - length, -400 * Time.Delta, 400 * Time.Delta );
		var direction = (end - start).Normal;
		end = start + direction * length;
		var hit = Scene.Trace.Ray( start, end ).IgnoreGameObjectHierarchy( Weapon.Wielder ).IgnoreGameObjectHierarchy( Weapon.GameObject ).WithoutTags( "trigger", "jedi_projectile", "viewmodel" ).Run();
		if ( hit.Hit ) end = hit.EndPosition;

		if ( length < .5f || end.DistanceSquared( start ) < .01f )
		{
			ClearPresentation();
			return;
		}

		if ( !core.IsValid() )
		{
			core = CreateVisual( "Saber core" ).AddComponent<LineRenderer>();
			core.UseVectorPoints = true;
			core.Face = SceneLineObject.FaceMode.Camera;
			core.Opaque = false;
			core.Additive = true;
			core.Lighting = false;
			core.CastShadows = false;
			core.Color = Color.White;
			lastColor = null;
		}

		if ( lastColor != Weapon.BladeColor )
		{
			string color = Weapon.BladeColor.ToString().ToLowerInvariant();
			glowSprite = mount.NativeEffectSprite( $"gfx/effects/sabers/{color}_glow" );
			core.Texturing = core.Texturing with
			{
				Material = mount.NativeLineMaterial( $"gfx/effects/sabers/{color}_line" ),
				WorldSpace = false
			};
			lastColor = Weapon.BladeColor;
		}

		float radiusScale = length < Weapon.SaberData.Length ? 1 + 2 / length : 1;
		core.Enabled = true;
		core.Width = Weapon.SaberData.Radius * radiusScale * 2 / 3;
		core.VectorPoints = [start - direction, end];
		core.RenderOptions.Game = !FirstPerson;
		core.RenderOptions.Overlay = FirstPerson;

		UpdateGlow( start, direction, start.Distance( end ), Weapon.SaberData.Radius * .925f * radiusScale );
		UpdateTrail( start, end + direction * (hit.Hit ? 0 : 3), active && (Weapon.Attacking || Weapon.SaberSpinning) );
		if ( !light.IsValid() || light.GameObject == GameObject )
		{
			if ( light.IsValid() ) light.Destroy();
			light = CreateVisual( "Saber light" ).AddComponent<PointLight>();
			light.Shadows = false;
		}
		light.Enabled = active && !FirstPerson;
		light.Radius = length * 1.4f;
		light.WorldPosition = (start + end) * .5f;
		light.LightColor = JediSaberRules.Color( Weapon.BladeColor ) * 1.5f;
	}

	private GameObject CreateVisual( string name )
	{
		var child = new GameObject( GameObject, true, name );
		child.Flags |= GameObjectFlags.NotNetworked | GameObjectFlags.NotSaved;
		return child;
	}

	private void UpdateGlow( Vector3 start, Vector3 direction, float visibleLength, float radius )
	{
		int used = 0;
		if ( glowSprite != null )
		{
			// Raven spaces the sprite centres by 65% of the current glow radius.
			for ( float along = visibleLength; along > 0 && used < 100; along -= radius * .65f )
			{
				SetGlowSprite( used++, start + direction * along, radius );
				radius += .017f;
			}
			SetGlowSprite( used++, start, 5.625f );
		}
		for ( int i = used; i < glowSprites.Count; i++ )
			glowSprites[i].Enabled = false;
	}

	private void SetGlowSprite( int index, Vector3 position, float radius )
	{
		if ( index == glowSprites.Count )
		{
			var sprite = CreateVisual( "Saber halo" ).AddComponent<SpriteRenderer>();
			sprite.Billboard = SpriteRenderer.BillboardMode.Always;
			sprite.PlaybackSpeed = 0;
			sprite.Lighting = false;
			sprite.Shadows = false;
			sprite.Opaque = false;
			sprite.Additive = true;
			glowSprites.Add( sprite );
		}

		var glow = glowSprites[index];
		glow.Sprite = glowSprite;
		glow.WorldPosition = position;
		glow.WorldScale = Vector3.One;
		glow.Size = new Vector2( radius * 2 );
		glow.Color = Color.White;
		glow.RenderOptions.Game = !FirstPerson;
		glow.RenderOptions.Overlay = FirstPerson;
		glow.Enabled = true;
	}

	private void UpdateTrail( Vector3 start, Vector3 tip, bool swinging )
	{
		float now = Time.Now;
		foreach ( var segment in trail )
		{
			float fade = 1 - (now - segment.Created) / TrailLifetime;
			if ( !segment.Renderer.Enabled ) continue;
			segment.Renderer.Enabled = fade > 0;
			segment.Renderer.Tint = new Color( Math.Max( 0, fade ) );
		}

		if ( !swinging )
		{
			hasTrailSample = false;
			return;
		}

		float elapsed = now - lastSample;
		if ( hasTrailSample && elapsed < .012f ) return;
		if ( hasTrailSample && elapsed < .12f && start.DistanceSquared( lastBase ) < 96 * 96 &&
			tip.DistanceSquared( lastTip ) is > .25f and < 96 * 96 )
			AddTrailSegment( start, tip, now, elapsed / TrailLifetime );

		lastBase = start;
		lastTip = tip;
		lastSample = now;
		hasTrailSample = true;
	}

	private void AddTrailSegment( Vector3 start, Vector3 tip, float now, float oldU )
	{
		const int capacity = 8;
		var color = (Color32)JediSaberRules.Color( Weapon.BladeColor );
		var axis = (tip - start).Normal;
		var normal = Vector3.Cross( axis, lastTip - tip ).Normal;
		Id3Vertex Vertex( Vector3 point, float u, float v ) => new()
		{
			Position = point - start, Normal = normal, Tangent = new Vector4( axis, 1 ),
			TexCoord = new Vector2( u, v ), Color = color
		};
		Span<Id3Vertex> vertices =
		[
			Vertex( start, 0, 1 ), Vertex( tip, 0, 0 ),
			Vertex( lastTip, oldU, 0 ), Vertex( lastBase, oldU, 1 )
		];

		if ( nextTrailSegment == trail.Count )
		{
			var material = Material.Load( "mount://jediacademy/gfx/effects/sabers/saberblur.vmat" );
			if ( material == null || material.IsError ) return;
			var mesh = new Mesh( material )
			{
				Bounds = new BBox( new Vector3( -176 ), new Vector3( 176 ) )
			};
			mesh.CreateVertexBuffer( 4, vertices );
			mesh.CreateIndexBuffer( 6, new[] { 0, 1, 2, 0, 2, 3 } );
			var renderer = CreateVisual( "Saber swing trail" ).AddComponent<ModelRenderer>();
			renderer.Model = Model.Builder.AddMesh( mesh ).Create();
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			trail.Add( new TrailSegment( renderer, mesh ) );
		}

		var segment = trail[nextTrailSegment];
		nextTrailSegment = (nextTrailSegment + 1) % capacity;
		segment.Mesh.SetVertexBufferData( vertices );
		segment.Created = now;
		segment.Renderer.WorldTransform = new Transform( start, Rotation.Identity );
		segment.Renderer.RenderOptions.Game = !FirstPerson;
		segment.Renderer.RenderOptions.Overlay = FirstPerson;
		segment.Renderer.Tint = Color.White;
		segment.Renderer.Enabled = true;
	}

	private void ClearPresentation()
	{
		if ( core.IsValid() ) core.Enabled = false;
		if ( light.IsValid() ) light.Enabled = false;
		foreach ( var sprite in glowSprites ) sprite.Enabled = false;
		foreach ( var segment in trail ) segment.Renderer.Enabled = false;
		hasTrailSample = false;
	}
}
