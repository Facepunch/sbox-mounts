using System;
using Sandbox.Rendering;

namespace Descent;

public partial class GameMount
{
	internal PyroWindow Window = new();
	internal byte[] ReadStatusTile() => ReadHogEntry( "statback.pcx" );
	internal PyroHud Cockpit { get; private set; }
	internal PyroHud GetCockpit() => Cockpit ??= new PyroHud( this, ReadHogEntry( "font3-1.fnt" ) );
}

// One lazy cockpit per mount. Its screen-space textures always use the full PIG raster.
// Layout from the restored descent_hud.lua, source 320x200 coordinates.
internal sealed class PyroHud : IDisposable
{
	readonly Texture[] _art = new Texture[71];
	readonly int[] _indices = new int[24];
	readonly int[] _width = new int[128];
	readonly Texture _font;
	static readonly string[] Guns = ["LASER", "VULCAN", "SPREAD", "PLASMA", "FUSION"];
	static readonly string[] Ordnance = ["CONC", "HOMING", "PROX", "SMART", "MEGA"];
	static readonly string[] Levels = ["LEVEL 1", "LEVEL 2", "LEVEL 3", "LEVEL 4"];

	internal PyroHud( GameMount owner, byte[] font )
	{
		Array.Fill( _indices, -1 );
		var images = owner.Pig.Bitmaps;
		for ( int i = 0; i < images.Count; i++ )
		{
			var b = images[i];
			int slot = b.Name switch
			{
				"status" => 23,
				"cockpit" => 0,
				"gauge03" => 1,
				"gauge04" => 2,
				"gauge01" when b.IsAnimated && b.Frame < 10 => 3 + b.Frame,
				"gauge06" when !b.IsAnimated => 13,
				"gauge07" when !b.IsAnimated => 14,
				"gauge08" when !b.IsAnimated => 15,
				"gauge09" when !b.IsAnimated => 16,
				"gauge10" when !b.IsAnimated => 17,
				"gauge11" when !b.IsAnimated => 18,
				"gauge12" when !b.IsAnimated => 19,
				"gauge13" when !b.IsAnimated => 20,
				"gauge14" when !b.IsAnimated => 21,
				"gauge15" when !b.IsAnimated => 22,
				_ => -1
			};
			if ( slot < 0 ) continue;
			// Keep these out of the world texture mip chain. Even point sampling
			// cannot recover detail if a smaller mip is resident.
			_indices[slot] = i;
		}
		Span<byte> glyphs = stackalloc byte[128 * 5];
		if ( !ReadFont( font, _width, glyphs ) ) return;
		var pixels = new Color32[128 * 64];
		for ( int c = 0; c < 128; c++ )
			for ( int y = 0; y < 5; y++ )
				for ( int x = 0; x < _width[c]; x++ )
					if ( (glyphs[c * 5 + y] & (128 >> x)) != 0 )
						pixels[((c / 16) * 8 + y) * 128 + (c % 16) * 8 + x] = new Color32( 255, 255, 255, 255 );
		_font = Texture.Create( 128, 64 ).WithName( "Descent FONT3-1" ).WithData( pixels ).Finish();
	}


	internal static bool ReadFont( byte[] font, int[] widthsOut, Span<byte> glyphs )
	{
		// 2D/FONT.C gr_init_font: proportional monochrome glyphs, offsets relative to grs_font.
		if ( font is not { Length: >= 36 } || !font.AsSpan( 0, 4 ).SequenceEqual( "PSFN"u8 )
			|| BitConverter.ToInt16( font, 10 ) != 5 || (font[12] & 3) != 2 ) return false;
		int data = 8 + BitConverter.ToInt32( font, 20 ), widths = 8 + BitConverter.ToInt32( font, 28 );
		for ( int c = font[16]; c <= font[17] && c < 128; c++ )
		{
			int w = widths + 2 * (c - font[16]);
			if ( w < 0 || w > font.Length - 2 || data < 0 || data > font.Length - 5 ) return false;
			int width = widthsOut[c] = BitConverter.ToInt16( font, w );
			if ( width is < 1 or > 8 ) return false;
			font.AsSpan( data, 5 ).CopyTo( glyphs.Slice( c * 5, 5 ) );
			data += 5;
		}
		return true;
	}

	static Texture Bitmap( GameMount owner, int i )
	{
		var b = owner.Pig.Bitmaps[i];
		var palette = owner.Palette;
		var indices = owner.Pig.DecodeBitmap( b );
		var rgba = new Color32[indices.Length];
		for ( int pixel = 0; pixel < indices.Length; pixel++ )
			if ( indices[pixel] != PigFile.TransparentIndex )
				rgba[pixel] = palette[indices[pixel]];
		return Texture.Create( b.Width, b.Height ).WithName( $"Descent HUD {i}" ).WithData( rgba ).Finish();
	}

	Texture Art( int id )
	{
		if ( _art[id] is { } found ) return found;
		var owner = GameMount.Current;
		int index = id < _indices.Length ? _indices[id] : owner.Pig.GaugeBitmap( id );
		return (uint)index < owner.Pig.Bitmaps.Count ? _art[id] = Bitmap( owner, index ) : null;
	}

	Texture Border()
	{
		if ( _art[24] is { } found ) return found;
		var owner = GameMount.Current;
		var raw = owner.ReadStatusTile();
		if ( raw == null ) return _art[24] = Texture.Create( 1, 1 ).WithData( new Color32[] { Color.Black } ).Finish();
		var tile = MineScorePage.Background( raw, owner.Palette, 64, 64 );
		var pixels = new Color32[320 * 200];
		for ( int i = 0; i < pixels.Length; i++ ) pixels[i] = tile[((i / 320) % 64) * 64 + i % 64];
		return _art[24] = Texture.Create( 320, 200 ).WithName( "Descent window border" ).WithData( pixels ).Finish();
	}
	public void Dispose()
	{
		foreach ( var texture in _art ) texture?.Dispose();
		Array.Clear( _art );
		_font?.Dispose();
	}

	internal void Label( Painter p, ReadOnlySpan<char> text, int x, int y, Color color, bool center = false, int gap = 1 )
	{
		if ( _font is null ) return;
		if ( center )
		{
			int total = 0;
			foreach ( char c in text ) total += _width[c < 128 ? c : '?'] + gap;
			x -= (total + (gap == 0 ? 1 : 0)) / 2;
		}
		foreach ( char glyph in text )
		{
			char c = glyph < 128 ? glyph : '?';
			using var scope = p.Scope();
			p.Clip( new Rect( x, y, _width[c], 5 ), default );
			p.Texture( _font, new Rect( x - (c % 16) * 8, y - (c / 16) * 8, 128, 64 ), color, FilterMode.Point );
			x += _width[c] + gap;
		}
	}


	void Fit( Painter p, ReadOnlySpan<char> text, int x, int y, int width, Color color, float anchor = 0 )
	{
		int size = 0;
		foreach ( char ch in text ) size += _width[ch < 128 ? ch : '?'];
		if ( size == 0 ) return;
		using var scope = p.Scope();
		p.Translate( x + (width - Math.Min( size, width )) * anchor, y );
		p.Scale( Math.Min( 1, width / (float)size ), 1 );
		Label( p, text, 0, 0, color, false, 0 );
	}

	void Number( Painter p, int n, int x, int y, int width, Color color, float anchor = 0.5f )
	{
		Span<char> buffer = stackalloc char[12];
		if ( n.TryFormat( buffer, out int count ) ) Fit( p, buffer[..count], x, y, width, color, anchor );
	}

	void Image( Painter p, int i, int x, int y )
	{
		if ( Art( i ) is { } t )
			p.Texture( t, new Rect( x, y, t.Width, t.Height ), Color.White, FilterMode.Point );
	}

	static readonly Color Green = new( 0, 0.94f, 0 ), Amber = new( 1, 0.77f, 0.25f );
	const float Scale = PyroWindow.Scale;
	static int VulcanAmmo( PyroGX ship ) => (int)((long)ship.Vulcan * (0x198300 / 2) / 65536);
	static int ShieldFrame( PyroGX ship ) => 12 - Math.Clamp( (int)ship.Shields / 10, 0, 9 );

	void Cockpit( Painter p, PyroGX ship )
	{
		// Keep the canopy attached to all four screen edges. Only the outer
		// struts stretch. The entire instrument cluster uses one uniform scale.
		for ( int row = 0; row < 2; row++ )
			for ( int col = 0; col < 3; col++ )
			{
				float side = 16 + 32 * Scale;
				float x = col == 0 ? 0 : col == 1 ? side : 320 - side;
				float sx = col == 1 ? Scale : side / 32;
				float sy = row == 0 ? 128f / 120 : Scale;
				using var part = p.Scope();
				p.Clip( new Rect( x, row == 0 ? 0 : 128, col == 1 ? 320 - 2 * side : side, row == 0 ? 128 : 72 ), default );
				if ( Art( 0 ) is { } t ) p.Texture( t, new Rect( x - (col == 0 ? 0 : col == 1 ? 32 : 288) * sx,
					row == 0 ? 0 : 20, 320 * sx, 200 * sy ), Color.White, FilterMode.Point );
			}
		using var scope = p.Scope();
		p.Translate( 16, 20 );
		p.Scale( Scale, Scale );
		float length = Math.Clamp( ship.Energy / 100, 0, 1 ) * 64;
		if ( length > 0 )
		{
			using ( p.Scope() ) { p.Clip( new Rect( 70, 131, length, 8 ), default ); Image( p, 1, 70, 131 ); }
			using ( p.Scope() ) { p.Clip( new Rect( 254 - length, 131, length, 8 ), default ); Image( p, 2, 190, 131 ); }
		}
		Image( p, ShieldFrame( ship ), 146, 155 );
		Image( p, 13 + ship.Primary, 64, 154 );
		Image( p, 18 + ship.Secondary, 234, 154 );
		int energy = (int)(ship.Energy + 0.5f);
		Number( p, energy, 155, 132, 18, Amber );
		Number( p, (int)ship.Shields, 154, 145, 20, Green );
		Fit( p, "SHIELDS", 148, 190, 32, Green, 0.5f );
		WeaponText( p, ship, 88, 158, 30 );
		if ( ship.Primary == 0 && ship.Quad ) Fit( p, "QUAD", 86, 179, 26, Amber, 0.5f );
		else Number( p, ship.Primary == 1 ? VulcanAmmo( ship ) : energy, 86, 179, 26, Amber );
		Fit( p, Ordnance[ship.Secondary], 204, 158, 28, Green );
		Number( p, ship.Missiles, 203, 179, 24, ship.Missiles > 0 ? Green : Amber );
		if ( ship.Charge > 0 )
		{
			Span<char> buffer = stackalloc char[12];
			if ( ship.Charge.TryFormat( buffer, out int count, "F1", System.Globalization.CultureInfo.InvariantCulture ) )
				Fit( p, buffer[..count], 153, 166, 22, ship.Charge > 2 ? Amber : Green, 0.5f );
		}
	}

	void WeaponText( Painter p, PyroGX ship, int x, int y, int w )
	{
		Fit( p, Guns[ship.Primary], x, y, w, Green );
		Fit( p, ship.Primary == 0 ? Levels[ship.LaserLevel] : ship.Primary == 1 ? "AMMO" : "ENERGY", x, y + 8, w, Green );
	}

	void Overlay( Painter p, PyroGX ship, PyroWindow window )
	{
		var level = ship.SimulationOwner;
		bool chaos = level.IsValid() && level.TotalChaos;
		bool multi = chaos || (Networking.IsActive && Connection.All.Count > 1);
		int score = chaos ? ship.Kills : !multi && level.IsValid() ? level.CampaignScore : ship.PreviousPoints + ship.PlayerPoints;
		int lives = multi ? ship.Deaths : (level.IsValid() ? level.Lives( ship, false ) : 3 + ship.ExtraLives) - 1;
		int energy = (int)(ship.Energy + 0.5f);
		int ammo = VulcanAmmo( ship );
		if ( !window.Status )
		{
			var pilot = ship.GetOccupant();
			bool blink = (Time.Now % 1) >= 0.5f;
			if ( pilot.IsValid() && pilot.GetComponent<DescentCloak>() is { } cloak &&
				cloak.Remaining > 0 && (cloak.Remaining > 3 || blink) )
				Fit( p, "CLOAKED", 2, multi ? 128 : 144, 65, Green );
			if ( ship.HudInvulnerability > 0 && (ship.HudInvulnerability > 4 || blink) )
				Fit( p, "INVULNERABLE", 2, multi ? 120 : 136, 72, Green );
			// Leave the lower corners free for the stock Sandbox health panel.
			int y = multi ? 152 : 160;
			Fit( p, "SHIELDS", 2, y, 38, Green );
			Number( p, (int)ship.Shields, 41, y, 20, Green, 0 );
			Fit( p, "ENERGY", 2, y + 8, 38, Green );
			Number( p, energy, 41, y + 8, 20, Green, 0 );
			if ( ship.Primary == 0 && ship.Quad ) Fit( p, "QUAD", 204, y, 30, Green, 1 );
			Fit( p, Guns[ship.Primary], ship.Primary < 2 ? 236 : 277, y, 38, Green, 1 );
			if ( ship.Primary == 0 ) Fit( p, Levels[ship.LaserLevel], 276, y, 39, Green, 1 );
			else if ( ship.Primary == 1 ) Number( p, ammo, 276, y, 39, Green, 1 );
			Fit( p, Ordnance[ship.Secondary], 243, y + 8, 52, Green, 1 );
			Number( p, ship.Missiles, 296, y + 8, 19, Green, 1 );
			for ( int i = 0; i < 3; i++ ) if ( (ship.HudKeys & (2 << i)) != 0 ) Image( p, 68 + i, 2 + i * 8, 24 );
		}
		using var scope = p.Scope();
		if ( window.Status )
		{
			var r = window.View;
			if ( Border() is { } tile )
			{
				void Strip( Painter p, Rect area )
				{
					if ( area.Width <= 0 || area.Height <= 0 ) return;
					using var part = p.Scope();
					p.Clip( area, default );
					p.Texture( tile, new Rect( 0, 0, 320, 200 ), Color.White, FilterMode.Point );
				}
				Strip( p, new Rect( 0, 0, 320, r.Top ) );
				Strip( p, new Rect( 0, r.Bottom, 320, 200 - r.Bottom ) );
				Strip( p, new Rect( 0, r.Top, r.Left, r.Height ) );
				Strip( p, new Rect( r.Right, r.Top, 320 - r.Right, r.Height ) );
			}
			p.Translate( 16, 20 );
			p.Scale( Scale, Scale );
			Image( p, 23, 0, 147 );
			for ( int i = 0; i < 3; i++ ) Image( p, ((ship.HudKeys & (2 << i)) != 0 ? 30 : 33) + i, 11, 153 + i * 16 );
			int cut = (100 - Math.Clamp( energy, 0, 100 )) * 41 / 100;
			p.Fill = Color.Black;
			p.Rect( new Rect( 98, 155, 16, 41 ) );
			if ( cut < 41 ) { using var bar = p.Scope(); p.Clip( new Rect( 98, 155 + cut, 16, 41 - cut ), default ); Image( p, 36, 98, 155 ); }
			Number( p, energy, 98, 190, 16, Amber );
			Image( p, ShieldFrame( ship ), 123, 163 );
			Image( p, 38 + Math.Clamp( ship.PlayerSlot, 0, 7 ), 128, 168 );
			Number( p, (int)ship.Shields, 130, 156, 21, Green );
			Image( p, 13 + ship.Primary, 35, 154 );
			WeaponText( p, ship, 58, 157, 29 );
			if ( ship.Primary == 1 ) Number( p, ammo, 58, 172, 29, Amber );
			if ( ship.Primary == 0 && ship.Quad ) Fit( p, "QUAD", 58, 172, 29, Amber );
			Image( p, 18 + ship.Secondary, 198, 154 );
			Fit( p, Ordnance[ship.Secondary], 171, 157, 27, Green );
			Number( p, ship.Missiles, 171, 171, 27, Green );
		}
		int x = window.Status ? 237 : 250, line = window.Status ? 158 : 3;
		Fit( p, chaos ? "KILLS" : "SCORE", x, line, 27, Green );
		Number( p, score, x + 28, line, 36, Green, 1 );
		x = window.Status ? 237 : 10;
		line = window.Status ? 186 : 3;
		if ( multi ) Fit( p, "DEATHS", x, line, 32, Green );
		else if ( lives > 0 ) Image( p, 37, x, line - 1 );
		if ( multi || lives > 0 ) Number( p, lives, x + (multi ? 34 : 14), line, 25, Green, 0 );
	}

	readonly PyroWindow _chaseHud = FullScreen();
	static PyroWindow FullScreen()
	{
		var window = new PyroWindow();
		window.Change( 1 );
		return window;
	}

	internal void Draw( CameraComponent camera, PyroGX ship, Vector2? chaseAim )
	{
		using var p = camera.BeginHud();
		p.Scale( p.Bounds.Width / 320, p.Bounds.Height / 200 );
		var window = chaseAim.HasValue ? _chaseHud : GameMount.Current.Window;
		if ( window.Cockpit ) Cockpit( p, ship );
		else Overlay( p, ship, window );
		var view = window.View;
		int y = (int)view.Top + (window.Status ? 3 : 10);
		int left = (int)view.Left + 3, width = (int)view.Width - 6;
		if ( !chaseAim.HasValue && ship.HudHint ) { Fit( p, "Press F3 to return to Cockpit mode", left, y, width, Green, 0.5f ); y += 6; }
		if ( GameMount.Current.MineMessages is { } messages )
			for ( int queue = ship.HudMessages; queue != 0; queue >>= 8, y += 6 )
				Fit( p, messages[queue & 255], left, y, width, Green, 0.5f );
		int seconds = ship.CountdownSeconds;
		if ( seconds is >= 0 and < 127 )
		{
			Span<char> timer = stackalloc char[7];
			timer[0] = 'T'; timer[1] = '-';
			seconds.TryFormat( timer[2..], out int digits );
			timer[2 + digits] = ' '; timer[3 + digits] = 's';
			Label( p, timer[..(4 + digits)], 160, Math.Max( y, (int)view.Top + (window.Cockpit ? 25 : 20) ), Green, true, 0 );
		}
		var center = chaseAim ?? view.Center;
		p.Translate( center.x - 160, center.y - 100 );
		p.Fill = Green;
		p.Rect( new Rect( 157, 100, 2, 1 ) );
		p.Rect( new Rect( 162, 100, 2, 1 ) );
		p.Rect( new Rect( 160, 98, 1, 1 ) );
		p.Rect( new Rect( 160, 102, 1, 1 ) );
	}
}

internal sealed partial class PigFile
{
	internal int GaugeBitmap( int id ) => U16( ObjBitmapOffset - 8 * MaxPolygonModels - 2 * MaxGaugeBitmaps + 2 * id ) - 1;
}
