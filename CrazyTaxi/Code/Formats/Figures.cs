using System.Buffers.Binary;

namespace CrazyTaxi.Formats;

/// <summary>
/// The game's figures: 61 of them (1 to 4 the drivers, 5 to 22 passers-by and the like, 23 to 58 fares, 59 to 61 other
/// drivers), all on one skeleton, and the movements of motDC.bin (loaded at 0x0C880000). There are two kinds of those:
/// frame by frame, every joint's axes (FUN_004BC4A0), and keyed curves for the body with the hands' and feet's places,
/// the elbows and knees worked out from them (FUN_004BF960).
/// </summary>
sealed class Figures( GameExe exe, byte[] motion )
{
	/// <summary>A joint of the figure: what it hangs from, where on it, where its axes are in a frame, and its slot in a figure's models.</summary>
	readonly record struct Joint( int Parent, Vector3 At, int Axes, int Slot );

	/// <summary>
	/// The figure as FUN_004BC4A0 walks it: chest, head, two arms of three, hips, two legs of three. X runs along a limb,
	/// up in the chest. Joints 0 and 8 hang from the root.
	/// </summary>
	static readonly Joint[] Joints =
	{
		new( -1, default, 0xCC, 8 ),
		new( 0, new( 4.4849f, 0, 0 ), 0x24, 1 ),
		new( 0, new( 3.6611f, 0.056f, -1.7876f ), 0x6C, 4 ), new( 2, new( UpperArm, 0, 0 ), 0x54, 3 ), new( 3, new( Forearm, 0, 0 ), 0x3C, 2 ),
		new( 0, new( 3.6611f, 0.056f, 1.7876f ), 0xB4, 7 ), new( 5, new( UpperArm, 0, 0 ), 0x9C, 6 ), new( 6, new( Forearm, 0, 0 ), 0x84, 5 ),
		new( -1, default, 0x174, 15 ),
		new( 8, new( 1.1603f, 0.1486f, -1.1764f ), 0x114, 11 ), new( 9, new( Thigh, 0, 0 ), 0xFC, 10 ), new( 10, new( Shin, 0, 0 ), 0xE4, 9 ),
		new( 8, new( 1.1603f, 0.1486f, 1.1764f ), 0x15C, 14 ), new( 12, new( Thigh, 0, 0 ), 0x144, 13 ), new( 13, new( Shin, 0, 0 ), 0x12C, 12 ),
	};

	const float UpperArm = 2.50798f, Forearm = 2.51448f, Thigh = 4.05096f, Shin = 4.24663f;

	/// <summary>
	/// What figures have on a joint besides (hair, glasses, skirts, sleeves): figure, joint, model. The drawing functions
	/// have these in their code; this is what each draws for every figure.
	/// </summary>
	static readonly (int Figure, int Joint, uint Model)[] Extras =
	{
		(1, 0, 0x0C567178), (1, 1, 0x0C5634F8), (1, 1, 0x0C5638B8), (1, 1, 0x0C563D68), (1, 2, 0x0C5654D8), (1, 5, 0x0C566CB0), (2, 1, 0x0C572F28),
		(2, 1, 0x0C572D08), (2, 1, 0x0C573600), (2, 2, 0x0C574EA0), (2, 5, 0x0C5768B8), (2, 8, 0x0C5786B8), (3, 0, 0x0C495C20), (3, 1, 0x0C492DA0),
		(3, 1, 0x0C493068), (3, 8, 0x0C4948E0), (4, 1, 0x0C5849B0), (4, 2, 0x0C586508), (4, 3, 0x0C585FA0), (4, 5, 0x0C587E40), (5, 3, 0x0C594548),
		(11, 1, 0x0C59E200), (12, 0, 0x0C5A0878), (13, 1, 0x0C5A1B78), (14, 1, 0x0C5A3430), (14, 1, 0x0C5A3788), (14, 8, 0x0C5A57E8), (15, 1, 0x0C5A5CD0),
		(15, 1, 0x0C5A6028), (15, 8, 0x0C5A8088), (16, 1, 0x0C5A8688), (17, 0, 0x0C4A2C40), (17, 1, 0x0C4A1DC0), (18, 0, 0x0C4A49E0), (19, 0, 0x0C4A68B0),
		(19, 1, 0x0C4A5A30), (20, 0, 0x0C4A87C8), (20, 1, 0x0C4A7900), (21, 0, 0x0C4AAA40), (21, 1, 0x0C4A9818), (22, 1, 0x0C4ABD18), (23, 0, 0x0C4B15B8),
		(23, 1, 0x0C4AF058), (25, 2, 0x0C4BB208), (25, 5, 0x0C4BB7A8), (25, 9, 0x0C4BC440), (25, 12, 0x0C4BC8C8), (27, 1, 0x0C4C5B10), (27, 1, 0x0C4C5CF8),
		(27, 1, 0x0C4C5EF8), (29, 0, 0x0C4D35A8), (29, 8, 0x0C4D2010), (30, 1, 0x0C4D6B70), (30, 1, 0x0C4D6D60), (31, 8, 0x0C4DCDE0), (32, 2, 0x0C4E21F8),
		(32, 5, 0x0C4E2720), (33, 4, 0x0C4EA2A8), (34, 0, 0x0C4EE460), (34, 1, 0x0C4EC4E8), (35, 1, 0x0C4F6420), (35, 7, 0x0C4FA698), (35, 8, 0x0C4F7C78),
		(35, 9, 0x0C4F8138), (35, 12, 0x0C4F85A8), (36, 4, 0x0C4FDD38), (37, 0, 0x0C5027E8), (37, 8, 0x0C501220), (39, 1, 0x0C50B4E0), (39, 8, 0x0C50C828),
		(40, 1, 0x0C511448), (40, 1, 0x0C5116E8), (41, 1, 0x0C516FD0), (42, 2, 0x0C51D520), (42, 5, 0x0C51DA80), (42, 9, 0x0C51E450), (42, 12, 0x0C51E990),
		(43, 1, 0x0C5227D0), (44, 1, 0x0C527BC8), (44, 8, 0x0C528C18), (44, 9, 0x0C529218), (44, 12, 0x0C5296D8), (45, 8, 0x0C52E6C8), (46, 1, 0x0C532F58),
		(46, 8, 0x0C533FA8), (47, 1, 0x0C5386F8), (48, 1, 0x0C53E200), (50, 1, 0x0C549570), (51, 1, 0x0C54EB48), (51, 8, 0x0C550020), (52, 1, 0x0C5548A0),
		(53, 0, 0x0C55C470), (54, 0, 0x0C4D35A8), (54, 1, 0x0C4A9818), (54, 8, 0x0C4D2010), (55, 1, 0x0C4A9818), (55, 8, 0x0C4DCDE0), (56, 1, 0x0C5227D0),
		(56, 1, 0x0C4A9818), (57, 1, 0x0C4A9818), (58, 1, 0x0C5548A0), (58, 1, 0x0C4A9818), (59, 0, 0x0C56E778), (59, 1, 0x0C569030), (59, 1, 0x0C5693F0),
		(59, 1, 0x0C5698A0), (59, 2, 0x0C56C0E8), (59, 5, 0x0C56DCC0), (60, 1, 0x0C579890), (60, 1, 0x0C579670), (60, 1, 0x0C5794F0), (60, 2, 0x0C57CEC8),
		(60, 5, 0x0C57F2C8), (60, 8, 0x0C5836A0), (61, 0, 0x0C49AFA8), (61, 1, 0x0C4970A0), (61, 1, 0x0C497368), (61, 8, 0x0C499990),
	};

	/// <summary>A turned place, as the game's matrices have it: the rows are where x, y and z point.</summary>
	public readonly record struct Pose( Vector3 X, Vector3 Y, Vector3 Z, Vector3 At )
	{
		public Vector3 Turn( Vector3 v ) => X * v.x + Y * v.y + Z * v.z;
		public Pose On( Pose parent ) => new( parent.Turn( X ), parent.Turn( Y ), parent.Turn( Z ), parent.At + parent.Turn( At ) );

		public static Pose Place( Vector3 at ) => new( new( 1, 0, 0 ), new( 0, 1, 0 ), new( 0, 0, 1 ), at );
		public static Pose TurnX( float a ) => new( new( 1, 0, 0 ), new( 0, MathF.Cos( a ), MathF.Sin( a ) ), new( 0, -MathF.Sin( a ), MathF.Cos( a ) ), default );
		public static Pose TurnY( float a ) => new( new( MathF.Cos( a ), 0, -MathF.Sin( a ) ), new( 0, 1, 0 ), new( MathF.Sin( a ), 0, MathF.Cos( a ) ), default );
		public static Pose TurnZ( float a ) => new( new( MathF.Cos( a ), MathF.Sin( a ), 0 ), new( -MathF.Sin( a ), MathF.Cos( a ), 0 ), new( 0, 0, 1 ), default );
		/// <summary>About x, then y, then z (FUN_004B9870).</summary>
		public static Pose Angles( Vector3 a ) => TurnX( a.x ).On( TurnY( a.y ) ).On( TurnZ( a.z ) );
	}

	/// <summary>The shadow under a figure.</summary>
	public const uint Blob = 0x0C5AA038;

	const uint MotionBase = 0x0C880000;

	/// <summary>The parts of a figure: each a model and the joint it's on. Fares have several hands (FUN_004B0E00); these are the ones they stand with.</summary>
	public List<(int Joint, uint Model)> Parts( int figure )
	{
		uint set = exe.ReadU32( 0x013B6850 + (uint)(4 * figure) );
		var parts = new List<(int, uint)>();
		for ( int j = 0; j < Joints.Length; j++ )
		{
			uint model = exe.ReadU32( set + (uint)(4 * Joints[j].Slot) );
			if ( figure is >= 23 and <= 58 && Joints[j].Slot is 2 or 5 ) model = exe.ReadU32( exe.ReadU32( 0x013B6E70 + (uint)(4 * figure) ) + (Joints[j].Slot == 2 ? 0u : 4u) );
			if ( model != 0 ) parts.Add( (j, model) );
		}
		foreach ( var (of, joint, model) in Extras ) if ( of == figure ) parts.Add( (joint, model) );
		return parts;
	}

	int Word( int o ) => BinaryPrimitives.ReadInt32LittleEndian( motion.AsSpan( o ) );
	float Float( int o ) => BinaryPrimitives.ReadSingleLittleEndian( motion.AsSpan( o ) );
	Vector3 Vector( int o ) => new( Float( o ), Float( o + 4 ), Float( o + 8 ) );

	/// <summary>
	/// A movement given frame by frame: frame count, joint count and where the frames are; a frame is the root's place, then
	/// two axes a joint. Frame 0 isn't used.
	/// </summary>
	/// <param name="rootStays">Only the root's height is used: something else moves the figure along.</param>
	public Pose[][] Frames( uint address, bool rootStays = false )
	{
		int head = (int)(address - MotionBase), frames = Word( head ), joints = Word( head + 4 );
		int start = (int)((uint)Word( head + 8 ) - MotionBase), size = (2 * joints + 3) * 12;
		if ( joints != 15 || start < 0 || start + frames * size > motion.Length ) throw new InvalidDataException( $"Movement 0x{address:X8} isn't where it should be in motDC.bin" );

		var all = new Pose[Math.Max( frames - 1, 1 )][];
		for ( int f = 0; f < all.Length; f++ )
		{
			int at = start + (f + 1) * size;
			var place = Vector( at );
			var root = Axes( at + 12, rootStays ? new Vector3( 0, place.y, 0 ) : place );
			var pose = all[f] = new Pose[Joints.Length];
			for ( int j = 0; j < Joints.Length; j++ )
				pose[j] = Axes( at + Joints[j].Axes, Joints[j].At ).On( Joints[j].Parent < 0 ? root : pose[Joints[j].Parent] );
		}
		return all;
	}

	Pose Axes( int at, Vector3 place )
	{
		Vector3 x = Vector( at ), y = Vector( at + 12 );
		return new Pose( x, y, Cross( x, y ), place );
	}

	static Vector3 Cross( Vector3 a, Vector3 b ) => new( a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x );
	static float Dot( Vector3 a, Vector3 b ) => a.x * b.x + a.y * b.y + a.z * b.z;

	/// <summary>How many frames a keyed movement goes on for before it starts again.</summary>
	public float Length( uint address ) => Word( (int)(address - MotionBase) ) - 1;

	/// <summary>
	/// A keyed movement at a time in frames (it goes round). Its head is the frame count, then where 17 tracks are, in words
	/// from the head: the root's place and turn, chest, head, each shoulder (which way the elbow points), hand's place and
	/// hand's turn, hips, and each hip joint, foot's place and foot's turn.
	/// </summary>
	public Pose[] Keyed( uint address, float time )
	{
		int head = (int)(address - MotionBase);
		float length = Word( head ) - 1;
		time -= MathF.Floor( time / length ) * length;
		Vector3 Track( int k, bool turn ) => Curves( head + 4 * Word( head + 4 * k ), time, turn );

		var pose = new Pose[Joints.Length];
		var root = Pose.TurnY( MathF.PI / 2 ).On( Pose.Angles( Track( 2, true ) ) ).On( Pose.Place( Track( 1, false ) ) );
		pose[0] = Pose.Angles( Track( 3, true ) ).On( root );
		// The head's axes are the body's turned upright again
		pose[1] = Pose.Angles( Track( 4, true ) ).On( Pose.Place( new( 0, Joints[1].At.x, 0 ) ) ).On( Pose.TurnZ( 1.5f * MathF.PI ) ).On( pose[0] );
		pose[8] = Pose.Angles( Track( 11, true ) ).On( root );
		foreach ( var (joint, track, upper, lower) in new[] { (2, 5, UpperArm, Forearm), (5, 8, UpperArm, Forearm), (9, 12, Thigh, Shin), (12, 15, Thigh, Shin) } )
		{
			var socket = Pose.Angles( Track( track, true ) ).On( Pose.Place( Joints[joint].At ) ).On( pose[Joints[joint].Parent] );
			var (limb, bend) = Reach( socket, Track( track + 1, false ), upper, lower );
			pose[joint] = limb;
			pose[joint + 1] = Pose.TurnZ( bend ).On( Pose.Place( new( upper, 0, 0 ) ) ).On( limb );
			pose[joint + 2] = Pose.Angles( Track( track + 2, true ) ).On( Pose.Place( new( lower, 0, 0 ) ) ).On( pose[joint + 1] );
		}
		return pose;
	}

	/// <summary>A limb of two parts that reaches for a place (FUN_004B9CE0): the upper part's pose, and how far the lower one is bent.</summary>
	static (Pose Limb, float Bend) Reach( Pose socket, Vector3 target, float upper, float lower )
	{
		var to = target - socket.At;
		float distance = to.Length;
		if ( distance < 1e-6f ) return (socket, 0);
		var way = to / distance;

		// Its x axis swung the short way round to the target...
		var local = new Vector3( Dot( way, socket.X ), Dot( way, socket.Y ), Dot( way, socket.Z ) );
		var axis = Cross( new( 1, 0, 0 ), local );
		var limb = axis.Length > 1e-7f ? About( axis.Normal, MathF.Acos( Math.Clamp( local.x, -1, 1 ) ) ).On( socket ) : socket;
		// ...then turned about that until its z lies as the socket's did, so the elbow keeps pointing where the track says
		limb = Pose.TurnX( -MathF.Atan2( Dot( limb.Z, socket.Y ), Dot( limb.Z, socket.Z ) ) ).On( limb );

		float square = distance * distance;
		float lift = MathF.Acos( Math.Clamp( (upper * upper + square - lower * lower) / (2 * distance * upper), -1, 1 ) );
		float bend = MathF.Acos( Math.Clamp( (square - upper * upper - lower * lower) / (2 * upper * lower), -1, 1 ) );
		return (Pose.TurnZ( lift ).On( limb ), -bend);
	}

	static Pose About( Vector3 a, float angle )
	{
		float c = MathF.Cos( angle ), s = MathF.Sin( angle ), d = 1 - c;
		return new( new( c + a.x * a.x * d, a.x * a.y * d + a.z * s, a.x * a.z * d - a.y * s ),
			new( a.x * a.y * d - a.z * s, c + a.y * a.y * d, a.y * a.z * d + a.x * s ),
			new( a.x * a.z * d + a.y * s, a.y * a.z * d - a.x * s, c + a.z * a.z * d ), default );
	}

	/// <summary>Three curves, x, y and z (FUN_004B95E0, FUN_004B94D0): how many keys, then each key's frame, value, slope in and slope out. Turns are in whole 16-bit turns.</summary>
	Vector3 Curves( int at, float time, bool turn )
	{
		var result = new Vector3();
		for ( int c = 0; c < 3; c++ )
		{
			int keys = Word( at );
			at += 4;
			float Value( int key, int field ) => turn ? Word( at + 16 * key + 4 * field ) : Float( at + 16 * key + 4 * field );
			float value = keys > 0 ? Value( 0, 1 ) : 0;
			for ( int k = 0; k + 1 < keys; k++ )
			{
				float from = Word( at + 16 * k ), to = Word( at + 16 * (k + 1) );
				if ( time < from || time > to ) continue;
				float t = (time - from) / (to - from), t2 = t * t, t3 = t2 * t;
				value = (2 * t3 - 3 * t2 + 1) * Value( k, 1 ) + (3 * t2 - 2 * t3) * Value( k + 1, 1 ) + (t3 - 2 * t2 + t) * Value( k, 3 ) + (t3 - t2) * Value( k + 1, 2 );
				break;
			}
			if ( turn ) value *= 2 * MathF.PI / 65536;
			if ( c == 0 ) result.x = value; else if ( c == 1 ) result.y = value; else result.z = value;
			at += 16 * keys;
		}
		return result;
	}
}
