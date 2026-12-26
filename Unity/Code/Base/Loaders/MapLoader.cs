using System.Numerics;

namespace Unity;

/// <summary>A level, or one room prefab within a file, lit by <paramref name="environment"/> when it has no settings of its own.</summary>
internal sealed partial class MapLoader( SerializedFile level, string title, ObjectRef room = default, SerializedFile environment = null ) : SceneLoader<GameMount>
{
	public override string Title => title;

	readonly Dictionary<ObjectRef, MeshData> meshes = [];
	readonly Dictionary<(ObjectRef Mesh, int Surface), StaticGeometry.Part> parts = [];
	readonly Dictionary<ObjectRef, float?> lifts = [];
	readonly Dictionary<ObjectRef, MaterialData> animated = [];
	readonly Dictionary<ObjectRef, SceneNode> boneNodes = [];
	readonly List<(SceneNode Node, ObjectRef Script, GameObject Owner)> scripts = [];

	/// <summary>How far a material's surfaces are raised off what they lie on: decal meshes a little, so they don't fight it
	/// for depth. Null for decal meshes that don't change colour, which can't be shown.</summary>
	float? Lift( ObjectRef material )
	{
		if ( lifts.TryGetValue( material, out var lift ) ) return lift;
		var data = material.IsNull ? null : new MaterialData( material.Open() );
		return lifts[material] = data is not { IsDecal: true } ? 0 : data.Float( "_AffectAlbedo", 1 ) == 0 ? null : 0.1f;
	}

	/// <summary>The material's data if it moves its vertices by animation textures, else null.</summary>
	MaterialData Animated( ObjectRef material )
	{
		if ( animated.TryGetValue( material, out var data ) ) return data;
		data = material.IsNull ? null : new MaterialData( material.Open() );
		return animated[material] = data is not null && VertexAnimation.Is( data ) ? data : null;
	}
	readonly Dictionary<ObjectRef, GameObject> bodies = [];
	readonly Dictionary<ObjectRef, Matrix4x4> batches = [];
	List<Model> models = [];
	PhysicsGroupDescription physics;
	DecalBuilder decals;

	protected override void BuildScene()
	{
		using var scan = level.Scan();
		try
		{
			var geometry = new StaticGeometry();
			decals = new( Host );
			var roots = room.IsNull ? SceneNode.Roots( level ).Where( Host.IsShown ).ToList() : [new SceneNode( room )];
			foreach ( var root in roots )
				FindNearPlanes( root );
			foreach ( var root in roots )
				Visit( root, null, geometry, ModelSource.LowerLods( root ) );
			if ( !room.IsNull ) AddAmbience( roots[0] );
			// Scripts come last, so the sounds and objects they work on below them are there.
			foreach ( var (node, script, owner) in scripts )
				Host.AddScript( node, ScriptData.Read( script ), () => Place( node, owner, node.Name ), soundPoints );
			// Joints only connect bodies that were placed, so a room ignores the rest of its file's.
			foreach ( var joint in level.All( ClassId.ConfigurableJoint ) ) AddJoint( joint.Open().Reference(), JointData.Read( joint ) );

			var world = new GameObject( true, "World" );
			var probes = BuildProbes();
			models = geometry.Build( world, Path, bounds => probes.FirstOrDefault( p => p.Bounds.Contains( bounds.Center ) ).Handshake );
			physics = geometry.CreatePhysics( Path );
			if ( physics is not null )
			{
				var collider = world.AddComponent<PhysicsCollider>();
				collider.Physics = physics;
				collider.Static = true;
			}
			var settings = level.All( ClassId.RenderSettings ).Concat( environment?.All( ClassId.RenderSettings ) ?? [] ).FirstOrDefault();
			if ( !settings.IsNull ) BuildEnvironment( new( settings ) );
		}
		finally
		{
			decals = null;
			Host.ReleaseDecalImages();
			meshes.Clear();
			parts.Clear();
			lifts.Clear();
			boneNodes.Clear();
			soundPoints.Clear();
			scripts.Clear();
			bodies.Clear();
			batches.Clear();
			nearPlanes.Clear();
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
		var placement = Host.ModelFor( node.Object );
		if ( placement is not null && Host.SkipPlacement( placement.Path ) ) return;
		if ( placement is not null && ModelSource.IsSeparate( node ) && Model.Load( placement.Path ) is { IsError: false } model )
		{
			owner = PlaceModel( node, placement, model );
		}
		else if ( owner is null )
		{
			AddStatic( node, geometry, lowerLods );
		}

		foreach ( var component in node.Components )
		{
			switch ( component.Class )
			{
				case ClassId.Light:
					AddLight( node, LightData.Read( component ).For( node ), owner );
					break;
				case ClassId.AudioSource: AddSound( node, component, owner ); break;
				case ClassId.ParticleSystem: AddParticles( node, component, owner ); break;
				case ClassId.ReflectionProbe: AddProbe( node, ReflectionProbeData.Read( component ).For( node ) ); break;
				case ClassId.MonoBehaviour: AddBehaviour( node, component, owner ); break;
			}
		}
		if ( Host.IsPlayerStart( node ) ) AddSpawn( node );
		foreach ( var (center, size, color) in Host.FillersAt( node ) ) AddFiller( node, center, size, color );
		foreach ( var prefab in Host.SpawnedAt( node ) )
		{
			// Spawn points are often scaled to show their size in the editor; what's spawned there isn't.
			node.World.TryDecompose( out var at );
			var spawned = new SceneNode( prefab, at.Position, at.Rotation );
			if ( Host.IsShown( spawned ) ) Visit( spawned, owner, geometry, ModelSource.LowerLods( spawned ) );
		}

		foreach ( var child in node.Children )
			if ( Host.IsShown( child ) ) Visit( child, owner, geometry, lowerLods );
	}

	/// <summary>Decal projectors and text are drawn here; other scripts are left to the game's mount, once the level is built.</summary>
	void AddBehaviour( SceneNode node, ObjectRef component, GameObject owner )
	{
		var script = ScriptData.Read( component );
		if ( DecalData.IsProjector( script.Script ) )
			decals.Add( node, DecalData.Read( script.Fields ), owner );
		else if ( script.Name == TextData.Script && TextData.Read( script.Fields ) is { } text )
			AddText( node, text, owner );
		else
			scripts.Add( (node, component, owner) );
	}

	void AddStatic( SceneNode node, StaticGeometry geometry, HashSet<ObjectRef> lowerLods )
	{
		foreach ( var part in ModelSource.PartsOf( Host, node ) )
		{
			var renderer = part.Renderer;
			if ( lowerLods.Contains( renderer.Self ) ) continue;
			var matrix = node.World;
			if ( renderer.IsBatched && !batches.TryGetValue( renderer.BatchRoot, out matrix ) )
				batches[renderer.BatchRoot] = matrix = renderer.BatchRoot.IsNull ? Matrix4x4.Identity : SceneNode.Read( renderer.BatchRoot.Open().Reference() ).World;
			var mesh = Mesh( part.Mesh );
			// A skinned mesh, such as a body left lying in a room, is posed by its bones, not by where its renderer is, and its
		// face by its blend shapes' weights.
			if ( !renderer.IsBatched && Palette( node, renderer, mesh ) is { } palette )
			{
				for ( int i = 0; i < Math.Min( renderer.Materials.Length, mesh.SubMeshes.Length ); i++ )
				{
					if ( Lift( renderer.Materials[i] ) is not { } skinLift ) continue;
					var vertices = Geometry.SkinnedVertices( mesh, mesh.SubMeshes[i], palette, renderer.BlendShapeWeights );
					var posed = new StaticGeometry.Part( vertices, Geometry.Indices( mesh, mesh.SubMeshes[i], Matrix4x4.Identity ), BBox.FromPoints( vertices.Select( v => v.Position ) ) );
					geometry.Add( posed, Transform.Zero, Host.LoadMaterial( renderer.Materials[i] ), renderer.CastsShadows && skinLift == 0 );
				}
				continue;
			}
			int available = renderer.IsBatched ? renderer.SubMeshCount : mesh.SubMeshes.Length;
			for ( int i = 0; i < Math.Min( renderer.Materials.Length, available ); i++ )
			{
				if ( Lift( renderer.Materials[i] ) is not { } lift ) continue;
				if ( Animated( renderer.Materials[i] ) is { } animation )
				{
					AddAnimated( geometry, mesh, renderer.FirstSubMesh + i, matrix, animation, Host.LoadMaterial( renderer.Materials[i] ), renderer.CastsShadows, node.Name );
					continue;
				}
				// Decals cast no shadows of their own.
				AddPart( geometry, part.Mesh, mesh, renderer.FirstSubMesh + i, matrix, Host.LoadMaterial( renderer.Materials[i] ), renderer.CastsShadows && lift == 0, lift );
			}
		}

		if ( Host.IsPassable( node ) ) return;
		foreach ( var component in node.Components )
			if ( ColliderData.Is( component.Class ) && new ColliderData( component ) is { IsSolid: true } shape )
				Geometry.AddShape( geometry.Body( Host.SurfaceName( shape.Surface ) ), Mesh( shape.Mesh ), shape, node.World, false );
	}

	/// <summary>Each bone's bind pose to where the bone is now, or null if the mesh isn't skinned to these bones.</summary>
	Matrix4x4[] Palette( SceneNode node, RendererData renderer, MeshData mesh )
	{
		var bones = renderer.Bones;
		if ( bones.Length == 0 || mesh.Skins is null || mesh.BindPoses.Length != bones.Length ) return null;
		// Bones are where the file puts them. A spawned prefab is somewhere else, so they move with its renderer.
		Matrix4x4.Invert( SceneNode.FromTransform( node.Components[0] ).World, out var unplaced );
		var moved = unplaced * node.World;
		var palette = new Matrix4x4[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			if ( bones[i].IsNull ) return null;
			if ( !boneNodes.TryGetValue( bones[i], out var bone ) ) boneNodes[bones[i]] = bone = SceneNode.FromTransform( bones[i] );
			palette[i] = mesh.BindPoses[i] * bone.World * moved;
		}
		return palette;
	}

	void AddPart( StaticGeometry geometry, ObjectRef asset, MeshData mesh, int surface, Matrix4x4 matrix, Material material, bool shadows, float lift )
	{
		if ( surface >= mesh.SubMeshes.Length ) return;
		StaticGeometry.Part Convert( Matrix4x4 place )
		{
			var vertices = Geometry.Vertices( mesh, mesh.SubMeshes[surface], place );
			if ( lift != 0 )
				for ( int i = 0; i < vertices.Length; i++ ) vertices[i].Position += vertices[i].Normal.Normal * lift;
			return new( vertices, Geometry.Indices( mesh, mesh.SubMeshes[surface], place ), BBox.FromPoints( vertices.Select( v => v.Position ) ) );
		}

		// Objects that are sheared by their parents can't be placed with a scale, and lifted ones are lifted in world units,
		// so they get their own vertices.
		if ( lift != 0 || !matrix.TryDecompose( out var transform ) )
		{
			var own = Convert( matrix );
			geometry.Add( own, Transform.Zero, material, shadows && !InsideNearPlane( own.Bounds ) );
			return;
		}
		if ( !parts.TryGetValue( (asset, surface), out var part ) ) parts[(asset, surface)] = part = Convert( Matrix4x4.Identity );
		geometry.Add( part, transform, material, shadows && !InsideNearPlane( part.Bounds.Transform( transform ) ) );
	}

	/// <summary>A mesh moved by animation textures gets its own vertices, which carry where to read them, and its own material.</summary>
	void AddAnimated( StaticGeometry geometry, MeshData mesh, int surface, Matrix4x4 matrix, MaterialData data, Material material, bool shadows, string name )
	{
		if ( surface >= mesh.SubMeshes.Length || material is null ) return;
		var vertices = Geometry.Vertices( mesh, mesh.SubMeshes[surface], matrix );
		VertexAnimation.PackLookups( mesh, mesh.SubMeshes[surface], vertices );
		var part = new StaticGeometry.Part( vertices, Geometry.Indices( mesh, mesh.SubMeshes[surface], matrix ), BBox.FromPoints( vertices.Select( v => v.Position ) ) );
		geometry.Add( part, Transform.Zero, VertexAnimation.Place( Host.Data, data, material, matrix, name ), shadows );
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
				go.AddComponent<Rigidbody>();
			}
			bodies[node.Object] = go;
		}
		go.Enabled = true;
		return go;
	}

	void AddJoint( ObjectRef obj, JointData data )
	{
		if ( !bodies.TryGetValue( obj, out var body ) ) return;
		var node = SceneNode.Read( obj );
		var other = data.Body.IsNull ? null : bodies.GetValueOrDefault( data.Body.Open().Reference() );
		var axis = Geometry.Direction( node.World, Space.Direction( data.Axis ) );
		GameObject End( GameObject parent )
		{
			var end = Place( node, parent, "Joint", data.Anchor );
			// Ball joints twist around their Z axis.
			end.WorldRotation = Rotation.FromToRotation( Vector3.Up, axis );
			return end;
		}

		var go = End( body );
		Joint joint;
		if ( data is { Twist: { x: 0, y: 0 }, Swing: 0 } )
			joint = go.AddComponent<FixedJoint>();
		else
		{
			var ball = go.AddComponent<BallJoint>();
			ball.TwistLimitEnabled = data.Twist is not null;
			// Turning is the other way around with Unity's left-handed axes.
			if ( data.Twist is { } twist ) ball.TwistLimit = new( -twist.y, -twist.x );
			ball.SwingLimitEnabled = data.Swing is not null;
			ball.SwingLimit = new( 0, data.Swing ?? 0 );
			joint = ball;
		}
		if ( other is not null ) joint.Body = End( other );
	}

	static GameObject Place( SceneNode node, GameObject parent, string name, Vector3 offset = default )
	{
		node.World.TryDecompose( out var transform );
		return new( true, name )
		{
			Parent = parent,
			WorldTransform = new( node.World.Transform( Space.Position( offset ) ), transform.Rotation )
		};
	}


	static void AddFiller( SceneNode node, Vector3 center, Vector3 size, Color color )
	{
		var go = Place( node, null, "Filler", center );
		var renderer = go.AddComponent<ModelRenderer>();
		renderer.Model = Model.Load( "models/dev/box.vmdl" );
		renderer.MaterialOverride = Material.Load( "materials/default.vmat" );
		renderer.Tint = color;
		go.WorldScale = Space.Size( size ) * Space.Scale / renderer.Model.Bounds.Size;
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
		sky.AddComponent<AmbientLight>().Color = Host.Ambient( settings, title );

		AddPostProcessing();
		if ( AddFog( sky ) ) return;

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
