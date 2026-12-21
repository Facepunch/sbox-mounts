using System;
using System.Collections.Generic;
using System.Linq;
using DeadRising.Formats.Export;
using DeadRising.Formats.Models;
using Sandbox;
using Sandbox.Animation;
using Sandbox.Mounting;

namespace DeadRising.Mount;

/// <summary>A skinned vertex: up to four bones by index in the model's bone list, with weights out of 255.</summary>
struct SkinVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord] public Vector2 Uv;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;
}

/// <summary>
/// One look of a zombie kit as a skinned model on the kit's skeleton, with its standing idle beside it:
/// <c>skeleton.skel</c>, <c>idle.anim</c> and the looping <c>idle.ag</c> are children of the model's path.
/// </summary>
sealed class ZombieModelLoader : SafeLoader
{
	/// <summary>MT Framework motions are keyed at 60 frames a second (not stored in the file; RevilLib assumes the same).</summary>
	public const float FrameRate = 60;
	public const string Graph = "zombie.ag";
	/// <summary>The graph's switch between the standing idle (false) and the shamble (true).</summary>
	public const string Walking = "walking";
	const string SkeletonName = "skeleton.skel", IdleName = "idle.anim", WalkName = "walk.anim";

	/// <summary>A look number that draws the whole model, for a person with no kit (a survivor).</summary>
	public const int WholeModel = -1;

	readonly string file;
	readonly int look;

	public ZombieModelLoader( string file, int look )
	{
		this.file = file;
		this.look = look;
	}

	internal static string BoneName( ModBone b ) => $"bone{b.Id:D2}";

	protected override ResourceLoader ResolveChild( string name, out ResourceType type )
	{
		if ( name.Equals( SkeletonName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationSkeleton;
			return new Child( Kind.Skeleton );
		}
		if ( name.Equals( IdleName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationClip;
			return new Child( Kind.Idle );
		}
		if ( name.Equals( WalkName, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationClip;
			return new Child( Kind.Walk );
		}
		if ( name.Equals( Graph, StringComparison.OrdinalIgnoreCase ) )
		{
			type = ResourceType.AnimationGraph;
			return new Child( Kind.Graph );
		}
		type = default;
		return null;
	}

	protected override object Build()
	{
		var mod = Host.Mod( file );
		var g = Host.Geometry( file );
		var kit = look == WholeModel ? null : Host.Kit( file );
		if ( mod is null || g is null || (kit is null && look != WholeModel) || mod.Bones.Count == 0 ) return null;
		var index = Pose.IndexById( mod.Bones );
		var idle = Host.Idle( file );
		// Posed by the idle, the model stands on its feet instead of hanging from its hips: bound both poses.
		var posed = idle is null ? null : Pose.Skinning( mod.Bones, Pose.World( mod.Bones, Pose.Local( idle, mod.Bones, 0 ) ) );

		var builder = Model.Builder.WithName( Path );
		int drawn = 0;
		// In the maintenance tunnels almost two thousand models can share
		// a view. Submit one skinned mesh per material, across costume slots.
		foreach ( var batch in ZombieKits.SkinBatches( g.Parts, kit, look ) )
		{
			var first = g.Parts[batch.Parts[0]];
			var material = Host.MaterialFor( mod, file, first.MaterialIndex, first.HasUv2 );
			if ( material is null ) continue;
			var verts = new SkinVertex[batch.VertexCount];
			var bounds = BBox.FromPositionAndSize( ModelLoader.V( first.Vertices[0].Position ), 0 );
			int offset = 0;
			foreach ( var p in batch.Parts )
			{
				var part = g.Parts[p];
				var source = mod.Meshes[p].Vertices;
				for ( int i = 0; i < part.Vertices.Length; i++ )
				{
					var v = part.Vertices[i];
					int k = i * 4;
					verts[offset + i] = new SkinVertex
					{
						Position = ModelLoader.V( v.Position ),
						Normal = ModelLoader.V( v.Normal ),
						Tangent = new Vector4( 1, 0, 0, 1 ),
						Uv = new Vector2( v.Uv.X, v.Uv.Y ),
						Color = Color32.White,
						Bones = new Color32( Bone( source, k ), Bone( source, k + 1 ), Bone( source, k + 2 ), Bone( source, k + 3 ) ),
						Weights = new Color32( source.BoneWeights[k], source.BoneWeights[k + 1], source.BoneWeights[k + 2], source.BoneWeights[k + 3] ),
					};
					bounds = bounds.AddPoint( verts[offset + i].Position );
					if ( posed is not null ) bounds = bounds.AddPoint( ModelLoader.V( CoordinateSystem.MtToSbox( Pose.Skin( posed, source, i ) ) ) );
				}
				offset += part.Vertices.Length;
			}
			var mesh = new Sandbox.Mesh( material ) { Bounds = bounds };
			mesh.CreateVertexBuffer<SkinVertex>( verts.Length, verts );
			mesh.CreateIndexBuffer( batch.Indices.Length, batch.Indices.AsSpan() );
			builder.AddMesh( mesh );
			drawn++;
		}
		if ( drawn == 0 )
		{
			Log.Warning( $"{Path}: the look wears no parts" );
			return null;
		}

		foreach ( var b in mod.Bones )
		{
			var (position, rotation) = Bind( b );
			builder.AddBone( BoneName( b ), position, rotation, b.Parent < 0 ? null : BoneName( mod.Bones[b.Parent] ) );
		}
		return builder.Create();

		byte Bone( VertexStream s, int k ) => s.BoneWeights[k] == 0 ? (byte)0 : (byte)Math.Max( 0, index[s.BoneIndices[k]] );
	}

	/// <summary>The bone's bind place in the model, from the inverse of its inverse bind matrix.</summary>
	static (Vector3 Position, Rotation Rotation) Bind( ModBone b )
	{
		System.Numerics.Matrix4x4.Invert( b.InverseBind, out var world );
		System.Numerics.Matrix4x4.Decompose( world, out _, out var q, out var t );
		return (ModelLoader.V( CoordinateSystem.MtToSbox( t ) ), Turn( q ));
	}

	/// <summary>A game-space turn in s&box space: the axis moves as positions do (z, x, y); the angle stays.</summary>
	internal static Rotation Turn( System.Numerics.Quaternion q ) => new( q.Z, q.X, q.Y, q.W );

	enum Kind { Skeleton, Idle, Walk, Graph }

	sealed class Child : SafeLoader
	{
		readonly Kind kind;

		public Child( Kind kind ) => this.kind = kind;

		protected override object Build()
		{
			var parent = (ZombieModelLoader)Parent;
			switch ( kind )
			{
				case Kind.Skeleton:
				{
					if ( Model.Load( parent.Path ) is not { IsError: false } model ) return null;
					var rig = new SkeletonBuilder();
					foreach ( var bone in model.Bones.AllBones )
					{
						var bind = bone.LocalTransform;
						var local = bone.Parent is { } up ? up.LocalTransform.ToLocal( bind ) : bind;
						rig.AddBone( bone.Name, local, bone.Parent?.Name );
					}
					return rig.Create( Path );
				}
				case Kind.Idle or Kind.Walk:
				{
					var mod = Host.Mod( parent.file );
					var idle = kind == Kind.Idle ? Host.Idle( parent.file ) : Host.Walk( parent.file );
					var skeleton = Skeleton.Load( $"{parent.Path}/{SkeletonName}" );
					if ( mod is null || idle is null || skeleton is null ) return null;
					var byName = new Dictionary<string, int>( StringComparer.Ordinal );
					for ( int i = 0; i < mod.Bones.Count; i++ ) byName[BoneName( mod.Bones[i] )] = i;
					var clip = new ClipBuilder { Skeleton = skeleton, FrameRate = FrameRate };
					var frame = new Transform[skeleton.Bones.Count];
					for ( int f = 0; f < idle.FrameCount; f++ )
					{
						var local = Pose.Local( idle, mod.Bones, f );
						foreach ( var bone in skeleton.Bones )
						{
							if ( !byName.TryGetValue( bone.Name, out int i ) ) { frame[bone.Index] = bone.LocalTransform; continue; }
							frame[bone.Index] = new Transform( ModelLoader.V( CoordinateSystem.MtToSbox( local[i].Position ) ), Turn( local[i].Rotation ) );
						}
						clip.AddFrame( frame );
					}
					return clip.Create( Path );
				}
				default:
				{
					var idle = Clip.Load( $"{parent.Path}/{IdleName}" );
					if ( idle is null ) return null;
					// A survivor has no walk: don't ask the engine for a clip that isn't there.
					var walk = Host.Walk( parent.file ) is null ? null : Clip.Load( $"{parent.Path}/{WalkName}" );
					var graph = new GraphBuilder().WithSkeleton( idle.Skeleton );
					var walking = graph.BoolParameter( Walking );   // parameters come before any node
					var stand = graph.Clip( idle, new() { Looping = true, SampleRootMotion = false } );
					var machine = graph.StateMachine();
					var standing = machine.AddState( stand );
					if ( walk is null ) return graph.Create( machine.Build(), Path );   // stands in place: better than no idle
					var moving = machine.AddState( graph.Clip( walk, new() { Looping = true, SampleRootMotion = false } ) );
					var blend = new GraphBuilder.TransitionSettings { Duration = 0.4f };
					machine.AddTransition( standing, moving, walking, blend );
					machine.AddTransition( moving, standing, graph.Not( walking ), blend );
					return graph.Create( machine.Build(), Path );
				}
			}
		}
	}
}

/// <summary>
/// Keeps a zombie's idle playing, in the editor too, at its own speed. The renderer's own switches for those aren't
/// kept when the scene is saved and loaded, so without this the editor would show every zombie in its bind pose,
/// hanging from its hips half under the floor, and the crowd would sway in step.
/// </summary>
public sealed class ZombieIdle : Component, Component.ExecuteInEditor
{
	[Property] public float Rate { get; set; } = 1;

	protected override void OnEnabled()
	{
		if ( GetComponent<SkinnedModelRenderer>() is not { } r ) return;
		r.PlayAnimationsInEditorScene = true;
		r.PlaybackRate = Rate;
	}
}
