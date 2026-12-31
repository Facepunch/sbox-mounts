using System;

namespace FromSoftware;

/// <summary>The game's tables, which are lists of numbered rows of one size.</summary>
static class Param
{
	const int HeaderSize = 0x30, EntrySize = 12;

	/// <summary>The number and the place of each row of a table, given by the end of its name in the archive.</summary>
	public static List<(int Number, long Place)> Rows( ArchiveData data, string table, int rowSize )
	{
		var file = Bnd3.Read( data ).FirstOrDefault( x => x.Name.EndsWith( $"\\{table}.param", StringComparison.OrdinalIgnoreCase ) );
		if ( file.Name is null ) throw new InvalidDataException( $"{table} is missing" );

		var rows = new List<(int, long)>();
		int count = data.UInt16( file.Offset + 0x0A );
		for ( var i = 0; i < count; i++ )
		{
			var entry = file.Offset + HeaderSize + i * (long)EntrySize;
			var row = data.UInt32( entry + 4 );
			if ( row + rowSize > file.Size ) throw new InvalidDataException( $"{table} has a row outside the file" );
			rows.Add( (data.Int32( entry ), file.Offset + row) );
		}

		return rows;
	}
}
