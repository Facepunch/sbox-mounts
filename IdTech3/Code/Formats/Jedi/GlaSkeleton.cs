using System.Globalization;

namespace IdTech3.jedi;

public sealed partial class GlaSkeleton
{
	public sealed record Bone( string Name, int Parent, Transform Bind );
	public sealed record Clip( string Name, int Start, int Count, int LoopStart, float Fps );
	private GhoulBinary data;
	private int frameOffset, poolOffset, end;
	public string SourcePath
	{
		get; internal set;
	}
	public Bone[] Bones
	{
		get; private init;
	}
	public int[] Order
	{
		get; private init;
	}
	public int FrameCount
	{
		get; private init;
	}
	public float ExportScale
	{
		get; private init;
	}

	public static GlaSkeleton Default( int count )
	{
		if ( count != 1 )
			throw new InvalidDataException( "Default GLA requires one bone" );
		return new GlaSkeleton
		{
			Bones = new[]
			{
				new Bone("root", -1, new Transform(Vector3.Zero, Rotation.Identity))
			},
			Order = new[]
			{
				0
			},
			FrameCount = 1,
			ExportScale = 1
		};
	}

	public static GlaSkeleton Parse( byte[] bytes )
	{
		var r = new GhoulBinary( bytes );
		r.Header( "2LGA", 100 );
		int end = r.Int( 96 );
		r.Range( 0, end );
		int count = r.Count( 84, 256 ), frames = r.Count( 76, 1000000 );
		int fo = r.Int( 80 ), pool = r.Int( 88 );
		r.Range( fo, frames * (long)count * 3, end );
		r.Range( pool, 14, end );
		r.Range( 100, count * 4L, end );
		var bones = new Bone[count];
		for ( int i = 0; i < count; i++ )
		{
			int b = checked(100 + r.Int( 100 + i * 4 ));
			r.Range( b, 172, end );
			int parent = r.Int( b + 68 );
			if ( parent < -1 || parent >= count || parent == i )
				throw new InvalidDataException( "Invalid GLA bone parent" );
			int children = r.Count( b + 168, count, true );
			r.Range( b + 172, children * 4L, end );
			var forward = new Vector3( r.Float( b + 72 ), r.Float( b + 88 ), r.Float( b + 104 ) );
			var up = new Vector3( r.Float( b + 80 ), r.Float( b + 96 ), r.Float( b + 112 ) );
			if ( forward.LengthSquared < 1e-8f || up.LengthSquared < 1e-8f )
				throw new InvalidDataException( "Invalid GLA bind basis" );
			var position = new Vector3( r.Float( b + 84 ), r.Float( b + 100 ), r.Float( b + 116 ) );
			bones[i] = new Bone( r.Text( b, 64 ), parent, new Transform( position, Rotation.LookAt( forward.Normal, up.Normal ) ) );
		}

		if ( bones.Any( b => string.IsNullOrWhiteSpace( b.Name ) ) || bones.Select( b => b.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).Count() != count )
			throw new InvalidDataException( "Invalid GLA bone names" );
		var order = new List<int>();
		var state = new byte[count];
		void Visit( int i )
		{
			if ( state[i] == 2 )
				return;
			if ( state[i] == 1 )
				throw new InvalidDataException( "Cyclic GLA skeleton" );
			state[i] = 1;
			if ( bones[i].Parent >= 0 )
				Visit( bones[i].Parent );
			state[i] = 2;
			order.Add( i );
		}

		for ( int i = 0; i < count; i++ )
			Visit( i );
		var result = new GlaSkeleton
		{
			data = r,
			frameOffset = fo,
			poolOffset = pool,
			end = end,
			Bones = bones,
			Order = order.ToArray(),
			FrameCount = frames,
			ExportScale = r.Float( 72 )
		};
		// Validate every 24-bit pool reference up front; poses are decoded lazily.
		for ( int i = 0; i < frames * count; i++ )
			result.Pool( fo + i * 3 );
		return result;
	}

	private int Pool( int entry )
	{
		int index = data.Byte( entry ) | (data.Byte( entry + 1 ) << 8) | (data.Byte( entry + 2 ) << 16);
		int offset = checked(poolOffset + index * 14);
		data.Range( offset, 14, end );
		return offset;
	}

	public Transform[] SkinPose( int frame )
	{
		if ( frame < 0 || frame >= FrameCount )
			throw new ArgumentOutOfRangeException( nameof( frame ) );
		var global = new Transform[Bones.Length];
		foreach ( int i in Order )
		{
			var local = new Transform( Vector3.Zero, Rotation.Identity );
			if ( data != null )
			{
				int b = Pool( frameOffset + (frame * Bones.Length + i) * 3 );
				float w = data.UShort( b ) / 16383f - 2, x = data.UShort( b + 2 ) / 16383f - 2, y = data.UShort( b + 4 ) / 16383f - 2, z = data.UShort( b + 6 ) / 16383f - 2;
				float length = MathF.Sqrt( w * w + x * x + y * y + z * z );
				if ( length < 0.1f || length > 2 )
					throw new InvalidDataException( "Invalid compressed GLA quaternion" );
				local = new Transform( new Vector3( data.UShort( b + 8 ) / 64f - 512, data.UShort( b + 10 ) / 64f - 512, data.UShort( b + 12 ) / 64f - 512 ), new Rotation( x / length, y / length, z / length, w / length ) );
			}

			global[i] = Bones[i].Parent < 0 ? local : Compose( global[Bones[i].Parent], local );
		}

		return global;
	}

	public Transform[] JointLocalPose( int frame )
	{
		var global = ModelJointPose( frame );
		return ToLocal( global );
	}

	private Transform[] ToLocal( Transform[] global ) => Bones.Select( ( b, i ) => b.Parent < 0 ? global[i] : Relative( global[b.Parent], global[i] ) ).ToArray();
	public static Transform Compose( Transform parent, Transform child ) => new( parent.Position + parent.Rotation * child.Position, parent.Rotation * child.Rotation );
	public static Transform Relative( Transform parent, Transform child ) => new( parent.Rotation.Inverse * (child.Position - parent.Position), parent.Rotation.Inverse * child.Rotation );
	public static Clip[] ParseClips( string text, int frames )
	{
		var clips = new List<Clip>();
		foreach ( var source in text.Split( '\n' ) )
		{
			var line = source.Split( "//" )[0].Trim();
			if ( line.Length == 0 )
				continue;
			var p = line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( p.Length < 5 || !int.TryParse( p[1], out int start ) || !int.TryParse( p[2], out int count ) || !int.TryParse( p[3], out int loop ) || !float.TryParse( p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float fps ) )
				continue;
			if ( start < 0 || count < 1 || start > frames || count > frames - start || !float.IsFinite( fps ) || fps == 0 )
				continue;
			clips.Add( new Clip( p[0].ToLowerInvariant(), start, count, loop, fps ) );
		}

		return clips.ToArray();
	}
}
