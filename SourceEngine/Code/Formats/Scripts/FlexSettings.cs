using System;
using System.Text;

namespace Source1;

/// <summary>A compiled Faceposer expression file. Phoneme codes index settings through the file's lookup table.</summary>
internal sealed class FlexSettings
{
	internal record struct Weight( string Controller, float Value, float Influence );
	internal Dictionary<int, Weight[]> ByIndex { get; } = [];
	internal Dictionary<string, Weight[]> ByName { get; } = new( StringComparer.OrdinalIgnoreCase );

	internal static FlexSettings Read( Stream stream )
	{
		var data = new byte[checked((int)stream.Length)];
		stream.ReadExactly( data );
		int Int( int offset ) => BitConverter.ToInt32( data, offset );
		float Float( int offset ) => BitConverter.ToSingle( data, offset );
		string Name( int offset )
		{
			if ( (uint)offset >= data.Length ) throw new InvalidDataException( "Invalid expression name offset." );
			var end = Array.IndexOf( data, (byte)0, offset );
			if ( end < 0 ) throw new InvalidDataException( "Unterminated expression name." );
			return Encoding.Latin1.GetString( data, offset, end - offset );
		}
		if ( data.Length < 108 || Int( 0 ) != 0x564645 || Int( 4 ) != 0 || Int( 72 ) != data.Length )
			throw new InvalidDataException( "Invalid VFE header." );

		int Count( int header, int stride, int start )
		{
			var count = Int( header );
			if ( count < 0 || start < 0 || start + (long)count * stride > data.Length )
				throw new InvalidDataException( "Invalid expression table." );
			return count;
		}

		var keys = new string[Count( 96, 4, Int( 100 ) )];
		for ( int i = 0; i < keys.Length; i++ ) keys[i] = Name( Int( Int( 100 ) + i * 4 ) );
		var settings = new Weight[Count( 76, 24, Int( 80 ) )][];
		var file = new FlexSettings();
		for ( int i = 0; i < settings.Length; i++ )
		{
			var entry = Int( 80 ) + i * 24;
			var start = checked(entry + Int( entry + 20 ));
			var weights = new Weight[Count( entry + 8, 12, start )];
			for ( int j = 0; j < weights.Length; j++ )
			{
				var at = start + j * 12;
				int key = Int( at );
				if ( (uint)key >= keys.Length ) throw new InvalidDataException( "Invalid expression controller." );
				weights[j] = new( keys[key], Float( at + 4 ), Float( at + 8 ) );
			}
			settings[i] = weights;
			file.ByName[Name( checked(entry + Int( entry )) )] = weights;
		}
		var indexes = Count( 88, 4, Int( 92 ) );
		for ( int i = 0; i < indexes; i++ )
		{
			int index = Int( Int( 92 ) + 4 * i );
			if ( index == -1 ) continue;
			if ( (uint)index >= settings.Length ) throw new InvalidDataException( "Invalid expression index." );
			file.ByIndex[i] = settings[index];
		}
		return file;
	}
}
