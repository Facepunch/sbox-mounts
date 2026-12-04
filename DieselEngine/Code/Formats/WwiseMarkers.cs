using System.Text;

namespace Diesel;

/// <summary>RIFF cue sample positions and associated adtl/labl marker names, before audio decoding discards them.</summary>
static class WwiseMarkers
{
	public sealed record Marker( float Time, string Label );

	public static Marker[] Read( byte[] bytes )
	{
		var data = new BinaryData( bytes );
		if ( data.UInt( 0 ) != 0x46464952 || data.UInt( 8 ) != 0x45564157 || data.Int( 4 ) != bytes.Length - 8 )
			throw new InvalidDataException( "Invalid Wwise marker RIFF." );
		int rate = 0;
		var positions = new Dictionary<uint, uint>();
		var labels = new Dictionary<uint, string>();
		for ( int p = 12; p < bytes.Length; )
		{
			int size = data.Int( p + 4 ), start = p + 8;
			data.Check( start, size );
			switch ( data.UInt( p ) )
			{
				case 0x20746d66: // fmt
					if ( size < 8 ) throw new InvalidDataException( "Truncated marker sample rate." );
					rate = data.Int( start + 4 );
					break;
				case 0x20657563: // cue
					if ( size < 4 ) throw new InvalidDataException( "Truncated cue table." );
					int count = data.Int( start );
					if ( count < 0 || 4L + count * 24L > size ) throw new InvalidDataException( "Invalid cue table." );
					for ( int i = 0; i < count; i++ )
					{
						int cue = start + 4 + i * 24;
						if ( data.UInt( cue + 8 ) == 0x61746164 )
							positions[data.UInt( cue )] = data.UInt( cue + 20 );
					}
					break;
				case 0x5453494c: // LIST
					if ( size < 4 || data.UInt( start ) != 0x6c746461 ) break; // adtl
					for ( int q = start + 4; q < start + size; )
					{
						if ( start + size - q < 8 ) throw new InvalidDataException( "Truncated marker label header." );
						int length = data.Int( q + 4 );
						if ( length < 0 || q + 8L + length > start + size ) throw new InvalidDataException( "Invalid marker label." );
						if ( data.UInt( q ) == 0x6c62616c && length >= 4 ) // labl
							labels[data.UInt( q + 8 )] = Encoding.UTF8.GetString( bytes, q + 12, length - 4 ).TrimEnd( '\0' );
						q = checked(q + 8 + length + (length & 1));
					}
					break;
			}
			p = checked(start + size + (size & 1));
		}
		if ( rate <= 0 ) return [];
		return positions.Where( p => labels.ContainsKey( p.Key ) )
			.Select( p => new Marker( (float)p.Value / rate, labels[p.Key] ) ).OrderBy( m => m.Time ).ToArray();
	}
}
