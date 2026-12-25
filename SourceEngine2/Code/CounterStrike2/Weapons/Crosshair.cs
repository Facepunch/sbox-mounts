using Sandbox;
using System;

namespace SourceEngine2.CounterStrike2;

static class Crosshair
{
	// Values follow CS2's cl_crosshairstyle, including the older split cross.
	enum Style { Dynamic, DynamicCircle, Legacy, Circle, Static, ShotFeedback, Dot, DynamicQuad, Square, Quad }

	[ConVar( "cs2_crosshairstyle", ConVarFlags.Saved, Min = 0, Max = 9,
		Help = "0 Dynamic cross, 1 Dynamic circle, 2 Classic, 3 Circle, 4 Cross, 5 Shot feedback, 6 Dot, 7 Dynamic quad, 8 Square, 9 Quad." )]
	static int Shape { get; set; } = (int)Style.DynamicQuad;

	[ConVar( "cs2_crosshair_recoil", ConVarFlags.Saved )]
	internal static bool FollowRecoil { get; set; } = true;

	[ConVar( "cs2_crosshairdot", ConVarFlags.Saved )]
	static bool Dot { get; set; }

	[ConVar( "cs2_crosshair_t", ConVarFlags.Saved )]
	static bool TStyle { get; set; }

	[ConVar( "cs2_crosshair_dynamic_splitdist", ConVarFlags.Saved, Min = 0, Max = 127 )]
	static float SplitDistance { get; set; } = 3;

	[ConVar( "cs2_crosshair_dynamic_maxdist_splitratio", ConVarFlags.Saved, Min = 0, Max = 1 )]
	static float SplitRatio { get; set; } = 1;

	[ConVar( "cs2_crosshair_dynamic_splitalpha_innermod", ConVarFlags.Saved, Min = 0, Max = 1 )]
	static float SplitInnerAlpha { get; set; }

	[ConVar( "cs2_crosshair_dynamic_splitalpha_outermod", ConVarFlags.Saved, Min = 0.3f, Max = 1 )]
	static float SplitOuterAlpha { get; set; } = 1;

	[ConVar( "cs2_crosshair_gap", ConVarFlags.Saved, Min = -3840, Max = 3840 )]
	static float Gap { get; set; } = 4;

	[ConVar( "cs2_crosshair_length", ConVarFlags.Saved, Min = 0, Max = 255 )]
	static float Length { get; set; } = 8;

	[ConVar( "cs2_crosshair_thickness", ConVarFlags.Saved, Min = 0, Max = 32 )]
	static float Thickness { get; set; } = 2;

	[ConVar( "cs2_crosshair_drawoutline", ConVarFlags.Saved, Min = 0, Max = 2, Help = "0 Off, 1 Full, 2 Half." )]
	static int Outline { get; set; } = 1;

	[ConVar( "cs2_crosshaircolor", ConVarFlags.Saved )]
	internal static Color Tint { get; set; } = Color.Green;

	[ConVar( "cs2_crosshairoutline", ConVarFlags.Saved )]
	static Color OutlineTint { get; set; } = Color.Black;

	[ConVar( "cs2_crosshair_sniper_width", ConVarFlags.Saved, Min = 1 )]
	static int SniperWidth { get; set; } = 1;

	public static void Draw( Painter painter, Vector2 center, float height, float spread = 0, float kick = 0 )
	{
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;

		// The default dimensions are authored at 1080p. Keep straight edges on pixel boundaries.
		var style = (Style)Shape;
		var scale = height / 1080;
		var width = MathF.Max( 1, MathF.Round( Thickness * scale ) );
		var length = MathF.Round( Length * scale );
		var gap = MathF.Round( Gap * scale );
		var extra = style switch
		{
			Style.Dynamic or Style.DynamicCircle or Style.Legacy => spread,
			Style.DynamicQuad => MathF.Max( 0, spread - gap ),
			Style.ShotFeedback => kick,
			_ => 0
		};
		var offset = gap + MathF.Round( extra );
		var radius = MathF.Max( width, offset );
		center = new Vector2( MathF.Floor( center.x - width / 2 ), MathF.Floor( center.y - width / 2 ) ) + Vector2.One * (width / 2);

		for ( int pass = Outline == 0 ? 0 : 1; pass >= 0; pass-- )
		{
			var border = pass == 0 ? 0 : Outline == 2 ? 0.5f : 1;
			var color = pass == 0 ? Tint : OutlineTint;
			painter.Fill = color;
			var half = width / 2 + border;
			if ( Dot || style == Style.Dot )
				painter.Rect( new Rect( center - Vector2.One * half, Vector2.One * (2 * half) ) );

			switch ( style )
			{
				case Style.Dot:
					break;
				case Style.DynamicCircle:
				case Style.Circle:
					painter.Ring( center, MathF.Max( 0, radius - border ), radius + width + border );
					break;
				case Style.Square:
				case Style.Quad:
					var inner = style == Style.Quad ? width : 0;
					Bars( painter, center, radius, width, inner, radius + width, border );
					break;
				case Style.DynamicQuad:
					Bars( painter, center, radius, width, 0, length / 2, border );
					Cross( painter, center, radius - width, width, length, border );
					break;
				case Style.Legacy when extra > SplitDistance * scale:
					var innerLength = MathF.Round( length * (1 - SplitRatio) );
					painter.Fill = color.WithAlpha( color.a * SplitInnerAlpha );
					Cross( painter, center, gap + MathF.Round( SplitDistance * scale ), width, innerLength, border );
					painter.Fill = color.WithAlpha( color.a * SplitOuterAlpha );
					Cross( painter, center, offset + innerLength, width, length - innerLength, border );
					break;
				default:
					Cross( painter, center, offset, width, length, border );
					break;
			}
		}
	}

	static void Cross( Painter painter, Vector2 c, float gap, float width, float length, float border )
	{
		var half = width / 2;
		if ( length <= 0 ) return;
		var end = gap + length;
		painter.Rect( new Rect( c.x - end, c.y - half, length, width ).Grow( border ) );
		painter.Rect( new Rect( c.x + gap, c.y - half, length, width ).Grow( border ) );
		painter.Rect( new Rect( c.x - half, c.y + gap, width, length ).Grow( border ) );
		if ( !TStyle ) painter.Rect( new Rect( c.x - half, c.y - end, width, length ).Grow( border ) );
	}

	static void Bars( Painter painter, Vector2 c, float gap, float width, float inner, float outer, float border )
	{
		var length = outer - inner;
		if ( length <= 0 ) return;
		foreach ( var sign in (ReadOnlySpan<float>)[-1, 1] )
		{
			var edge = sign < 0 ? -gap - width : gap;
			foreach ( var side in (ReadOnlySpan<float>)[-1, 1] )
			{
				var offset = side < 0 ? -outer : inner;
				painter.Rect( new Rect( c.x + edge, c.y + offset, width, length ).Grow( border ) );
				if ( !TStyle || sign > 0 ) painter.Rect( new Rect( c.x + offset, c.y + edge, length, width ).Grow( border ) );
			}
		}
	}

	public static void DrawScope( Painter painter, Vector2 size, Texture arc, Texture line, float gap, float blur )
	{
		var center = new Vector2( (int)size.x / 2, (int)size.y / 2 );
		// The mounted arc fades to black just inside its quad (visible radius ~42% of view height).
		var radius = MathF.Round( size.y * 0.43f );
		painter.Fill = Color.Black;
		painter.Translate( center );

		if ( arc.IsValid() )
		{
			foreach ( int x in (ReadOnlySpan<int>)[-1, 1] )
			foreach ( int y in (ReadOnlySpan<int>)[-1, 1] )
			{
				using var quadrant = painter.Scope();
				painter.Scale( x, y );
				painter.Texture( arc, new Rect( 0, 0, radius, radius ), Color.Black );
			}
			// Overlap the opaque edge of each quadrant to avoid seams.
			painter.Rect( new Rect( -center.x, -center.y, size.x, center.y - radius ).Grow( 1 ) );
			painter.Rect( new Rect( -center.x, radius, size.x, size.y - center.y - radius ).Grow( 1 ) );
			if ( center.x > radius )
			{
				painter.Rect( new Rect( -center.x, -radius, center.x - radius, radius * 2 ).Grow( 1 ) );
				painter.Rect( new Rect( radius, -radius, size.x - center.x - radius, radius * 2 ).Grow( 1 ) );
			}
		}
		else
		{
			painter.Ring( Vector2.Zero, radius, size.Length );
		}

		var width = SniperWidth;
		var offset = (width % 2) * 0.5f;
		var inner = MathF.Min( radius, MathF.Round( gap ) + offset );
		painter.Translate( offset, offset );
		for ( int axis = 0; axis < 2; axis++ )
		{
			if ( axis == 1 ) painter.Rotate( 90 );
			ScopeLine( painter, line, blur, -inner, inner * 2, 0.5f );
			if ( inner >= radius ) continue;
			ScopeLine( painter, line, blur, -radius, radius - inner, 1 );
			ScopeLine( painter, line, blur, inner, radius - inner, 1 );
		}
	}

	static void ScopeLine( Painter painter, Texture line, float blur, float start, float length, float alpha )
	{
		var width = SniperWidth;
		if ( blur > width && line.IsValid() )
		{
			painter.Texture( line, new Rect( -blur / 2, start, blur, length ), Color.Black.WithAlpha( alpha ) );
			return;
		}
		painter.Fill = Color.Black.WithAlpha( alpha );
		painter.Rect( new Rect( -width * 0.5f, start, width, length ) );
	}

	public static void DrawGuides( Painter painter, Vector2 center, Vector2 size )
	{
		using var scope = painter.Scope();
		painter.Stroke = Stroke.None;
		painter.Fill = Tint.WithAlpha( Tint.a * 0.6f );
		var gap = MathF.Round( size.y / 36 );
		var x = MathF.Floor( center.x );
		var y = MathF.Floor( center.y );
		painter.Rect( new Rect( 0, y, x - gap, 1 ) );
		painter.Rect( new Rect( x + gap, y, size.x - x - gap, 1 ) );
		painter.Rect( new Rect( x, 0, 1, y - gap ) );
		painter.Rect( new Rect( x, y + gap, 1, size.y - y - gap ) );
	}
}
