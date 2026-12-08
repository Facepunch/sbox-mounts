using System.IO;

namespace UnrealEngine2.Formats;

internal sealed record UnrealLevel( int[] Actors, UnrealPackage.Export WorldModel )
{
	public static UnrealLevel Read( Stream stream, UnrealPackage package, UnrealPackage.Export export )
	{
		using var reader = new ExportReader( stream, package, export );
		while ( reader.ReadTag( out var tag ) ) stream.Position = tag.End;
		int count = reader.ReadInt32();
		int capacity = reader.ReadInt32();
		if ( count < 0 || count > capacity || count > reader.End - stream.Position )
			throw new InvalidDataException( "Invalid level actor table." );

		var actors = new int[count];
		for ( int i = 0; i < actors.Length; i++ )
		{
			int actor = reader.ReadIndex();
			if ( (uint)actor > package.Exports.Length ) throw new InvalidDataException( "Invalid level actor reference." );
			actors[i] = actor;
		}

		// The level URL precedes the compiled world model. Empty URL strings have zero length.
		for ( int i = 0; i < 4; i++ ) SkipString();
		int options = reader.ReadIndex();
		if ( options < 0 || options > reader.End - stream.Position ) throw new InvalidDataException( "Invalid level URL options." );
		for ( int i = 0; i < options; i++ ) SkipString();
		reader.Skip( 8 ); // Port and validity.
		int world = reader.ReadIndex();
		if ( world <= 0 || world > package.Exports.Length || stream.Position > reader.End || package.ClassName( package.Exports[world - 1] ) != "Model" )
			throw new InvalidDataException( "Invalid level world model." );
		return new( actors, package.Exports[world - 1] );

		void SkipString()
		{
			int length = reader.ReadIndex();
			reader.Skip( length < 0 ? -2L * length : length );
		}
	}
}
