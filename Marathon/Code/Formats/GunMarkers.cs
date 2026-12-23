namespace Marathon.Formats;

/// <summary>
/// The named mounting points of a gun, from the gear part (class 0x8080BADB) its gun record
/// names: an array of class 0x80809F82 with 48-byte rows of { quaternion xyzw, position in metres,
/// 1, 0, parent bone, name hash, id }. Transforms are relative to the parent bone.
/// </summary>
public static class GunMarkers
{
	const uint ArrayClass = 0x80809F82;

	public readonly record struct Marker( int Bone, Vector3 Position, Rotation Rotation );

	public static Dictionary<uint, Marker> Read( byte[] d )
	{
		var result = new Dictionary<uint, Marker>();
		for ( int h = 0; d is not null && h + 16 <= d.Length; h += 4 )
		{
			if ( BitConverter.ToUInt32( d, h + 8 ) != ArrayClass ) continue;
			long count = BitConverter.ToInt64( d, h );
			// A part also holds a short list of the same class; the gun's has over eight rows.
			if ( count <= 8 || count > 128 || h + 16 + count * 48 > d.Length ) continue;
			for ( int i = 0; i < count; i++ )
			{
				int o = h + 16 + i * 48;
				float F( int k ) => BitConverter.ToSingle( d, o + k * 4 );
				result[BitConverter.ToUInt32( d, o + 40 )] = new Marker(
					BitConverter.ToInt32( d, o + 36 ),
					new Vector3( F( 4 ), F( 5 ), F( 6 ) ),
					new Rotation( F( 0 ), F( 1 ), F( 2 ), F( 3 ) ) );
			}
			break;
		}
		return result;
	}
}
