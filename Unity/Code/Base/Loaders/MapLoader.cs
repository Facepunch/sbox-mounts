using System.Numerics;
using Sandbox.Volumes;

namespace Unity;

internal sealed class MapLoader : SceneLoader<GameMount>
{
	readonly SerializedFile[] levels;
	public override string Title { get; }

	public MapLoader( SerializedFile level, string title ) : this( [level], title ) { }

	public MapLoader( SerializedFile[] levels, string title )
	{
		this.levels = levels;
		Title = title;
	}

	readonly Dictionary<ObjectRef, MeshData> meshes = [];
	readonly Dictionary<(ObjectRef Mesh, int Surface), StaticGeometry.Part> parts = [];
	readonly Dictionary<ObjectRef, GameObject> bodies = [];
	readonly Dictionary<ObjectRef, GameObject> anchors = [];
	readonly Dictionary<ObjectRef, Matrix4x4> batches = [];
	List<Model> models = [];
	PhysicsGroupDescription physics;

	protected override void BuildScene()
	{
		var scans = new IDisposable[levels.Length];
		try
		{
			for ( int i = 0; i < levels.Length; i++ ) scans[i] = levels[i].Scan();

			var geometry = new StaticGeometry();
			foreach ( var level in levels )
			{
				foreach ( var root in SceneNode.Roots( level ) )
					if ( root.IsActive ) Visit( root, null, geometry, ModelSource.LowerLods( root ) );
				foreach ( var joint in level.All( ClassId.ConfigurableJoint ) ) AddJoint( joint.Open().Reference(), JointData.Read( joint ) );
			}

			var world = new GameObject( true, "World" );
			world.AddComponent<MapNavMesh>();
			models = geometry.Build( world, Path );
			physics = geometry.CreatePhysics( Path );
			if ( physics is not null )
			{
				var collider = world.AddComponent<PhysicsCollider>();
				collider.Physics = physics;
				collider.Static = true;
			}

			var settings = levels.Select( level => level.All( ClassId.RenderSettings ).FirstOrDefault() ).FirstOrDefault( s => !s.IsNull );
			if ( !settings.IsNull ) BuildEnvironment( new( settings ) );

			Host.OnMapBuilt( levels, bodies );
		}
		finally
		{
			foreach ( var scan in scans ) scan?.Dispose();
			meshes.Clear();
			parts.Clear();
			bodies.Clear();
			anchors.Clear();
			batches.Clear();
		}
	}

	protected override void OnSceneUnloaded()
	{
		models = [];
		physics = null;
	}

	MeshData Mesh( ObjectRef asset )
	{
		if ( asset.IsNull ) return null;
		return meshes.TryGetValue( asset, out var mesh ) ? mesh : meshes[asset] = new( Host.Data, asset );
	}

	void Visit( SceneNode node, GameObject owner, StaticGeometry geometry, HashSet<ObjectRef> lowerLods )
	{
		if ( Host.IsNavBlocker( node ) )
		{
			AddNavBlocker( node );
			return;
		}
		if ( Host.IsHidden( node ) ) return;
		var placement = Host.ModelFor( node.Object );
		if ( placement is not null && Host.SkipPlacement( placement.Path ) ) return;
		bool physicsBody = Host.IsMapPhysicsBody( node );
		if ( placement is not null && (ModelSource.IsSeparate( node ) || physicsBody) && Model.Load( placement.Path ) is { IsError: false } model )
		{
			owner = PlaceModel( node, placement, model );
		}
		else if ( owner is null && physicsBody )
		{
			owner = PlaceSceneBody( node );
		}
		else if ( owner is null )
		{
			AddStatic( node, geometry, lowerLods );
		}
		// Static-batched renderers are not part of a model, but their mesh still has to be drawn.
		if ( physicsBody ) AddStaticVisual( node, geometry, lowerLods, true );

		foreach ( var component in node.Components )
		{
			switch ( component.Class )
			{
				case ClassId.Light: AddLight( node, LightData.Read( component ), owner ); break;
				case ClassId.AudioSource: AddSound( node, AudioSourceData.Read( component ), owner ); break;
				case ClassId.ReflectionProbe: AddProbe( node, ReflectionProbeData.Read( component ) ); break;
				case ClassId.Terrain: AddTerrain( node, component, geometry ); break;
			}
		}
		if ( Host.IsPlayerStart( node ) ) AddSpawn( node );

		foreach ( var child in node.Children )
			if ( child.IsActive ) Visit( child, owner, geometry, lowerLods );
	}

	void AddNavBlocker( SceneNode node )
	{
		if ( !node.World.TryDecompose( out var transform ) ) return;
		var volume = NavBlockerVolume( node, transform.Scale );
		if ( volume is null ) return;
		var go = new GameObject( false, node.Name )
		{
			WorldTransform = new( transform.Position, transform.Rotation )
		};
		var area = go.AddComponent<NavMeshArea>();
		area.IsBlocker = true;
		area.Margin = 0;
		area.SceneVolume = volume.Value;
		go.Enabled = true;
	}

	SceneVolume? NavBlockerVolume( SceneNode node, Vector3 objectScale )
	{
		var filter = node.Component( ClassId.MeshFilter );
		if ( filter.IsNull ) return null;
		var reader = filter.Open();
		reader.Reference();
		var mesh = Mesh( reader.Reference() );
		if ( mesh is null || mesh.Positions.Length == 0 ) return null;
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		foreach ( var position in mesh.Positions )
		{
			var p = Space.Position( position );
			min = Vector3.Min( min, p );
			max = Vector3.Max( max, p );
		}
		var center = (min + max) * 0.5f;
		var size = max - min;
		// The artist blocker is scaled by its object transform, but our volume object keeps unit scale.
		center = new( center.x * objectScale.x, center.y * objectScale.y, center.z * objectScale.z );
		size = new( size.x * objectScale.x, size.y * objectScale.y, size.z * objectScale.z );
		if ( MathF.Abs( size.x - size.y ) < MathF.Max( size.x, size.y ) * 0.05f && size.z > MathF.Max( size.x, size.y ) )
		{
			float radius = MathF.Max( size.x, size.y ) * 0.5f;
			float half = MathF.Max( size.z * 0.5f - radius, 0 );
			return new SceneVolume
			{
				Type = SceneVolume.VolumeTypes.Capsule,
				Capsule = new( center - new Vector3( 0, 0, half ), center + new Vector3( 0, 0, half ), radius )
			};
		}
		return new SceneVolume
		{
			Type = SceneVolume.VolumeTypes.Box,
			Box = BBox.FromPositionAndSize( center, size )
		};
	}

	void AddTerrain( SceneNode node, ObjectRef component, StaticGeometry geometry )
	{
		var reader = component.Open();
		reader.Skip( 12 ); // owner
		bool enabled = reader.Bool();
		reader.Align();
		if ( !enabled ) return;
		var data = reader.Reference();
		if ( data.IsNull ) return;
		try
		{
			TerrainBuilder.Add( Host, Path, node, data, geometry );
		}
		catch ( Exception e ) when ( e is NotSupportedException or InvalidDataException )
		{
			// Terrain with grass, details or trees is not supported yet; the rest of the map still loads.
		}
	}

	void AddStatic( SceneNode node, StaticGeometry geometry, HashSet<ObjectRef> lowerLods )
	{
		AddStaticVisual( node, geometry, lowerLods, false );

		if ( Host.IsPassable( node ) ) return;
		foreach ( var component in node.Components )
			if ( ColliderData.Is( component.Class ) && new ColliderData( component ) is { IsSolid: true } shape )
				Geometry.AddShape( geometry.Body( Host.SurfaceName( shape.Surface ) ), Mesh( shape.Mesh ), shape, node.World, false );
	}

	void AddStaticVisual( SceneNode node, StaticGeometry geometry, HashSet<ObjectRef> lowerLods, bool batchedOnly )
	{
		foreach ( var part in ModelSource.PartsOf( Host, node ) )
		{
			var renderer = part.Renderer;
			if ( lowerLods.Contains( renderer.Self ) || (batchedOnly && !renderer.IsBatched) ) continue;
			var matrix = node.World;
			if ( renderer.IsBatched && !batches.TryGetValue( renderer.BatchRoot, out matrix ) )
				batches[renderer.BatchRoot] = matrix = renderer.BatchRoot.IsNull ? Matrix4x4.Identity : SceneNode.Read( renderer.BatchRoot.Open().Reference() ).World;
			var mesh = Mesh( part.Mesh );
			int available = renderer.IsBatched ? renderer.SubMeshCount : mesh.SubMeshes.Length;
			for ( int i = 0; i < Math.Min( renderer.Materials.Length, available ); i++ )
				AddPart( geometry, part.Mesh, mesh, renderer.FirstSubMesh + i, matrix, Host.LoadMaterial( renderer.Materials[i] ), renderer.CastsShadows );
		}
	}

	void AddPart( StaticGeometry geometry, ObjectRef asset, MeshData mesh, int surface, Matrix4x4 matrix, Material material, bool shadows )
	{
		if ( surface >= mesh.SubMeshes.Length ) return;
		StaticGeometry.Part Convert( Matrix4x4 place )
		{
			var vertices = Geometry.Vertices( mesh, mesh.SubMeshes[surface], place );
			return new( vertices, Geometry.Indices( mesh, mesh.SubMeshes[surface], place ), BBox.FromPoints( vertices.Select( v => v.Position ) ) );
		}

		// Objects that are sheared by their parents can't be placed with a scale, so they get their own vertices.
		if ( !matrix.TryDecompose( out var transform ) )
		{
			geometry.Add( Convert( matrix ), Transform.Zero, material, shadows );
			return;
		}
		if ( !parts.TryGetValue( (asset, surface), out var part ) ) parts[(asset, surface)] = part = Convert( Matrix4x4.Identity );
		geometry.Add( part, transform, material, shadows );
	}

	GameObject PlaceModel( SceneNode node, ModelLoader placement, Model model )
	{
		node.World.TryDecompose( out var transform );
		transform.Scale /= placement.Scale;
		var go = new GameObject( false, node.Name ) { WorldTransform = transform };
		if ( model.BoneCount > 0 )
		{
			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			if ( model.AnimationCount > 0 )
			{
				renderer.Sequence.Name = model.GetAnimationName( 0 );
				renderer.Sequence.Looping = true;
			}
		}
		else
		{
			// Only props can break.
			if ( model.Data.Health > 0 ) go.AddComponent<Prop>().Model = model;
			else
			{
				go.AddComponent<ModelRenderer>().Model = model;
				go.AddComponent<ModelCollider>().Model = model;
				var body = go.AddComponent<Rigidbody>();
				ApplyBody( body, node.Body );
			}
			bodies[node.Object] = go;
		}
		go.Enabled = true;
		return go;
	}

	GameObject PlaceSceneBody( SceneNode node )
	{
		var source = new ModelSource( Host, node, ResourceIndex.Kind.Model );
		if ( source.Parts.Count == 0 && source.Shapes.Count == 0 ) return null;
		var size = Matrix4x4.CreateScale( source.Scale.x, source.Scale.y, source.Scale.z );
		var model = new PropBuilder( Host, source ).Build( $"{Path}/scene_{node.Object.Id}", size, 0 );
		node.World.TryDecompose( out var transform );
		transform.Scale /= source.Scale;
		var go = new GameObject( false, node.Name ) { WorldTransform = transform };
		if ( model.MeshCount > 0 ) go.AddComponent<ModelRenderer>().Model = model;
		go.AddComponent<ModelCollider>().Model = model;
		ApplyBody( go.AddComponent<Rigidbody>(), node.Body );
		bodies[node.Object] = go;
		go.Enabled = true;
		return go;
	}

	static void ApplyBody( Rigidbody body, BodyData? data )
	{
		if ( data is not { } settings ) return;
		body.MotionEnabled = !settings.IsKinematic;
		body.Gravity = settings.UseGravity;
		body.LinearDamping = settings.LinearDamping;
		body.AngularDamping = settings.AngularDamping;
		if ( settings.Mass > 0 ) body.MassOverride = settings.Mass;
	}

	void AddJoint( ObjectRef obj, JointData data )
	{
		if ( data.Unconstrained ) return;
		if ( !bodies.TryGetValue( obj, out var body ) ) return;
		var node = SceneNode.Read( obj );
		var otherRef = data.Body.IsNull ? default : data.Body.Open().Reference();
		var other = otherRef.IsNull ? null : bodies.GetValueOrDefault( otherRef );
		var otherNode = otherRef.IsNull ? null : SceneNode.Read( otherRef );
		// A kinematic connected body still needs a body to anchor the joint's second frame.
		if ( other is null && otherNode?.Body is { IsKinematic: true } )
		{
			if ( !anchors.TryGetValue( otherRef, out other ) )
			{
				otherNode.World.TryDecompose( out var anchorTransform );
				other = new GameObject( false, otherNode.Name ) { WorldTransform = anchorTransform };
				var anchorBody = other.AddComponent<Rigidbody>();
				anchorBody.MotionEnabled = false;
				anchorBody.Gravity = false;
				other.Enabled = true;
				anchors[otherRef] = other;
			}
		}
		var axis = Geometry.Direction( node.World, Space.Direction( data.Axis ) );
		int sliderAxis = data.SliderAxis;
		bool slider = sliderAxis >= 0 && data is { Twist: { x: 0, y: 0 }, Swing: 0 };
		Vector3 slideDirection = default;
		Rotation rotation;
		if ( slider )
		{
			var localSlide = sliderAxis switch
			{
				0 => data.Axis,
				1 => data.Secondary,
				_ => Vector3.Cross( data.Axis, data.Secondary )
			};
			slideDirection = Geometry.Direction( node.World, Space.Direction( localSlide ) ).Normal;
			rotation = Rotation.LookAt( slideDirection, MathF.Abs( slideDirection.z ) > 0.99f ? Vector3.Forward : Vector3.Up );
		}
		else rotation = Rotation.FromToRotation( Vector3.Up, axis );
		GameObject End( GameObject parent, SceneNode source, Vector3 offset ) => new( true, "Joint" )
		{
			Parent = parent,
			WorldTransform = new( source.World.Transform( Space.Position( offset ) ), rotation )
		};

		var go = End( body, node, data.Anchor );
		Joint joint;
		if ( slider )
		{
			float limit = data.LinearLimit * Space.Scale;
			var sliderJoint = go.AddComponent<SliderJoint>();
			sliderJoint.MinLength = -limit;
			sliderJoint.MaxLength = limit;
			float mass = Math.Max( node.Body?.Mass ?? 1, 0.01f );
			if ( data.LinearSpring > 0 && data.LinearSpring < 1e10f )
			{
				sliderJoint.Motor = SliderJoint.MotorMode.TargetPosition;
				sliderJoint.TargetPosition = data.LinearTarget * Space.Scale;
				sliderJoint.Frequency = Math.Clamp( MathF.Sqrt( data.LinearSpring / mass ) / (2 * MathF.PI), 0.05f, 60f );
				sliderJoint.DampingRatio = Math.Clamp( data.LinearDamper / (2 * MathF.Sqrt( data.LinearSpring * mass )), 0.2f, 2f );
			}
			else if ( data.LinearSpring >= 1e10f )
			{
				sliderJoint.Motor = SliderJoint.MotorMode.TargetPosition;
				sliderJoint.TargetPosition = data.LinearTarget * Space.Scale;
				sliderJoint.Frequency = 5;
				sliderJoint.DampingRatio = 1.5f;
			}
			else
			{
				sliderJoint.Friction = 0;
			}
			joint = sliderJoint;
		}
		else if ( data is { Twist: { x: 0, y: 0 }, Swing: 0 } )
			joint = go.AddComponent<FixedJoint>();
		else
		{
			var ball = go.AddComponent<BallJoint>();
			ball.TwistLimitEnabled = data.Twist is not null;
			// Turning is the other way around with Unity's left-handed axes.
			if ( data.Twist is { } twist ) ball.TwistLimit = new( -twist.y, -twist.x );
			ball.SwingLimitEnabled = data.Swing is not null;
			ball.SwingLimit = new( 0, data.Swing ?? 0 );
			if ( data.AngularSpring > 0 )
			{
				var inertia = EstimateAngularInertia( node );
				// A joint between two dynamic bodies drives their reduced inertia.
				if ( otherNode?.Body is { IsKinematic: false } ) inertia = ReducedInertia( inertia, EstimateAngularInertia( otherNode ) );
				ball.Motor = BallJoint.MotorMode.TargetRotation;
				ball.TargetRotation = Rotation.Identity;
				// s&box's ball motor takes angular frequency directly (radians per second).
				ball.Frequency = Math.Clamp( MathF.Sqrt( data.AngularSpring / inertia ), 0.05f, 200f );
				ball.DampingRatio = Math.Clamp( data.AngularDamper / (2 * MathF.Sqrt( data.AngularSpring * inertia )), 0f, 5f );
			}
			joint = ball;
		}
		joint.EnableCollision = data.Collision;
		if ( other is not null && otherNode is not null )
		{
			// A button mounted on a moving body (a cart, a door) stores zero anchors even though the bodies are apart.
			// Its rest frames coincide at the button's current pose, so keep that offset relative to the connected body.
			bool coincident = slider && data.Anchor.LengthSquared < 1e-8f
				&& data.ConnectedAnchor is { } connected && connected.LengthSquared < 1e-8f;
			if ( coincident )
				joint.Body = new GameObject( true, "Joint" ) { Parent = other, WorldTransform = go.WorldTransform };
			else
				joint.Body = End( other, otherNode, data.ConnectedAnchor ?? data.Anchor );
		}
	}

	/// <summary>Approximate a rigidbody's largest principal moment of inertia, for Unity spring drive conversion.</summary>
	static float EstimateAngularInertia( SceneNode node )
	{
		if ( node.Body is not { Mass: > 0 } body ) return 1;
		var min = new Vector3( float.MaxValue );
		var max = new Vector3( float.MinValue );
		bool any = false;
		foreach ( var component in node.Components )
		{
			if ( !ColliderData.Is( component.Class ) || new ColliderData( component ) is not { IsSolid: true } shape ) continue;
			if ( shape.Type == ClassId.MeshCollider ) continue;
			var half = shape.Type switch
			{
				ClassId.BoxCollider => shape.Size * 0.5f,
				ClassId.SphereCollider => new Vector3( shape.Radius ),
				ClassId.CapsuleCollider => shape.Axis switch
				{
					0 => new Vector3( shape.Height * 0.5f, shape.Radius, shape.Radius ),
					2 => new Vector3( shape.Radius, shape.Radius, shape.Height * 0.5f ),
					_ => new Vector3( shape.Radius, shape.Height * 0.5f, shape.Radius )
				},
				_ => default
			};
			any = true;
			min = Vector3.Min( min, shape.Center - half );
			max = Vector3.Max( max, shape.Center + half );
		}
		if ( !any ) return Math.Max( body.Mass * 0.25f, 0.01f );
		var size = max - min;
		float mass = body.Mass;
		float inertiaX = mass / 12 * (size.y * size.y + size.z * size.z);
		float inertiaY = mass / 12 * (size.x * size.x + size.z * size.z);
		float inertiaZ = mass / 12 * (size.x * size.x + size.y * size.y);
		return Math.Max( MathF.Max( inertiaX, MathF.Max( inertiaY, inertiaZ ) ), 0.01f );
	}

	static float ReducedInertia( float a, float b ) => a * b / (a + b);

	static GameObject Place( SceneNode node, GameObject parent, string name, Vector3 offset = default )
	{
		node.World.TryDecompose( out var transform );
		return new( true, name )
		{
			Parent = parent,
			WorldTransform = new( node.World.Transform( Space.Position( offset ) ), transform.Rotation )
		};
	}

	/// <summary>Makes lights as strong as Unity's, which have their intensity at a distance of one meter.</summary>
	const float Attenuation = 10000 / (Space.Scale * Space.Scale);

	void AddLight( SceneNode node, LightData data, GameObject owner )
	{
		// Baked lights are only in lightmaps, so they do nothing by themselves.
		if ( !data.IsEnabled || data.IsBaked && !Host.UseBakedLights ) return;
		var go = Place( node, owner, node.Name );
		var color = data.Color.ToLinear();
		var linear = new Color( color.x, color.y, color.z ) * (data.Intensity * Host.MapLightScale);
		Light light;
		switch ( data.Type )
		{
			case LightData.Directional:
				light = go.AddComponent<DirectionalLight>();
				break;
			case LightData.Spot:
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = data.Range * Space.Scale;
				spot.Attenuation = Attenuation;
				spot.ConeOuter = data.SpotAngle / 2;
				spot.ConeInner = data.InnerSpotAngle / 2;
				light = spot;
				break;
			default:
				var point = go.AddComponent<PointLight>();
				point.Radius = data.Range * Space.Scale;
				point.Attenuation = Attenuation;
				light = point;
				break;
		}
		light.LightColor = linear;
		light.Shadows = data.HasShadows;
	}

	void AddSound( SceneNode node, AudioSourceData data, GameObject owner )
	{
		if ( !data.IsEnabled || !data.PlayOnAwake || !data.Loop || data.Mute || data.Volume <= 0 ) return;
		if ( Host.PathOf( data.Clip ) is not { } path || SoundFile.Load( path ) is not { } file ) return;

		var sound = Place( node, owner, node.Name ).AddComponent<SoundPointComponent>();
		sound.SoundEvent = new()
		{
			Sounds = [file],
			Volume = data.Volume,
			Pitch = data.Pitch,
			Distance = data.MaxDistance * Space.Scale,
			EmbeddedResource = new() { ResourceCompiler = "embed" }
		};
		sound.Repeat = true;
		sound.MinRepeatTime = sound.MaxRepeatTime = 0;
	}

	void AddProbe( SceneNode node, ReflectionProbeData data )
	{
		if ( !data.IsEnabled || Host.LoadTexture( data.Texture ) is not { } texture ) return;
		// Probes face along the world's axes whichever way their object does. In Unity those are mirrored, hence the negative scale.
		var go = new GameObject( true, node.Name )
		{
			WorldTransform = new( node.World.Transform( Vector3.Zero ), Rotation.LookAt( Vector3.Left, Vector3.Backward ), -1 )
		};
		var probe = go.AddComponent<EnvmapProbe>( false );
		probe.Mode = EnvmapProbe.EnvmapProbeMode.CustomTexture;
		probe.Texture = texture;
		probe.TintColor = Color.White * data.Intensity;
		probe.Projection = data.HasParallax ? SceneCubemap.ProjectionMode.Box : SceneCubemap.ProjectionMode.Sphere;
		probe.Bounds = BBox.FromPositionAndSize( data.Center * Space.Scale, data.Size * Space.Scale );
		probe.Feathering = Math.Max( data.BlendDistance * Space.Scale, 1 );
		probe.Priority = data.Importance;
		probe.Enabled = true;
	}

	static void AddSpawn( SceneNode node )
	{
		var go = Place( node, null, "Spawn" );
		go.WorldRotation = Rotation.FromYaw( go.WorldRotation.Yaw() );
		go.AddComponent<SpawnPoint>();
	}

	void BuildEnvironment( RenderSettingsData settings )
	{
		var sky = new GameObject( true, "Sky" );
		if ( Host.LoadMaterial( settings.Skybox ) is { } material )
		{
			var box = sky.AddComponent<SkyBox2D>();
			box.SkyMaterial = material;
			box.SkyIndirectLighting = false;
		}

		Host.ConfigureSky( sky, settings );
		var ambient = Host.MapAmbient( settings );
		sky.AddComponent<AmbientLight>().Color = new( ambient.x, ambient.y, ambient.z );

		if ( !settings.HasFog || !settings.IsLinearFog ) return;
		// This fog fades out below its object's height, so it's placed above everything.
		var go = new GameObject( true, "Fog" ) { WorldPosition = Vector3.Up * 1000000 };
#pragma warning disable CS0618 // The fog that replaces it can't end at a distance.
		var fog = go.AddComponent<GradientFog>();
#pragma warning restore CS0618
		fog.Height = 1000000;
		fog.Color = settings.FogColor.ToLinear();
		fog.StartDistance = settings.FogStart * Space.Scale;
		fog.EndDistance = settings.FogEnd * Space.Scale;
	}
}
