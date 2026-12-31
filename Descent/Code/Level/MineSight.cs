using System;

namespace Descent;

public sealed partial class DescentLevel
{
	Face[] _wallFaces;
	RetailMine.Permeable _sight, _projectile;

	public enum TraceMode { Hull, Sight, Projectile }
	public readonly record struct MineHit( bool Blocked, Vector3 Position, Vector3 Normal, int Segment, int WallSegment, int Side );

	// FVI.C only tests the texture when a blocked wall carries WID_RENDPAST.
	// FQ_TRANSWALL accepts that wall, FQ_TRANSPOINT samples the actual face.
	bool TransparentWall( int segment, int side, int face, RetailMine.Point point )
	{
		var s = Mine.GetSide( segment, side );
		if ( s.Wall < 0 ) return false;
		if ( Mine.Walls.Span[s.Wall].Type == 2 && Walls.States[s.Wall].Phase == 1 ) return true;
		var (primary, overlay) = Textures( _wallFaces[s.Wall]?.Side ?? s );
		int top = overlay & 16383;
		int bitmap = _materials.Bitmap( top == 0 ? primary : top );
		return (_pig.Bitmaps[bitmap].Flags & (top == 0 ? 1 : 2)) != 0;
	}

	bool TransparentPixel( int segment, int side, int face, RetailMine.Point point )
	{
		if ( !TransparentWall( segment, side, face, point ) ) return false;
		int pixel = Mine.HitPixel( segment, side, point, face );
		if ( pixel < 0 ) return false;
		var s = Mine.GetSide( segment, side );
		var (primary, overlay) = Textures( _wallFaces[s.Wall]?.Side ?? s );
		int top = overlay & 16383;
		if ( top != 0 )
		{
			byte color = _materials.Sample( top, RetailMine.OverlayPixel( pixel, overlay >> 14 ) );
			if ( color != 255 ) return color == 254 && (_pig.Bitmaps[_materials.Bitmap( top )].Flags & 2) != 0;
		}
		return _materials.Sample( primary, pixel ) == 255;
	}

	/// <summary>Trace the mine only, in world units. A start outside the mine returns segment -1.</summary>
	public MineHit TraceMine( Vector3 from, Vector3 to, float radius, TraceMode mode, int hint = -1 )
	{
		if ( Mine == null ) return new( true, from, default, -1, -1, -1 );
		var start = LocalPoint( from );
		int segment = Mine.FindSegment( start, hint );
		if ( segment < 0 ) return new( true, from, default, -1, -1, -1 );
		var filter = mode switch { TraceMode.Sight => _sight, TraceMode.Projectile => _projectile, _ => null };
		Span<int> path = stackalloc int[100];
		var hit = Mine.Sweep( Walls, segment, start, LocalPoint( to ), (int)(radius * 65536 / PolyModelLoader.UnitScale), path, filter );
		return new( hit.Blocked, WorldTransform.PointToWorld( hit.Position.Position ),
			WorldRotation * hit.Normal.Direction, hit.Segment, hit.WallSegment, hit.Side );
	}
}
