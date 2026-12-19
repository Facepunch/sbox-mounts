using System;
using System.Collections.Generic;

namespace PerfectDark.Formats;

public readonly record struct PdModelEntry( int File, float Scale );

/// <summary>
/// The game's list of prop models, in its data segment: for each model number a level can ask for,
/// which file holds it and how big to draw it. Rows are 8 bytes: a pointer that is zero on the
/// cartridge, the file number, and the scale as a fraction of 4096.
/// </summary>
public static class PdModelTable
{
	public static List<PdModelEntry> Read( byte[] data, int offset, Func<int, bool> isModelFile )
	{
		var rows = new List<PdModelEntry>();
		for ( int o = offset; o >= 0 && o + 8 <= data.Length; o += 8 )
		{
			int file = Be.U16( data, o + 4 );
			int scale = Be.U16( data, o + 6 );
			if ( Be.U32( data, o ) != 0 || scale == 0 || !isModelFile( file ) ) break;
			rows.Add( new PdModelEntry( file, scale / 4096f ) );
		}
		return rows;
	}

	/// <summary>The size a file is meant to be drawn at when it is looked at on its own.</summary>
	public static float ScaleOfFile( IReadOnlyList<PdModelEntry> table, int file, float fallback )
	{
		float best = 0;
		foreach ( var row in table )
			if ( row.File == file && row.Scale > best ) best = row.Scale;
		return best > 0 ? best : fallback;
	}
}
