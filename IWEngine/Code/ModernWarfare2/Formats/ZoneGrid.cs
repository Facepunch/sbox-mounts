using System;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>A grid of points all over a level that tell how much light things there get from each side.</summary>
public sealed class ZoneGrid
{
	/// <summary>The points are this far apart, and this far up.</summary>
	public const int Step = 32, Rise = 64;
	/// <summary>Grid positions count from the corner of the biggest possible map.</summary>
	const int Start = 131072;
	/// <summary>A point's colours: those on the outside of a cube of four by four by four.</summary>
	public const int Sides = 56;
	const int Wide = 4, PointSize = Sides * 3;
	const float Unsure = 0.5f;

	readonly int[] _least = new int[3], _most = new int[3];
	int _rowAxis, _columnAxis;
	ushort[] _rows = [];
	byte[] _runs = [], _entries = [], _colors = [];

	internal static ZoneGrid Read( Zone zone, ZonePtr at )
	{
		var grid = new ZoneGrid();
		for ( int i = 0; i < 3; i++ ) (grid._least[i], grid._most[i]) = (zone.U16( at.At( 8 + i * 2 ) ), zone.U16( at.At( 14 + i * 2 ) ));
		(grid._rowAxis, grid._columnAxis) = ((int)zone.U32( at.At( 20 ) ), (int)zone.U32( at.At( 24 ) ));
		if ( grid._rowAxis > 2 || grid._columnAxis > 2 || zone.Pointer( at.At( 32 ) ) is not { } rows || zone.Pointer( at.At( 48 ) ) is not { } runs
			|| zone.Pointer( at.At( 64 ) ) is not { } entries || zone.Pointer( at.At( 80 ) ) is not { } colors ) return grid;
		grid._rows = new ushort[grid._most[grid._rowAxis] - grid._least[grid._rowAxis] + 1];
		for ( int i = 0; i < grid._rows.Length; i++ ) grid._rows[i] = zone.U16( rows.At( i * 2 ) );
		grid._runs = zone.Bytes( runs, (int)zone.U32( at.At( 40 ) ) ).ToArray();
		grid._entries = zone.Bytes( entries, (int)zone.U32( at.At( 56 ) ) * 4 ).ToArray();
		grid._colors = zone.Bytes( colors, (int)zone.U32( at.At( 72 ) ) * PointSize ).ToArray();
		return grid;
	}

	/// <summary>The two ends of the grid, along one axis.</summary>
	public (float From, float To) Reach( int axis )
	{
		int step = axis == 2 ? Rise : Step;
		return (_least[axis] * step - Start, _most[axis] * step - Start);
	}

	/// <summary>The light around a place: three numbers from 0 to 255 for each side.</summary>
	/// <param name="lamps">Gets the lamps that shine there and how much each counts, eight at most.</param>
	/// <returns>How sure that is, or 0 when there's nothing known there, such as inside a wall.</returns>
	public float Gather( float x, float y, float z, float[] light, Span<(byte Lamp, float Share)> lamps )
	{
		lamps.Clear();
		float gx = (x + Start) / Step, gy = (y + Start) / Step, gz = (z + Start) / Rise, total = 0;
		int ix = (int)MathF.Floor( gx ), iy = (int)MathF.Floor( gy ), iz = (int)MathF.Floor( gz );
		Array.Clear( light );
		Span<int> at = stackalloc int[3];
		for ( int i = 0; i < 8; i++ )
		{
			(at[0], at[1], at[2]) = (ix + (i & 1), iy + (i >> 1 & 1), iz + (i >> 2));
			float weight = (1 - MathF.Abs( gx - at[0] )) * (1 - MathF.Abs( gy - at[1] )) * (1 - MathF.Abs( gz - at[2] ));
			int entry = weight > 0.001f ? Find( at ) : -1;
			if ( entry < 0 || entry * 4 + 1 >= _entries.Length ) continue;
			int from = BitConverter.ToUInt16( _entries, entry * 4 ) * PointSize;
			if ( from + PointSize > _colors.Length ) continue;
			for ( int k = 0; k < PointSize; k++ ) light[k] += _colors[from + k] * weight;
			total += weight;
			// The game looks for itself whether something is in the way where it isn't sure
			lamps[i] = (_entries[entry * 4 + 2], _entries[entry * 4 + 3] == 0 ? weight : weight * Unsure);
		}
		if ( total > 0 )
		{
			for ( int k = 0; k < PointSize; k++ ) light[k] /= total;
			for ( int i = 0; i < 8; i++ ) lamps[i].Share /= total;
		}
		return total;
	}

	/// <summary>Rows are lists of runs of columns with the same height.</summary>
	int Find( ReadOnlySpan<int> at )
	{
		int row = at[_rowAxis] - _least[_rowAxis];
		if ( row < 0 || row >= _rows.Length || _rows[row] == 0xFFFF ) return -1;
		int o = _rows[row] * 4;
		if ( o + 12 > _runs.Length ) return -1;
		int column = at[_columnAxis] - BitConverter.ToUInt16( _runs, o ), up = at[2] - BitConverter.ToUInt16( _runs, o + 4 );
		if ( column < 0 || column >= BitConverter.ToUInt16( _runs, o + 2 ) || up < 0 || up >= BitConverter.ToUInt16( _runs, o + 6 ) ) return -1;
		int entry = (int)BitConverter.ToUInt32( _runs, o + 8 );
		for ( o += 12; o + 1 < _runs.Length; )
		{
			int count = _runs[o], high = _runs[o + 1];
			if ( count == 0 ) return -1;
			if ( column < count )
			{
				int place = high == 0 ? -1 : up - _runs[o + 2];
				return place < 0 || place >= high ? -1 : entry + column * high + place;
			}
			column -= count;
			entry += count * high;
			o += high == 0 ? 2 : 3;
		}
		return -1;
	}

	/// <summary>Which of the colours sits at a corner of the cube, or -1 for the ones inside.</summary>
	static int IndexOf( int x, int y, int z )
	{
		if ( x is 1 or 2 && y is 1 or 2 && z is 1 or 2 ) return -1;
		int before = z switch { 0 => 0, 1 => 16, 2 => 28, _ => 40 };
		if ( z is 0 or 3 || y == 0 ) return before + y * Wide + x;
		return y == 3 ? before + 8 + x : before + 4 + (y - 1) * 2 + (x == 0 ? 0 : 1);
	}

	/// <summary>How much light a side that faces this way gets, in one of the three colours.</summary>
	public static float Shine( float[] light, int color, float x, float y, float z )
	{
		// From the middle to the side of the cube, then between the closest of its colours
		float far = MathF.Max( MathF.Abs( x ), MathF.Max( MathF.Abs( y ), MathF.Abs( z ) ) ), sum = 0, total = 0;
		if ( far <= 0 ) return 0;
		float px = (x / far + 1) * 1.5f, py = (y / far + 1) * 1.5f, pz = (z / far + 1) * 1.5f;
		int ix = Math.Min( 2, (int)px ), iy = Math.Min( 2, (int)py ), iz = Math.Min( 2, (int)pz );
		for ( int i = 0; i < 8; i++ )
		{
			int cx = ix + (i & 1), cy = iy + (i >> 1 & 1), cz = iz + (i >> 2);
			float weight = (1 - MathF.Abs( px - cx )) * (1 - MathF.Abs( py - cy )) * (1 - MathF.Abs( pz - cz ));
			int index = weight > 0.0001f ? IndexOf( cx, cy, cz ) : -1;
			if ( index < 0 ) continue;
			sum += light[index * 3 + color] * weight;
			total += weight;
		}
		return total > 0 ? sum / total : 0;
	}
}
