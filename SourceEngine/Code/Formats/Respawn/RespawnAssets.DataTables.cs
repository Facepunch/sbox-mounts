using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;

namespace Source1;

internal sealed partial class RespawnAssets
{
	private static readonly uint Dtbl = RPakFile.FourCC( "dtbl" );
	private readonly ConcurrentDictionary<string, Dictionary<string, string>[]> _dataTables = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// A datatable asset ("datatable/titan_boss_lines.rpak"), each row its cells by column name, as text. Datatables are in
	/// the common paks. Empty when no pak has it.
	/// </summary>
	public Dictionary<string, string>[] ReadDataTable( string name ) => _dataTables.GetOrAdd( name, _ =>
	{
		var guid = RPakFile.Guid( name );
		foreach ( var path in _paks.Where( p => System.IO.Path.GetFileName( p ).StartsWith( "common", StringComparison.OrdinalIgnoreCase ) ) )
		{
			RPakFile pak;
			try { pak = new RPakFile( _fileSystem, path ); }
			catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException ) { continue; }
			foreach ( var asset in pak.Assets )
				if ( asset.Guid == guid && asset.Type == Dtbl )
					return ReadDataTable( pak, asset );
		}
		return [];
	} );

	/// <summary>
	/// dtbl: column count at 0, row count at 4, pointers to the columns at 8 and the rows at 0x10, and the row size at 0x18. A
	/// column is a name pointer, its type and its offset in a row. Types 4 to 6 are strings and asset names (pointers), 1 an
	/// int, 2 a float and 0 a bool.
	/// </summary>
	private static Dictionary<string, string>[] ReadDataTable( RPakFile pak, RPakFile.Asset asset )
	{
		var header = pak.Read( asset.Header, 0x20 );
		int columns = BinaryPrimitives.ReadInt32LittleEndian( header ), rows = BinaryPrimitives.ReadInt32LittleEndian( header[4..] );
		var stride = BinaryPrimitives.ReadInt32LittleEndian( header[0x18..] );
		var columnTable = pak.ReadPointer( asset.Header, 8 );
		var rowTable = pak.ReadPointer( asset.Header, 0x10 );
		var layout = new (string Name, int Type, int Offset)[columns];
		for ( var c = 0; c < columns; c++ )
		{
			var at = columnTable with { Offset = columnTable.Offset + c * 16 };
			var column = pak.Read( at, 16 );
			layout[c] = (pak.ReadString( pak.ReadPointer( at, 0 ) ), BinaryPrimitives.ReadInt32LittleEndian( column[8..] ), BinaryPrimitives.ReadInt32LittleEndian( column[12..] ));
		}
		var result = new Dictionary<string, string>[rows];
		for ( var r = 0; r < rows; r++ )
		{
			var row = rowTable with { Offset = rowTable.Offset + r * stride };
			var cells = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			foreach ( var (columnName, type, offset) in layout )
			{
				var cell = row with { Offset = row.Offset + offset };
				cells[columnName] = type switch
				{
					4 or 5 or 6 => pak.ReadString( pak.ReadPointer( row, offset ) ) ?? "",
					1 => BinaryPrimitives.ReadInt32LittleEndian( pak.Read( cell, 4 ) ).ToString(),
					2 => BinaryPrimitives.ReadSingleLittleEndian( pak.Read( cell, 4 ) ).ToString( System.Globalization.CultureInfo.InvariantCulture ),
					0 => pak.Read( cell, 1 )[0] != 0 ? "1" : "0",
					_ => "",
				};
			}
			result[r] = cells;
		}
		return result;
	}
}
