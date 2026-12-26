using System;

namespace Descent;

// The 32 texture lighting rows are followed by one bypass row for BM_FLAG_NO_LIGHTING.
internal static class MineLighting
{
	// MENU.C applies the selected detail after RENDER.C's initial value.
	// MGLOBAL.C defaults to the highest preset. Custom field five is wall depth.
	static int Detail( string detail, int custom )
	{
		var fields = detail.Split( ',' );
		if ( !int.TryParse( fields[0], out int preset ) ) return 4;
		if ( preset == 5 && fields.Length == 7 && int.TryParse( fields[custom], out int wall ) ) preset = wall;
		return preset;
	}
	internal static int RenderDepth( string detail ) => Detail( detail, 4 ) switch { 0 => 6, 1 => 9, 2 => 12, 3 => 15, _ => 20 };
	internal static int PerspectiveDepth( string detail ) => Detail( detail, 3 ) switch { 0 => 1, 1 => 2, 2 => 3, 3 => 5, _ => 8 };

	internal static byte[] Rows( byte[] palette )
	{
		if ( palette.Length < 768 + 34 * 256 ) throw new System.IO.InvalidDataException( "Truncated palette.256" );
		var data = new byte[33 * 256];
		Array.Copy( palette, 768, data, 0, 32 * 256 );
		for ( int i = 0; i < 32; i++ ) data[i * 256 + 255] = 255;
		for ( int i = 0; i < 256; i++ ) data[32 * 256 + i] = (byte)i;
		return data;
	}

	// FIX.ASM fix_fastsincos indexes by the high byte of the 16-bit angle.
	internal static int Flash( int elapsed )
	{
		int step = (elapsed >> 8) & 255;
		int sine = (int)Math.Round( Math.Sin( step * Math.PI / 128 ) * 16384 );
		return 32768 + 2 * sine;
	}
}

public partial class GameMount
{
	internal int LightDepth { get; private set; }
	internal int PerspectiveDepth { get; private set; }
	void ReadLightDepth( string hogPath )
	{
		LightDepth = 20;
		PerspectiveDepth = 8;
		string path = hogPath[..^"descent.hog".Length] + "descent.cfg";
		if ( !_fileSystem.FileExists( path ) ) return;
		using var stream = _fileSystem.OpenRead( path );
		using var reader = new System.IO.StreamReader( stream );
		const string key = "DetailLevel=";
		while ( reader.ReadLine() is { } line )
			if ( line.StartsWith( key, StringComparison.Ordinal ) )
			{
				LightDepth = MineLighting.RenderDepth( line[key.Length..] );
				PerspectiveDepth = MineLighting.PerspectiveDepth( line[key.Length..] );
			}
	}

	Texture _mineFade;
	internal Texture MineFade()
	{
		if ( _mineFade != null ) return _mineFade;
		var (colors, rows) = _palette.Value;
		var rgba = new Color32[rows.Length];
		for ( int i = 0; i < rgba.Length; i++ ) rgba[i] = colors[rows[i]];
		return _mineFade = Texture.Create( 256, 33 ).WithName( "descent_fade" ).WithData( rgba ).Finish();
	}
}
