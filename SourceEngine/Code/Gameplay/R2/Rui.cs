using System;
using System.Buffers.Binary;
using Sandbox.UI;

namespace Source1.R2;

/// <summary>
/// One RUI instance: its asset, its data block (defaults, then arguments, then what its code computes), the transform sizes
/// its code sets and the images and strings it names. The API is the one ui.dll's functions call through their first
/// argument: 0x78 an image by name, 0x38 a formatted string, 0x18 the size buffer, 0x20 a text job's measured size, 0x60 a
/// random number, 0x88 a random number in a range; the instance's time is at 0x98 of the second.
/// </summary>
internal sealed class RuiState
{
	public readonly RuiAsset Asset;
	public readonly byte[] Data;
	/// <summary>Width and height per transform, in canvas pixels.</summary>
	public readonly Vector2[] Sizes;
	readonly List<string> _images = [];
	readonly List<string> _strings = [];
	public float Time;

	public RuiState( RuiAsset asset )
	{
		Asset = asset;
		Data = new byte[Math.Max( asset.DataSize, asset.Defaults.Length )];
		asset.Defaults.CopyTo( Data, 0 );
		Sizes = new Vector2[asset.Transforms.Length];
	}

	public float F( int at ) => BinaryPrimitives.ReadSingleLittleEndian( Data.AsSpan( at ) );
	public void F( int at, float value ) => BinaryPrimitives.WriteSingleLittleEndian( Data.AsSpan( at ), value );
	public int I( int at ) => BinaryPrimitives.ReadInt32LittleEndian( Data.AsSpan( at ) );
	public void I( int at, int value ) => BinaryPrimitives.WriteInt32LittleEndian( Data.AsSpan( at ), value );
	public bool B( int at ) => Data[at] != 0;
	/// <summary>Several floats from <paramref name="at"/> on, as the code's vector stores write them.</summary>
	public void F( int at, params float[] values )
	{
		for ( var i = 0; i < values.Length; i++ ) F( at + i * 4, values[i] );
	}

	public bool HasArg( string name ) => Asset.Args.ContainsKey( name );
	public void Arg( string name, float value )
	{
		if ( !Asset.Args.TryGetValue( name, out var arg ) ) return;
		// 4 is an int, 3 a bool, 5 a float.
		if ( arg.Type == 4 ) I( arg.Offset, (int)value );
		else if ( arg.Type == 3 ) Data[arg.Offset] = (byte)(value != 0 ? 1 : 0);
		else F( arg.Offset, value );
	}

	public void Image( int at, string name )
	{
		var index = _images.IndexOf( name );
		if ( index < 0 ) { _images.Add( name ); index = _images.Count - 1; }
		I( at, index + 1 );
	}
	public string ImageAt( int at ) => I( at ) is var i and > 0 && i <= _images.Count ? _images[i - 1] : null;

	public void Text( int at, string text )
	{
		var index = _strings.IndexOf( text );
		if ( index < 0 ) { _strings.Add( text ); index = _strings.Count - 1; }
		I( at, index + 1 );
		if ( _strings.Count > 64 ) _strings.RemoveRange( 0, 32 );
	}
	public string TextAt( int at ) => I( at ) is var i and > 0 && i <= _strings.Count ? _strings[i - 1] : "";

	public void Size( int transform, float width, float height ) => Sizes[transform] = new( width, height );
	/// <summary>A text job's string at its style's font and size, as the transform's size.</summary>
	public void Measure( int transform, int jobOffset )
	{
		var job = Asset.Jobs.FirstOrDefault( j => j.Offset == jobOffset && j.Type == 0 );
		if ( job.Words is null ) return;
		Sizes[transform] = RuiText.Measure( this, job );
	}

	/// <summary>A "#TOKEN" from the game's English strings (resource/r1_english.txt, UTF-16 "key" "value" pairs); other text as is.</summary>
	public string Localize( string text )
	{
		if ( string.IsNullOrEmpty( text ) || text[0] != '#' ) return text ?? "";
		if ( _english is null )
		{
			var english = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			if ( Sandbox.Mounting.Directory.Get( "r2" ) is SourceGameMount mount && mount.TryOpenContentFile( "resource/r1_english.txt", out var stream ) )
			{
				using var reader = new StreamReader( stream, System.Text.Encoding.Unicode, true );
				foreach ( System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches( reader.ReadToEnd(), "\"([^\"]+)\"\\s+\"([^\"]*)\"" ) )
					english.TryAdd( m.Groups[1].Value, m.Groups[2].Value );
			}
			_english = english;
		}
		return _english.TryGetValue( text[1..], out var value ) ? value : text;
	}
	static Dictionary<string, string> _english;

	public float Random() => System.Random.Shared.NextSingle();
	public float Random( float min, float max ) => min + System.Random.Shared.NextSingle() * (max - min);
	public static float Frac( float x ) => x - MathF.Floor( x );
}

/// <summary>
/// Draws a RUI instance onto a canvas rect the way RUI lays it out: the first three transforms are the canvas; op 4 places a
/// rect of its size-buffer size at a point of its parent (in the parent's 0-1 space), aligned on it; op 7 spans two such points;
/// rotations turn a rect about a pivot (turns, clockwise). Image jobs draw a crop of their rect (0-1, cutting the image with it)
/// with the rect's UVs; text jobs write a string in their style's font. Style colours are linear, painted as sRGB.
/// </summary>
internal static class RuiRenderer
{
	readonly record struct Placed( Rect Rect, float Turns, Vector2 Pivot );

	/// <summary>Colours stay linear for a float target (the counters' screens) and are encoded for the HUD otherwise.</summary>
	static bool _linear;

	/// <summary>Target pixels per canvas pixel for the RUI being drawn, so text is rasterised at the size it lands at.</summary>
	internal static float PixelScale { get; private set; } = 1;

	public static void Draw( Painter painter, RuiState s, Rect target, bool linear = false )
	{
		_linear = linear;
		var a = s.Asset;
		var scale = target.Size / a.Size;
		PixelScale = Math.Max( scale.x, scale.y );
		var rects = new Placed[a.Transforms.Length];
		var canvas = new Placed( new Rect( 0, 0, a.Size.x, a.Size.y ), 0, new Vector2( 0.5f ) );
		Vector2 Point( int parent, int x, int y ) =>
			(parent >= 0 && parent < rects.Length && parent > 2 ? rects[parent].Rect : canvas.Rect) is var r ? r.Position + new Vector2( s.F( x ), s.F( y ) ) * r.Size : default;
		for ( var t = 0; t < rects.Length; t++ )
		{
			if ( a.Transforms[t] is not { } tf ) { rects[t] = canvas; continue; }
			var w = tf.Words;
			if ( tf.Kind == 7 )
			{
				var p0 = Point( w[0], w[1], w[2] );
				var p1 = Point( w[3], w[4], w[5] );
				rects[t] = new( new Rect( Vector2.Min( p0, p1 ), Vector2.Max( p0, p1 ) - Vector2.Min( p0, p1 ) ), 0, new Vector2( 0.5f ) );
				continue;
			}
			var size = s.Sizes[t];
			var at = Point( w[0], w[1], w[2] ) - new Vector2( s.F( w[3] ), s.F( w[4] ) ) * size;
			rects[t] = new( new Rect( at, size ), 0, new Vector2( 0.5f ) );
		}
		foreach ( var r in a.Rotations )
			if ( r.Transform < rects.Length )
				rects[r.Transform] = rects[r.Transform] with { Turns = s.F( r.Turns ), Pivot = new( s.F( r.PivotX ), s.F( r.PivotY ) ) };

		using var scope = painter.Scope();
		painter.Translate( target.Position );
		painter.Scale( scale );
		foreach ( var job in a.Jobs )
		{
			var placed = rects[Math.Min( job.Words[1], rects.Length - 1 )];
			using var jobScope = painter.Scope();
			if ( placed.Turns != 0 )
			{
				var pivot = placed.Rect.Position + placed.Pivot * placed.Rect.Size;
				painter.Translate( pivot );
				painter.Rotate( placed.Turns * 360 );
				painter.Translate( -pivot );
			}
			if ( job.Type == 1 ) DrawImage( painter, s, job, placed.Rect );
			else RuiText.Draw( painter, s, job, placed.Rect );
		}
	}

	/// <summary>[1] transform, [2] image, [4..7] crop, [8..11] UVs, last the style.</summary>
	static void DrawImage( Painter painter, RuiState s, RuiAsset.Job job, Rect rect )
	{
		var w = job.Words;
		if ( s.ImageAt( w[2] ) is not { } name ) return;
		var style = s.Asset.Styles.ElementAtOrDefault( w[^1] );
		var color = style is null ? Color.White : Linear( s.F( style[1] ), s.F( style[2] ), s.F( style[3] ), s.F( style[4] ) );
		if ( color.a <= 0.002f ) return;
		var crop0 = new Vector2( s.F( w[4] ), s.F( w[5] ) );
		var crop1 = new Vector2( s.F( w[6] ), s.F( w[7] ) );
		var uv0 = new Vector2( s.F( w[8] ), s.F( w[9] ) );
		var uv1 = new Vector2( s.F( w[10] ), s.F( w[11] ) );
		var drawn = new Rect( rect.Position + crop0 * rect.Size, (crop1 - crop0) * rect.Size );
		var a = Vector2.Lerp( uv0, uv1, crop0 );
		var b = Vector2.Lerp( uv0, uv1, crop1 );
		RuiImages.Draw( painter, name, drawn, a, b, color );
	}

	/// <summary>A RUI colour (linear) as painted.</summary>
	public static Color Linear( float r, float g, float b, float a )
	{
		static float Encode( float x ) => x <= 0.0031308f ? Math.Max( x, 0 ) * 12.92f : 1.055f * MathF.Pow( x, 1 / 2.4f ) - 0.055f;
		if ( _linear ) return new Color( Math.Max( r, 0 ), Math.Max( g, 0 ), Math.Max( b, 0 ), Math.Clamp( a, 0, 1 ) );
		return new Color( Encode( r ), Encode( g ), Encode( b ), Math.Clamp( a, 0, 1 ) );
	}
}

/// <summary>
/// HUD images drawn straight from their atlas: the part of the image's frame the atlas rect covers (the atlas trims empty
/// margins), with the UVs scaled into that rect. "white" is a white quad.
/// </summary>
internal static class RuiImages
{
	public static void Draw( Painter painter, string name, Rect rect, Vector2 uv0, Vector2 uv1, Color color )
	{
		if ( rect.Width == 0 || rect.Height == 0 ) return;
		if ( name.Equals( "white", StringComparison.OrdinalIgnoreCase ) )
		{
			Quad( painter, rect, null, default, default, color );
			return;
		}
		if ( Mount() is not { } assets || !assets.TryGetUiImage( name, out var image ) || assets.LoadTexture( image.Atlas ) is not { } atlas )
			return;
		// The frame's covered part, in 0-1 of the frame, and the atlas rect it maps to.
		var cover0 = new Vector2( -image.Crop.x, -image.Crop.y );
		var cover1 = new Vector2( image.Crop.z, image.Crop.w );
		// The drawn rect shrinks with the UVs it keeps; a reversed range mirrors. UVs past 0-1 repeat the image (a row of rounds,
		// a scrolling bleed): each whole-image cell is drawn on its own, as the atlas can't wrap.
		var span = uv1 - uv0;
		Vector2 At( Vector2 uv ) => rect.Position + new Vector2( span.x == 0 ? 0 : (uv.x - uv0.x) / span.x, span.y == 0 ? 0 : (uv.y - uv0.y) / span.y ) * rect.Size;
		Vector2 Atlas( Vector2 uv ) => new Vector2( image.Uv.x, image.Uv.y ) + (uv - cover0) / (cover1 - cover0) * new Vector2( image.Uv.z, image.Uv.w );
		var min = Vector2.Min( uv0, uv1 );
		var max = Vector2.Max( uv0, uv1 );
		var mirror = new Vector2( span.x < 0 ? -1 : 1, span.y < 0 ? -1 : 1 );
		for ( var cy = MathF.Floor( min.y ); cy < max.y && cy < min.y + 64; cy++ )
			for ( var cx = MathF.Floor( min.x ); cx < max.x && cx < min.x + 64; cx++ )
			{
				var cell = new Vector2( cx, cy );
				var lo = Vector2.Max( min, cell + cover0 );
				var hi = Vector2.Min( max, cell + cover1 );
				if ( lo.x >= hi.x || lo.y >= hi.y ) continue;
				var p0 = At( lo );
				var p1 = At( hi );
				var drawn = new Rect( Vector2.Min( p0, p1 ), Vector2.Max( p0, p1 ) - Vector2.Min( p0, p1 ) );
				Quad( painter, drawn, atlas, Atlas( lo - cell ), Atlas( hi - cell ), color, mirror );
			}
	}

	static void Quad( Painter painter, Rect rect, Texture atlas, Vector2 a0, Vector2 a1, Color color, Vector2? mirror = null )
	{
		using var scope = painter.Scope();
		if ( mirror is { } m && m != Vector2.One )
		{
			var center = rect.Center;
			painter.Translate( center );
			painter.Scale( m );
			painter.Translate( -center );
		}
		painter.Stroke = Stroke.None;
		if ( atlas is null )
			painter.Fill = Fill.Solid( color );
		else
		{
			var size = rect.Size / (a1 - a0);
			painter.Fill = Fill.Image( atlas, color, Length.Pixels( size.x ), Length.Pixels( size.y ), Length.Pixels( -a0.x * size.x ), Length.Pixels( -a0.y * size.y ) );
		}
		painter.Rect( rect );
	}

	internal static RespawnAssets Mount() => (Sandbox.Mounting.Directory.Get( "r2" ) as Mount)?.Assets;
}

/// <summary>
/// RUI text: a text job ([1] transform, [2] style in its low byte, [4] string) in its style's face ([15], a font id), size ([20], canvas pixels)
/// and width scale ([21]), coloured by the style's first colour ([1..4]). Glyphs come from the font atlas's distance field,
/// rasterised per glyph at the pixel size they are drawn at (rounded up to a size step), with edges antialiased over one
/// output pixel. The second and third colours (glow and shadow) aren't drawn.
/// </summary>
internal static class RuiText
{
	static readonly Dictionary<(int Font, int Codepoint, int PixelsPerEm), (Texture Texture, RuiFont.Glyph Glyph)> Glyphs = [];

	/// <summary>The em sizes glyphs are rasterised at; a glyph uses the first at least as large as it is drawn.</summary>
	static readonly int[] EmSteps = [16, 24, 32, 48, 64, 96, 128, 192, 256, 384, 512];

	static (RuiFont Font, float Size, float Stretch, Color Color) Style( RuiState s, RuiAsset.Job job )
	{
		// The style is the low byte (the L-STAR's jobs carry 0x0404).
		var style = s.Asset.Styles.ElementAtOrDefault( job.Words[2] & 0xff );
		if ( style is null || style[0] != 0 ) return default;
		var font = RuiImages.Mount()?.GetRuiFont( style[15] );
		return (font, s.F( style[20] ), s.F( style[21] ) is var k and > 0 ? k : 1, RuiRenderer.Linear( s.F( style[1] ), s.F( style[2] ), s.F( style[3] ), s.F( style[4] ) ));
	}

	public static Vector2 Measure( RuiState s, RuiAsset.Job job )
	{
		var (font, size, stretch, _) = Style( s, job );
		if ( font is null ) return default;
		var width = 0f;
		foreach ( var c in s.TextAt( job.Words[4] ) )
			width += (font.Find( c )?.Advance ?? 0) * size * stretch;
		return new Vector2( width, (font.Ascent + font.Descent) * size );
	}

	public static void Draw( Painter painter, RuiState s, RuiAsset.Job job, Rect rect )
	{
		var (font, size, stretch, color) = Style( s, job );
		if ( font is null || color.a <= 0.002f ) return;
		var pen = rect.Left;
		var baseline = rect.Top + font.Ascent * size;
		var drawnEm = size * RuiRenderer.PixelScale;
		var pixelsPerEm = EmSteps.FirstOrDefault( step => step >= drawnEm, EmSteps[^1] );
		foreach ( var c in s.TextAt( job.Words[4] ) )
		{
			if ( Get( font, c, pixelsPerEm ) is not { } entry ) continue;
			var (texture, glyph) = entry;
			if ( texture is not null )
			{
				var box = glyph.Box;
				painter.Texture( texture, new Rect( pen + box.x * size * stretch, baseline + box.y * size, (box.z - box.x) * size * stretch, (box.w - box.y) * size ), color );
			}
			pen += glyph.Advance * size * stretch;
		}
	}

	static (Texture, RuiFont.Glyph)? Get( RuiFont font, int codepoint, int pixelsPerEm )
	{
		if ( Glyphs.TryGetValue( (font.Id, codepoint, pixelsPerEm), out var cached ) ) return cached;
		if ( font.Find( codepoint ) is not { } glyph ) return null;
		var texture = Bake( font, glyph, pixelsPerEm );
		Glyphs[(font.Id, codepoint, pixelsPerEm)] = (texture, glyph);
		return (texture, glyph);
	}

	/// <summary>
	/// The glyph's em box from the distance field at <paramref name="pixelsPerEm"/>, its edge at half distance, blended over
	/// one output pixel by the field's gradient there.
	/// </summary>
	static Texture Bake( RuiFont font, RuiFont.Glyph glyph, int pixelsPerEm )
	{
		const float Edge = 0.5f;
		var perEm = font.UvPerEm * new Vector2( font.AtlasWidth, font.AtlasHeight );
		var origin = glyph.Origin * new Vector2( font.AtlasWidth, font.AtlasHeight );
		var min = origin + new Vector2( glyph.Box.x, glyph.Box.y ) * perEm;
		var max = origin + new Vector2( glyph.Box.z, glyph.Box.w ) * perEm;
		// Atlas texels per output pixel on each axis.
		var step = perEm / pixelsPerEm;
		int width = Math.Max( 1, (int)MathF.Ceiling( (max.x - min.x) / step.x ) ), height = Math.Max( 1, (int)MathF.Ceiling( (max.y - min.y) / step.y ) );
		if ( width > 1024 || height > 1024 ) return null;
		var rgba = new byte[width * height * 4];
		float Sample( float x, float y )
		{
			x -= 0.5f; y -= 0.5f;
			int x0 = (int)MathF.Floor( x ), y0 = (int)MathF.Floor( y );
			float fx = x - x0, fy = y - y0;
			float T( int xi, int yi ) => xi < 0 || yi < 0 || xi >= font.AtlasWidth || yi >= font.AtlasHeight ? 0 : font.Atlas[yi * font.AtlasWidth + xi] / 255f;
			return MathX.Lerp( MathX.Lerp( T( x0, y0 ), T( x0 + 1, y0 ), fx ), MathX.Lerp( T( x0, y0 + 1 ), T( x0 + 1, y0 + 1 ), fx ), fy );
		}
		for ( var y = 0; y < height; y++ )
			for ( var x = 0; x < width; x++ )
			{
				var (sx, sy) = (min.x + (x + 0.5f) * step.x, min.y + (y + 0.5f) * step.y);
				var d = Sample( sx, sy );
				// The field's change across one output pixel, so the edge is a pixel wide at any size.
				var dx = Sample( sx + step.x * 0.5f, sy ) - Sample( sx - step.x * 0.5f, sy );
				var dy = Sample( sx, sy + step.y * 0.5f ) - Sample( sx, sy - step.y * 0.5f );
				var gradient = MathF.Max( MathF.Sqrt( dx * dx + dy * dy ), 1e-4f );
				var t = Math.Clamp( (d - Edge) / gradient + 0.5f, 0, 1 );
				var o = (y * width + x) * 4;
				rgba[o] = rgba[o + 1] = rgba[o + 2] = 255;
				rgba[o + 3] = (byte)(t * 255);
			}
		return Texture.Create( width, height ).WithData( rgba ).Finish();
	}
}
