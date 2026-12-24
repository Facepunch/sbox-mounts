using System.Runtime.InteropServices;
using CrazyTaxi.Formats;

namespace CrazyTaxi.Resource;

[StructLayout( LayoutKind.Sequential )]
struct CtSkinnedVertex
{
	[VertexLayout.Position] public Vector3 Position;
	[VertexLayout.Normal] public Vector3 Normal;
	[VertexLayout.Tangent] public Vector4 Tangent;
	[VertexLayout.TexCoord( 0 )] public Vector2 Uv;
	[VertexLayout.Color] public Color32 Color;
	[VertexLayout.BlendIndices] public Color32 Bones;
	[VertexLayout.BlendWeight] public Color32 Weights;

	/// <summary>A vertex of a figure's part, wholly on that part's bone.</summary>
	public CtSkinnedVertex( DcVertex v, Transform bone, int index )
	{
		var plain = new CtVertex( v, new Vector4( 1, 0, 0, 1 ) );
		Position = bone.PointToWorld( plain.Position );
		Normal = bone.Rotation * plain.Normal;
		Tangent = plain.Tangent;
		Uv = plain.Uv;
		Color = plain.Color;
		Bones = new Color32( (byte)index, 0, 0, 0 );
		Weights = new Color32( 255, 0, 0, 0 );
	}
}

/// <summary>
/// One of the four drivers (figures 1 to 4) as a ragdoll: the game's parts on the game's skeleton, standing as the people do.
/// The game has no ragdolls. How far the joints go is what its own movements do with them: elbows and knees turn about z
/// alone, from straight to some 135 degrees; the others within the cones below. The weights are a grown person's.
/// </summary>
sealed class DriverLoader( int driver ) : ResourceLoader<CrazyTaxiMount>
{
	public static readonly string[] Names = ["axel", "bd_joe", "gena", "gus"];

	/// <summary>One of the ways the people stand (Fares).</summary>
	const uint Standing = 0x0CAEC25C;

	/// <summary>
	/// A joint of the skeleton as a bone: what it hangs from, its weight, and how it moves. With <paramref name="Swing"/> 0 it's a
	/// hinge. Else its own <paramref name="Along"/> stays within that many degrees of <paramref name="Middle"/> in its parent's
	/// axes, turning by up to <paramref name="Twist"/> about itself from where its <paramref name="Side"/> lies along <paramref name="MiddleSide"/>.
	/// </summary>
	readonly record struct Bone( string Name, int Parent, float Mass, float Swing = 0, float Twist = 0, Vector3 Along = default, Vector3 Side = default, Vector3 Middle = default, Vector3 MiddleSide = default );

	static readonly Vector3 X = new( 1, 0, 0 ), Y = new( 0, 1, 0 );

	static Bone Shoulder( string name, float side ) => new( name, 0, 2.5f, 90, 60, X, Y, new( -0.77f, -0.24f, 0.52f * side ), new( -0.23f, 0.83f, 0.39f * side ) );
	// Further forward (123) than back (33)
	static Bone Hip( string name ) => new( name, 8, 9, 65, 30, X, Y, new( 0.82f, 0.57f, 0 ), new( -0.57f, 0.82f, 0 ) );
	static Bone Elbow( string name, int parent ) => new( name, parent, 1.5f );
	static Bone Knee( string name, int parent ) => new( name, parent, 4 );
	static Bone Wrist( string name, int parent ) => new( name, parent, 0.5f, 55, 30, X, Y, X, Y );
	static Bone Ankle( string name, int parent ) => new( name, parent, 1.2f, 35, 15, X, Y, X, Y );

	/// <summary>In the order of Figures.Joints.</summary>
	static readonly Bone[] Bones =
	[
		// The chest's x runs up it, the hips' down
		new( "chest", 8, 24, 37, 25, X, Y, -X, -Y ),
		new( "head", 0, 5, 35, 50, Y, X, X, -Y ),
		Shoulder( "upper_arm_1", -1 ), Elbow( "forearm_1", 2 ), Wrist( "hand_1", 3 ),
		Shoulder( "upper_arm_2", 1 ), Elbow( "forearm_2", 5 ), Wrist( "hand_2", 6 ),
		new( "hips", -1, 12 ),
		Hip( "thigh_1" ), Knee( "shin_1", 9 ), Ankle( "foot_1", 10 ),
		Hip( "thigh_2" ), Knee( "shin_2", 12 ), Ankle( "foot_2", 13 ),
	];

	const float Bend = 135;

	/// <summary>A joint's axes for the solver, which bends and twists about their z.</summary>
	static Rotation Frame( Vector3 along, Vector3 side ) => Rotation.LookAt( Conv.Direction( side ), Conv.Direction( along ) );

	protected override object Load()
	{
		var figures = new Figures( Host.Exe, Host.MotionFile() );
		var pose = CrazyTaxi.FigureObject.Engine( figures.Frames( Standing )[0] );
		var parts = figures.Parts( driver + 1 ).Select( p => (p.Joint, Offset: (int)(p.Model - GameExe.CommonPolBase)) )
			.Select( p => (p.Joint, p.Offset, Model: DcModel.Read( Host.PolFile( 0 ), p.Offset )) ).ToList();

		// On its feet
		float low = parts.Min( p => Solids.Points( Solids.Triangles( p.Model ) ).Min( v => pose[p.Joint].PointToWorld( v ).z ) );
		for ( int i = 0; i < pose.Length; i++ ) pose[i] = pose[i].WithPosition( pose[i].Position - Vector3.Up * low );

		// Parents first
		var order = new List<int> { 8, 0 };
		order.AddRange( Enumerable.Range( 0, Bones.Length ).Except( order ).ToList() );

		var builder = Model.Builder.WithName( Path );
		var groups = new Dictionary<Material, List<CtSkinnedVertex>>();
		foreach ( var (joint, offset, model) in parts )
			foreach ( var mesh in model.Meshes )
				foreach ( var (a, b, c, doubleSided) in mesh.Triangles )
				{
					var material = Host.MaterialFor( TextureSet.Common, mesh, doubleSided, CrazyTaxiMount.IsSolid( 0, offset ) );
					if ( !groups.TryGetValue( material, out var g ) ) groups[material] = g = new();
					foreach ( var v in new[] { a, c, b } ) g.Add( new CtSkinnedVertex( v, pose[joint], order.IndexOf( joint ) ) );
				}
		foreach ( var (material, vertices) in groups )
		{
			var mesh = new Mesh( material );
			mesh.CreateVertexBuffer( vertices.Count, vertices );
			mesh.CreateIndexBuffer( vertices.Count, Enumerable.Range( 0, vertices.Count ).ToList() );
			mesh.Bounds = BBox.FromPoints( vertices.Select( v => v.Position ) );
			builder.AddMesh( mesh );
		}

		var surface = Surface.FindByName( "flesh" );
		foreach ( int i in order )
		{
			var bone = Bones[i];
			var at = bone.Parent < 0 ? pose[i] : pose[bone.Parent].ToLocal( pose[i] );
			var points = parts.Where( p => p.Joint == i ).Select( p => Solids.Points( Solids.Triangles( p.Model ) ) ).ToList();
			// In the model's space, whatever its description says (26.12.23)
			builder.AddBones( [new ModelBuilder.Bone( bone.Name, bone.Parent < 0 ? null : Bones[bone.Parent].Name, pose[i].Position, pose[i].Rotation ) { Bounds = BBox.FromPoints( points.SelectMany( p => p ) ) }] );
			// The part itself, without its hair or shirt tails
			builder.AddBody( bone.Mass, surface, bone.Name ).SetBindPose( pose[i] ).SetDamping( 0.1f, 0.6f )
				.AddHull( CollectionsMarshal.AsSpan( ModelFactory.Outermost( points[0] ) ) );
			if ( bone.Parent < 0 ) continue;

			int child = order.IndexOf( i ), parent = order.IndexOf( bone.Parent );
			if ( bone.Swing == 0 )
			{
				var hinge = Frame( new Vector3( 0, 0, -1 ), X );
				builder.AddHingeJoint( child, parent, new Transform( 0, hinge ), new Transform( at.Position, hinge ) ).WithTwistLimit( 0, Bend );
			}
			else
			{
				var middle = bone.Middle.Normal;
				var side = (bone.MiddleSide - middle * Vector3.Dot( bone.MiddleSide, middle )).Normal;
				builder.AddBallJoint( child, parent, new Transform( 0, Frame( bone.Along, bone.Side ) ), new Transform( at.Position, Frame( middle, side ) ) )
					.WithSwingLimit( bone.Swing ).WithTwistLimit( -bone.Twist, bone.Twist );
			}
		}
		// These lie against each other as they stand
		foreach ( var (a, b) in new[] { (9, 12), (0, 9), (0, 12), (2, 8), (5, 8) } ) builder.AddCollisionExclusion( order.IndexOf( a ), order.IndexOf( b ) );
		return builder.WithMass( Bones.Sum( b => b.Mass ) ).Create();
	}
}
