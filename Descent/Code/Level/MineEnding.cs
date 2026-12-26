using System;
using System.Text;

namespace Descent;

public partial class GameMount
{
	internal MineEnding ReadEnding()
	{
		using var file = OpenHog();
		byte[] Read( string key ) => _hog.ReadBytes( file, key ) ?? throw new InvalidDataException( key );
		var plain = _hog.ReadBytes( file, "endreg.tex" );
		string[] lines = plain != null ? Encoding.ASCII.GetString( plain ).Replace( "\r", "" ).Split( '\n' )
			: MineScorePage.DecodeText( Read( "endreg.txb" ) );
		return new MineEnding( lines, Read( "font3-1.fnt" ), MineExterior.ReadPortrait( Read( "endguy.bbm" ) ) );
	}

	internal byte[] ReadEndingScreen( int section ) =>
		ReadHogEntry( section switch
		{
			1 => "end02.pcx",
			2 => "end01.pcx",
			3 => "end03.pcx",
			_ => throw new InvalidDataException( "Unknown ending screen" )
		} );
}

// TITLES.C do_registered_end_game. One current screen, one mutable raster,
// and one reusable texture, owned only while the final solo sequence plays.
internal sealed class MineEnding : IDisposable
{
	readonly string[] _lines;
	readonly byte[] _portrait;
	readonly Color32[] _ink = new Color32[4];
	readonly Color32[] _palette = new Color32[256];
	readonly Color32[] _pixels = new Color32[320 * 200];
	readonly int[] _width = new int[128];
	readonly byte[] _glyph = new byte[128 * 5];
	Color32[] _background;
	int _line, _column, _x, _y, _color, _fade;
	bool _wait, _leaving;
	double _next;
	const double Delay = 1834 / 65536.0; // KEY_DELAY_DEFAULT, two integer half waits.
	int Left => Section == 2 ? 23 : 5;
	int Top => Section == 2 ? 40 : 5;
	internal int Section { get; private set; }
	internal int Page { get; private set; }
	internal Texture Screen { get; private set; }

	internal MineEnding( string[] lines, byte[] font, byte[] portrait )
	{
		_lines = lines;
		_portrait = portrait;
		if ( !PyroHud.ReadFont( font, _width, _glyph ) || lines.Length == 0 || lines[0] != "$S1" )
			throw new InvalidDataException( "Invalid ending resources" );
		_line = 1;
		OpenScreen();
		Screen = Texture.Create( 320, 200 ).WithName( "Descent endgame" ).WithData( _pixels ).Finish();
	}

	void OpenScreen()
	{
		Section++;
		var image = GameMount.Current.ReadEndingScreen( Section );
		if ( image is not { Length: >= 897 } || image[^769] != 12 ) throw new InvalidDataException( "Missing PCX palette" );
		byte Channel( int i ) => (byte)((image[image.Length - 768 + i] >> 2) * 255 / 63);
		for ( int i = 0; i < 256; i++ ) _palette[i] = new( Channel( i * 3 ), Channel( i * 3 + 1 ), Channel( i * 3 + 2 ), 255 );
		Color32 Nearest( int red, int green, int blue )
		{
			int best = int.MaxValue, slot = 0;
			for ( int i = 0; i < 254; i++ )
			{
				int p = image.Length - 768 + 3 * i;
				int r = red - (image[p] >> 2), g = green - (image[p + 1] >> 2), b = blue - (image[p + 2] >> 2);
				int dist = r * r + g * g + b * b;
				if ( dist < best ) { best = dist; slot = i; }
			}
			return _palette[slot];
		}
		_ink[0] = Nearest( 0, 19, 0 ); _ink[1] = Nearest( 0, 54, 0 );
		_ink[2] = Nearest( 14, 14, 14 ); _ink[3] = Nearest( 42, 38, 32 );
		_background = MineScorePage.Background( image, _palette );
		if ( Section == 2 )
			for ( int i = 0; i < _portrait.Length; i++ )
				if ( _portrait[i] != 255 ) _background[(45 + i / 64) * 320 + 220 + i % 64] = _palette[_portrait[i]];
		_fade = 0;
		_leaving = false;
		_color = 0;
		BeginPage();
	}

	void BeginPage()
	{
		_background.CopyTo( _pixels, 0 );
		_x = Left; _y = Top;
		_wait = false; _column = 0;
		_next = Time.NowDouble + Delay;
		Page++;
	}

	void Letter( char c )
	{
		if ( c >= 128 || _width[c] == 0 ) throw new InvalidDataException( "Invalid ending glyph" );
		for ( int ink = 0; ink < 2; ink++ )
			for ( int row = 0; row < 5 && _y + row < 200; row++ )
				for ( int col = 0; col < _width[c] && _x + col + ink < 320; col++ )
					if ( (_glyph[c * 5 + row] & (128 >> col)) != 0 )
						_pixels[(_y + row) * 320 + _x + col + ink] = _ink[_color + ink];
		_x += _width[c];
		if ( _x > Left + (Section == 2 ? 320 : 300) ) { _x = Left; _y += 8; }
	}

	// Stop on the next $P or $S. A press while typing reveals only this page.
	internal bool Tick( double now, bool advance, bool escape )
	{
		if ( escape ) return true;
		if ( _leaving )
		{
			if ( --_fade > 0 ) return false;
			if ( Section == 3 ) return true;
			_line++;
			OpenScreen();
			Upload();
			return false;
		}
		if ( _fade < 32 )
		{
			_fade++;
			_next = now + Delay;
			return false;
		}
		if ( _wait )
		{
			if ( !advance && now < _next ) return false;
			if ( _lines[_line] == "$P" )
			{
				_line++;
				BeginPage();
				Upload();
			}
			else _leaving = true;
			return false;
		}
		bool dirty = false;
		while ( advance || now >= _next )
		{
			if ( _line >= _lines.Length ) throw new InvalidDataException( "Missing ending terminator" );
			var line = _lines[_line];
			if ( line.StartsWith( '$' ) )
			{
				if ( line == "$P" || line == (Section switch { 1 => "$S2", 2 => "$S3", _ => "$S4" }) )
				{
					_wait = true;
					_next = now + 300;
					break;
				}
				if ( line == "$C1" || line == "$C2" ) _color = line == "$C1" ? 0 : 2;
				else if ( line != "$Bendguy" || Section != 2 ) throw new InvalidDataException( "Invalid ending directive" );
				_line++;
				continue;
			}
			if ( _column == line.Length )
			{
				_line++; _column = 0; _x = Left; _y += 8;
				continue;
			}
			Letter( line[_column++] );
			dirty = true;
			_next += Delay;
		}
		if ( dirty ) Upload();
		return false;
	}

	void Upload() => Screen.Update<Color32>( _pixels, 0, 0, 320, 200 );
	internal Color Tint => new( _fade / 32f, _fade / 32f, _fade / 32f, 1 );
	public void Dispose() { Screen?.Dispose(); Screen = null; }
}
