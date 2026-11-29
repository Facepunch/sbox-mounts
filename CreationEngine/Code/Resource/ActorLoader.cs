using System.Runtime.InteropServices;
using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// An actor's animation, however the game stores those.
/// </summary>
/// <param name="Name">What it's played by.</param>
/// <param name="FrameRate">Frames in a second.</param>
/// <param name="Looping">Whether it starts over once it ends.</param>
/// <param name="Bones">The bone that each track moves, or null for those that don't move any.</param>
/// <param name="Frames">The bones in each frame, by track.</param>
public sealed record ActorAnimation( string Name, float FrameRate, bool Looping, string[] Bones, IEnumerable<BonePose[]> Frames );

/// <summary>
/// Builds an actor's model, along with its animations and ragdoll. Games find what it's made out of.
/// </summary>
public abstract class ActorLoader : ResourceLoader<CreationMount>
{
	[StructLayout( LayoutKind.Sequential )]
	struct SkinnedVertex
	{
		[VertexLayout.Position] public Vector3 Position;
		[VertexLayout.Normal] public Vector3 Normal;
		[VertexLayout.Tangent] public Vector4 Tangent;
		[VertexLayout.TexCoord] public Vector2 TexCoord;
		[VertexLayout.Color] public Color32 Color;
		[VertexLayout.BlendIndices] public Color32 BlendIndices;
		[VertexLayout.BlendWeight] public Color32 BlendWeights;
	}

	protected abstract NifSkeleton ReadSkeleton();

	/// <summary>Add whatever is seen of the actor.</summary>
	protected abstract void AddMeshes( ModelBuilder builder, NifSkeleton skeleton );

	protected abstract IEnumerable<ActorAnimation> ReadAnimations();

	protected override object Load()
	{
		var skeleton = ReadSkeleton();
		var bones = skeleton.Bones.Select( x => Host.Units.ToTransform( x.World ) ).ToArray();
		var builder = Model.Builder.WithName( Path );
		for ( int i = 0; i < bones.Length; i++ )
			builder.AddBone( skeleton.Bones[i].Name, bones[i].Position, bones[i].Rotation, skeleton.Bones[i].Parent < 0 ? null : skeleton.Bones[skeleton.Bones[i].Parent].Name );

		AddMeshes( builder, skeleton );
		AddAnimations( builder, skeleton, bones );
		AddRagdoll( builder, skeleton, bones );
		return builder.Create();
	}

	/// <summary>Add a shape that was read with the actor's skeleton.</summary>
	/// <param name="builder">What to add it to.</param>
	/// <param name="shape">The shape.</param>
	/// <param name="indices">Those of the shape's that are seen.</param>
	/// <param name="surface">What it looks like.</param>
	/// <param name="materials">The materials that have been created so far.</param>
	protected void AddShape( ModelBuilder builder, NifShape shape, int[] indices, SurfaceMaterial surface, Dictionary<SurfaceMaterial, Material> materials )
	{
		if ( indices.Length == 0 )
			return;

		if ( !materials.TryGetValue( surface, out var material ) )
			materials[surface] = material = Host.CreateMaterial( surface, $"{Path}_{materials.Count}" );

		var vertices = ModelLoader.BuildVertices( Host.Units, shape, surface ).Select( ( x, i ) => Skin( x, shape.Weights[i] ) ).ToArray();
		var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( vertices.Select( x => x.Position ) ) };
		mesh.CreateVertexBuffer<SkinnedVertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		builder.AddMesh( mesh );
	}

	static SkinnedVertex Skin( ModelLoader.Vertex vertex, (int Bone, float Weight)[] weights )
	{
		Span<byte> bones = [0, 0, 0, 0];
		Span<byte> amounts = [0, 0, 0, 0];
		int left = 255;
		int heaviest = 0;
		for ( int i = 0; i < weights.Length; i++ )
		{
			bones[i] = (byte)weights[i].Bone;
			amounts[i] = (byte)Math.Min( MathF.Round( weights[i].Weight * 255 ), left );
			left -= amounts[i];
			if ( amounts[i] > amounts[heaviest] ) heaviest = i;
		}
		amounts[heaviest] += (byte)left;

		return new SkinnedVertex
		{
			Position = vertex.Position,
			Normal = vertex.Normal,
			Tangent = vertex.Tangent,
			TexCoord = vertex.TexCoord,
			Color = vertex.Color,
			BlendIndices = new Color32( bones[0], bones[1], bones[2], bones[3] ),
			BlendWeights = new Color32( amounts[0], amounts[1], amounts[2], amounts[3] ),
		};
	}

	void AddAnimations( ModelBuilder builder, NifSkeleton skeleton, Transform[] bones )
	{
		var bind = bones.Select( ( x, i ) => skeleton.Bones[i].Parent < 0 ? x : bones[skeleton.Bones[i].Parent].ToLocal( x ) ).ToArray();

		foreach ( var animation in ReadAnimations() )
		{
			var tracks = animation.Bones.Select( x => x is null ? -1 : skeleton.IndexOf( x ) ).ToArray();
			var added = builder.AddAnimation( animation.Name, animation.FrameRate ).WithLooping( animation.Looping );
			foreach ( var frame in animation.Frames )
			{
				var pose = bind.ToArray();
				for ( int track = 0; track < frame.Length; track++ )
				{
					int bone = tracks[track];
					if ( bone < 0 )
						continue;

					var q = frame[track].Rotation;
					var local = new Transform( frame[track].Position * Host.Units.Scale, new Rotation( q.x, q.y, q.z, q.w ) );
					pose[bone] = skeleton.Bones[bone].Parent < 0 ? new Transform( Units.Facing * local.Position, Units.Facing * local.Rotation ) : local;
				}
				added.AddFrame( pose.AsSpan() );
			}
		}
	}

	void AddRagdoll( ModelBuilder builder, NifSkeleton skeleton, Transform[] bones )
	{
		const float Swing = 40, Twist = 20, DefaultMass = 5;

		var flesh = Surface.FindByName( "flesh" );
		var hitboxes = builder.AddHitboxSet();
		var bodies = new Dictionary<int, int>();
		for ( int i = 0; i < bones.Length; i++ )
		{
			var bone = skeleton.Bones[i];
			if ( bone.Capsules.Count == 0 )
				continue;

			var body = builder.AddBody( bone.Mass > 0 ? bone.Mass : DefaultMass, flesh, bone.Name );
			foreach ( var capsule in bone.Capsules )
			{
				var shape = new Capsule( bones[i].PointToLocal( Host.Units.ToPosition( capsule.A ) ), bones[i].PointToLocal( Host.Units.ToPosition( capsule.B ) ), capsule.Radius * Host.Units.Scale );
				body.AddCapsule( shape );
				var hitbox = hitboxes.AddCapsule( bone.Name, bone.Name, shape ).WithSurface( "flesh" );
				if ( bone.Name.Contains( "Head" ) ) hitbox.AddTag( "head" );
			}

			int parent = bone.Parent;
			while ( parent >= 0 && !bodies.ContainsKey( parent ) )
				parent = skeleton.Bones[parent].Parent;
			if ( parent >= 0 )
			{
				builder.AddBallJoint( bodies[parent], bodies.Count, bones[parent].ToLocal( bones[i] ), Transform.Zero )
					.WithSwingLimit( Swing ).WithTwistLimit( -Twist, Twist );
			}
			bodies[i] = bodies.Count;
		}
	}
}
