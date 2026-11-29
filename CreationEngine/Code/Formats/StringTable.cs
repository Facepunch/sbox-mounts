namespace CreationEngine.Formats;

/// <summary>
/// The text of a localized plugin, by ID.
/// </summary>
public sealed class StringTable( byte[] data )
{
	readonly Dictionary<uint, int> offsets = ReadOffsets( data );

	static Dictionary<uint, int> ReadOffsets( byte[] data )
	{
		int count = BitConverter.ToInt32( data, 0 );
		var result = new Dictionary<uint, int>( count );
		for ( int i = 0; i < count; i++ )
			result[BitConverter.ToUInt32( data, 8 + i * 8 )] = 8 + count * 8 + BitConverter.ToInt32( data, 12 + i * 8 );
		return result;
	}

	public string Find( uint id )
	{
		if ( !offsets.TryGetValue( id, out int start ) || start >= data.Length )
			return null;
		int length = Array.IndexOf( data, (byte)0, start ) - start;
		return System.Text.Encoding.UTF8.GetString( data, start, Math.Max( length, 0 ) );
	}
}
