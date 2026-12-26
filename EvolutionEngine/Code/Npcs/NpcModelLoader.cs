using System;
using EvolutionEngine.Formats;
using Float3 = System.Numerics.Vector3;

namespace EvolutionEngine;

/// <summary>What an enemy's component has to know about its animations and shape, in the engine's units.</summary>
/// <param name="Speeds">How fast each animation moves the enemy.</param>
internal sealed record NpcModelInfo( NpcBlueprint Blueprint, Dictionary<string, float> Durations, Dictionary<string, float> Speeds, float Height, float EyeHeight );

/// <summary>Builds the model of an enemy from its body, equipment, weapon and animations.</summary>
internal sealed class NpcModelLoader( NpcDefinition definition ) : ResourceLoader<WarframeMount>
{
	public const string MuzzleAttachment = "muzzle";

	/// <summary>Whether it can be spawned as a ragdoll. Vehicles use this loader too, and those cannot.</summary>
	public bool HasRagdoll { get; init; }

	/// <summary>Set once the model is loaded.</summary>
	public NpcModelInfo Info { get; private set; }

	/// <summary>A model does not keep its materials alive. Without this they lose their textures when a scene loads.</summary>
	Material[] _materials;

	protected override object Load()
	{
		var blueprint = NpcBlueprint.Read( Host.PackagesBin, definition );
		var rig = new NpcRig( blueprint, x => (Host.ModelHeaders.Read( x ), Host.ModelBodies.Read( x ), Host.ModelDetails.Read( x )) );
		var builder = Model.Builder.WithName( Path );
		for ( int i = 0; i < rig.Bones.Count; i++ )
		{
			// Models with meshes have their bones in model space.
			var bind = ToTransform( rig.BindPose[i] );
			builder.AddBone( rig.Bones[i].Name, bind.Position, bind.Rotation, rig.Bones[i].Parent < 0 ? null : rig.Bones[rig.Bones[i].Parent].Name );
		}
		if ( rig.Muzzle is { } muzzle )
		{
			var place = ToTransform( muzzle.Place );
			builder.AddAttachment( MuzzleAttachment, place.Position, place.Rotation, rig.Bones[muzzle.Bone].Name );
		}

		AddMeshes( builder, rig );
		AddHitboxes( builder, rig, blueprint );
		if ( HasRagdoll ) NpcRagdoll.Add( builder, rig, blueprint.WeaponPiece, definition.IsRobot );
		Info = AddAnimations( builder, rig, blueprint );
		return builder.Create();
	}

	protected override void Shutdown()
	{
		_materials = null;
		Info = null;
		base.Shutdown();
	}

	void AddMeshes( ModelBuilder builder, NpcRig rig )
	{
		var materials = new Dictionary<string, Material>();
		foreach ( var part in rig.Parts )
		{
			var key = part.Material ?? "";
			if ( !materials.TryGetValue( key, out var material ) ) materials[key] = material = ModelLoader.LoadMaterial( Host, "/", part.Material );
			// All pieces switch detail together, so each one needs every level.
			for ( int lod = 0; lod < ModelData.LodCount; lod++ )
			{
				var (source, indices) = part.ReadLod( lod );
				if ( indices.Count == 0 ) continue;
				var vertices = source.Select( ToVertex ).ToList();
				AddMesh( builder, material, vertices, indices, lod );
			}
		}
		_materials = materials.Values.ToArray();
	}

	/// <param name="indices">In the game's winding.</param>
	internal static BBox AddMesh( ModelBuilder builder, Material material, List<SkinVertex> vertices, List<int> indices, int lod )
	{
		// Changing handedness reverses the winding.
		for ( int i = 0; i + 3 <= indices.Count; i += 3 ) (indices[i], indices[i + 2]) = (indices[i + 2], indices[i]);
		var bounds = BBox.FromPoints( vertices.Select( x => x.Position ) );
		var mesh = new Mesh( material ) { Bounds = bounds };
		mesh.CreateVertexBuffer( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		builder.AddMesh( mesh, lod );
		return bounds;
	}

	/// <summary>A box around the vertices that follow each bone. Fingers and the like are too small to matter.</summary>
	static void AddHitboxes( ModelBuilder builder, NpcRig rig, NpcBlueprint blueprint )
	{
		var (min, max) = rig.Measure( [rig.BindPose] );
		// The whole of a small enemy would be too small by the measure of a large one.
		float smallest = Math.Clamp( (max.Y - min.Y) * ModelLoader.InchesPerMeter * 0.04f, 1, 3 );
		var set = builder.AddHitboxSet( "default" );
		foreach ( var (bone, isHead, points) in rig.HitboxPoints( blueprint.WeaponPiece ) )
		{
			var bind = ToTransform( rig.BindPose[bone] );
			var box = BBox.FromPoints( points.Select( x => bind.PointToLocal( ModelLoader.ToWorld( ToVector( x ) ) * ModelLoader.InchesPerMeter ) ) );
			if ( new[] { box.Size.x, box.Size.y, box.Size.z }.Order().ElementAt( 1 ) < smallest ) continue;
			var hitbox = set.AddBox( isHead ? "head" : rig.Bones[bone].Name, rig.Bones[bone].Name, box );
			if ( isHead ) hitbox.AddTag( "head" );
		}
	}

	NpcModelInfo AddAnimations( ModelBuilder builder, NpcRig rig, NpcBlueprint blueprint )
	{
		var clips = definition.Clips().Select( x => (x.Name, x.Loops, Data: AnimationData.Read( Host.ModelHeaders.Read( x.Path ), Host.ModelBodies.Read( x.Path ) )) ).ToList();
		// Attacks can leave the legs alone, which then stand like they do in between.
		var stance = clips.First( x => x.Name == "combat" ).Data;
		var rest = rig.Sample( stance, rig.MatchTracks( stance ), 0, true, true );
		var standing = rig.ToModelSpace( rest );

		var durations = new Dictionary<string, float>();
		var speeds = new Dictionary<string, float>();
		var sampled = new List<RigPose[]>();
		var frame = new Transform[rig.Bones.Count];
		foreach ( var (name, loops, data) in clips )
		{
			var tracks = rig.MatchTracks( data );
			// The dead fall where the animation takes them. The others are moved by the navigation.
			bool inPlace = !name.StartsWith( "death", StringComparison.Ordinal );
			var output = builder.AddAnimation( name, AnimationData.FrameRate ).WithLooping( loops );
			for ( int i = 0; i < data.FrameCount; i++ )
			{
				var pose = rig.Sample( data, tracks, i, inPlace, loops, rest );
				for ( int bone = 0; bone < frame.Length; bone++ ) frame[bone] = ToTransform( pose[bone] );
				output.AddFrame( frame.AsSpan() );
				if ( i % 15 == 0 || i == data.FrameCount - 1 ) sampled.Add( rig.ToModelSpace( pose ) );
			}
			durations[name] = data.Duration;
			speeds[name] = data.Duration > 0 ? ToVector( new( data.RootMotion.x, 0, data.RootMotion.z ) ).Length / data.Duration * blueprint.Scale * ModelLoader.InchesPerMeter : 0;
		}

		var (min, max) = rig.Measure( sampled );
		builder.WithViewBounds( BBox.FromPoints( [ModelLoader.ToWorld( ToVector( min ) ) * ModelLoader.InchesPerMeter, ModelLoader.ToWorld( ToVector( max ) ) * ModelLoader.InchesPerMeter] ) );
		float height = rig.Measure( [standing] ).Max.Y;
		return new( blueprint, durations, speeds, height * ModelLoader.InchesPerMeter, standing[rig.Head].Position.Y * ModelLoader.InchesPerMeter );
	}

	internal static SkinVertex ToVertex( RigVertex source ) => new()
	{
		Position = ModelLoader.ToWorld( ToVector( source.Position ) ) * ModelLoader.InchesPerMeter,
		Normal = ModelLoader.ToWorld( ToVector( source.Normal ) ),
		Tangent = new Vector4( ModelLoader.ToWorld( ToVector( source.Tangent ) ), source.BitangentSign ),
		TexCoord = new Vector2( source.U, source.V ),
		BlendIndices = new Color32( source.Bone0, source.Bone1, source.Bone2, source.Bone3 ),
		BlendWeights = new Color32( source.Weight0, source.Weight1, source.Weight2, source.Weight3 )
	};

	static Vector3 ToVector( Float3 v ) => new( v.X, v.Y, v.Z );

	internal static Vector3 ToWorld( Float3 v ) => ModelLoader.ToWorld( ToVector( v ) ) * ModelLoader.InchesPerMeter;

	/// <summary>Changing handedness reverses the direction that rotations turn in.</summary>
	internal static Transform ToTransform( RigPose pose ) => new( ModelLoader.ToWorld( ToVector( pose.Position ) ) * ModelLoader.InchesPerMeter,
		new Rotation( -pose.Rotation.Z, pose.Rotation.X, -pose.Rotation.Y, pose.Rotation.W ) );
}
