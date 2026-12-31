namespace FromSoftware;

/// <summary>
/// Reads the game's texts, such as the names of items, by their number.
/// </summary>
static class Fmg
{
	public static Dictionary<int, string> Read( ArchiveData data )
	{
		if ( data.UInt32( 4 ) != data.Length ) throw new InvalidDataException( "Not a text file" );

		int groups = data.Int32( 0x0C );
		long offsets = data.UInt32( 0x14 );
		var result = new Dictionary<int, string>();
		for ( var i = 0; i < groups; i++ )
		{
			// Texts with consecutive numbers share a group: the place of its first one, and its first and last number
			var group = 0x1C + i * 12L;
			int index = data.Int32( group ), first = data.Int32( group + 4 ), last = data.Int32( group + 8 );
			for ( var id = first; id <= last; id++ )
				if ( data.UInt32( offsets + (index + id - first) * 4L ) is var text and not 0 )
					result[id] = data.WideString( text );
		}

		return result;
	}
}
