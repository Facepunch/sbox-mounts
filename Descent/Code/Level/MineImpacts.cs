using System;

namespace Descent;

internal sealed partial class PigFile
{
	int TextureInfo( int i ) => 8 + MaxTextures * 2 + i * TmapInfoSize;
	internal bool Volatile( int texture, int overlay ) =>
		(_file[TextureInfo( texture ) + 13] & 1) != 0 ||
		(overlay != 0 && (_file[TextureInfo( overlay & 16383 ) + 13] & 1) != 0);
	internal float ContactDamage( int texture ) => Fix( I32( TextureInfo( texture ) + 18 ) );
	internal int OverlayEffect( int overlay ) => overlay == 0 ? -1 : I32( TextureInfo( overlay & 16383 ) + 22 );
	internal int OverlaySound( int overlay )
	{
		int effect = OverlayEffect( overlay );
		return effect < 0 ? -1 : I32( EffectsOffset + effect * EClipSize + 118 );
	}
	internal int BreakEffect( int overlay )
	{
		int i = OverlayEffect( overlay );
		return i >= 0 && BreakData( i ).Texture != -1 ? i : -1;
	}
	internal (int Texture, int Clip, int Effect, float Size) BreakData( int i )
	{
		int p = EffectsOffset + i * EClipSize;
		return (I32( p + 102 ), I32( p + 106 ), I32( p + 110 ), Fix( I32( p + 114 ) ));
	}
}

internal sealed partial class RetailMine
{
	// FVI.C find_hitpoint_uv, COLLIDE.C check_effect_blowup uses face zero.
	internal int HitPixel( int segment, int side, Point hit, int face = 0 )
	{
		var s = GetSide( segment, side );
		var normal = face == 0 ? s.Planes.First : s.Planes.Second;
		int axis = Math.Abs( normal.Y ) > Math.Abs( normal.X ) ? 1 : 0;
		if ( Math.Abs( normal.Z ) > Math.Abs( axis == 0 ? normal.X : normal.Y ) ) axis = 2;
		Point Project( Point v ) => new( axis == 0 ? v.Y : v.X, axis == 2 ? v.Y : v.Z, 0 );
		int a = ((s.Planes.Shape == Shape.Split13 ? 3 : 0) + face * 2) % 4, b = (a + 1) % 4, c = (a + 2) % 4;
		Point Vertex( int j ) => Project( Points.Span[Corner( segment, side, j )] );
		var origin = Vertex( b );
		var u = Vertex( a ) - origin;
		var v = Vertex( c ) - origin;
		var p = Project( hit );
		static int Mul( int x, int y ) => (int)(((long)x * y) >> 16);
		static int Div( int x, int y ) => (int)(((long)x << 16) / y);
		static int Cross( Point x, Point y ) => Mul( x.X, y.Y ) - Mul( x.Y, y.X );
		int det = Cross( u, v );
		if ( det == 0 ) return -1;
		int k1 = -Div( Cross( p, u ) + Cross( u, origin ), det );
		int k0 = u.X != 0 ? Div( Mul( -k1, v.X ) + p.X - origin.X, u.X ) : Div( Mul( -k1, v.Y ) + p.Y - origin.Y, u.Y );
		int Pixel( float i, float j, float k ) =>
			(((int)(j * 65536) + Mul( k0, (int)((i - j) * 65536) ) + Mul( k1, (int)((k - j) * 65536) )) >> 10) & 63;
		var uv = s.Corners.Span;
		int x = Pixel( uv[a].U, uv[b].U, uv[c].U ), y = Pixel( uv[a].V, uv[b].V, uv[c].V );
		return y * 64 + x;
	}
	internal static int OverlayPixel( int pixel, int rotation ) => rotation switch
	{
		1 => (pixel % 64) * 64 + 63 - pixel / 64,
		2 => 4095 - pixel,
		3 => (63 - pixel % 64) * 64 + pixel / 64,
		_ => pixel
	};
}

public sealed partial class DescentLevel
{
	readonly List<(Face Surface, int Effect, int Final, int Remaining)> _breaks = [];
	internal bool IsVolatile( RetailMine.Side side ) => _pig.Volatile( side.Texture, side.Overlay );

	internal void Impact( DescentWall wall, Vector3 point, float size )
	{
		var face = wall.Surface;
		var side = face.Side;
		if ( IsVolatile( side ) )
		{
			DescentEffects.PlayGameSound( 21, point );
			DescentEffects.PlayClip( 5, point, (size + 3) * PolyModelLoader.UnitScale );
		}
		int effect = _pig.BreakEffect( side.Overlay );
		if ( effect < 0 ) return;
		int pixel = Mine.HitPixel( wall.Segment, wall.Side, LocalPoint( point ) );
		if ( pixel < 0 ) return;
		if ( _materials.Sample( side.Overlay & 16383, RetailMine.OverlayPixel( pixel, side.Overlay >> 14 ) ) == 255 ) return;
		var data = _pig.BreakData( effect );
		DescentEffects.PlayClip( data.Clip, point, data.Size * PolyModelLoader.UnitScale );
		int sound = _pig.ClipSound( data.Clip );
		if ( sound >= 0 ) DescentEffects.PlayGameSound( sound, point );
		int rotation = side.Overlay & 0xc000;
		int final = rotation | data.Texture;
		if ( data.Effect >= 0 && !_breaks.Any( x => x.Effect == data.Effect ) )
		{
			var sequence = _pig.Effect( data.Effect );
			_materials.Restart( data.Effect );
			_breaks.Add( (face, data.Effect, final, sequence.Interval * sequence.Count) );
			face.Side = side with { Overlay = rotation | sequence.Texture };
		}
		else face.Side = side with { Overlay = final };
		if ( _network.IsValid() ) _network.Monitors[face.Monitor] = face.Side.Overlay;
	}

	void AdvanceBreaks( int delta )
	{
		for ( int i = _breaks.Count - 1; i >= 0; i-- )
		{
			var entry = _breaks[i];
			entry.Remaining -= delta;
			if ( entry.Remaining >= 0 ) { _breaks[i] = entry; continue; }
			entry.Surface.Side = entry.Surface.Side with { Overlay = entry.Final };
			if ( _network.IsValid() ) _network.Monitors[entry.Surface.Monitor] = entry.Final;
			_breaks.RemoveAt( i );
		}
	}
}
