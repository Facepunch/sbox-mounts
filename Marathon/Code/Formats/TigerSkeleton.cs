namespace Marathon.Formats;

/// <summary>
/// A skeleton stored inside a gear part tag (class 0x8080BADB). See docs/animation-format.md.
/// Bone nodes are an array of class 0x8080AF42 (name hash, parent, first child, next sibling);
/// they are followed by two 0x8080BF47 arrays of the same length: the bind pose in model space
/// (quat xyzw, translation xyz, scale) and its inverse. Units are metres, Z up.
/// </summary>
public sealed class TigerSkeleton
{
	public int Count { get; private init; }
	public uint[] NameHash { get; private init; }
	public int[] Parent { get; private init; }
	public Rotation[] ModelRotation { get; private init; }
	public Vector3[] ModelPosition { get; private init; }
	public Rotation[] LocalRotation { get; private init; }
	public Vector3[] LocalPosition { get; private init; }

	/// <summary>Reads the first skeleton in a part tag, or null when the tag has none.</summary>
	public static TigerSkeleton Read( byte[] d )
	{
		int nodes = -1, n = 0;
		for ( int o = 8; o + 8 <= d.Length; o += 4 )
		{
			if ( BitConverter.ToUInt32( d, o ) != 0x8080AF42 || BitConverter.ToUInt32( d, o + 4 ) != 0 ) continue;
			n = (int)BitConverter.ToInt64( d, o - 8 );
			nodes = o + 8;
			break;
		}
		if ( nodes < 0 || n <= 0 ) return null;

		int bind = -1;
		for ( int o = nodes + n * 16; o + 8 <= d.Length; o += 4 )
		{
			if ( BitConverter.ToUInt32( d, o ) == 0x8080BF47 && BitConverter.ToInt64( d, o - 8 ) == n ) { bind = o + 8; break; }
		}
		if ( bind < 0 ) return null;

		var s = new TigerSkeleton
		{
			Count = n,
			NameHash = new uint[n],
			Parent = new int[n],
			ModelRotation = new Rotation[n],
			ModelPosition = new Vector3[n],
			LocalRotation = new Rotation[n],
			LocalPosition = new Vector3[n],
		};

		for ( int i = 0; i < n; i++ )
		{
			s.NameHash[i] = BitConverter.ToUInt32( d, nodes + i * 16 );
			s.Parent[i] = BitConverter.ToInt32( d, nodes + i * 16 + 4 );
			int b = bind + i * 32;
			s.ModelRotation[i] = new Rotation( F( d, b ), F( d, b + 4 ), F( d, b + 8 ), F( d, b + 12 ) );
			s.ModelPosition[i] = new Vector3( F( d, b + 16 ), F( d, b + 20 ), F( d, b + 24 ) );
		}

		for ( int i = 0; i < n; i++ )
		{
			int p = s.Parent[i];
			if ( p < 0 || p >= i )
			{
				s.LocalRotation[i] = s.ModelRotation[i];
				s.LocalPosition[i] = s.ModelPosition[i];
				continue;
			}
			var inv = s.ModelRotation[p].Inverse;
			s.LocalRotation[i] = inv * s.ModelRotation[i];
			s.LocalPosition[i] = inv * (s.ModelPosition[i] - s.ModelPosition[p]);
		}
		return s;
	}

	/// <summary>Builds model-space transforms from local ones (parents always come first).</summary>
	public void ToModel( Rotation[] localRot, Vector3[] localPos, Rotation[] modelRot, Vector3[] modelPos )
	{
		for ( int i = 0; i < Count; i++ )
		{
			int p = Parent[i];
			if ( p < 0 || p >= i ) { modelRot[i] = localRot[i]; modelPos[i] = localPos[i]; continue; }
			modelRot[i] = modelRot[p] * localRot[i];
			modelPos[i] = modelPos[p] + modelRot[p] * localPos[i];
		}
	}

	static float F( byte[] d, int o ) => BitConverter.ToSingle( d, o );
}
