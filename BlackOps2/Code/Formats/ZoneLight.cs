using System;

namespace BlackOps2.Formats;

/// <summary>One of a map's lamps. All of them shine in a cone.</summary>
public readonly record struct ZoneLamp( float[] Color, float[] ToLight, float[] Origin, float Radius, float CosOuter, float CosInner );

/// <summary>
/// The light of a level: its sun, its fog, pictures of the light on its walls and a grid of points that tell how much
/// light things there get from each side.
/// </summary>
public sealed class ZoneLight
{
	/// <summary>The grid's points are this far apart, and this far up.</summary>
	public const int GridStep = 32, GridRise = 64;
	/// <summary>Grid positions count from the corner of the biggest possible map.</summary>
	const int GridStart = 131072;
	const int HullSize = 54, Middle = 32768;
	/// <summary>What the nine waves of a point's light are worth, measured against the pictures of the same light.</summary>
	static float[] Waves => [16, 14, 14, 14, 8, 8, 8, 4, 8];

	public float[] SunColor = [1, 1, 1], ToSun = [0, 0, 1];
	public float FogStart, FogHalf, FogBase, FogHalfHeight, FogCover;
	public float[] FogColor = [0, 0, 0];
	/// <summary>How bright the game's camera shows things, in stops: each one more is half as bright. Some rooms have their own.</summary>
	float _stops;
	(float Stops, float[] Planes)[] _rooms = [];

	/// <summary>The camera's stops at a place.</summary>
	public float StopsAt( float x, float y, float z )
	{
		foreach ( var (stops, planes) in _rooms )
		{
			bool inside = true;
			for ( int i = 0; i < planes.Length && inside; i += 4 ) inside = planes[i] * x + planes[i + 1] * y + planes[i + 2] * z <= -planes[i + 3];
			if ( inside ) return stops;
		}
		return _stops;
	}
	/// <summary>Three pictures above each other: plain light, light from one side, and which side that is.</summary>
	public ZoneImage[] Sheets = [];

	readonly int[] _least = new int[3], _most = new int[3];
	int _rowAxis, _columnAxis;
	ushort[] _rows = [];
	byte[] _runs = [], _entries = [], _hulls = [];

	internal static ZoneLight Read( Zone zone, ZonePtr at )
	{
		var light = new ZoneLight();
		if ( zone.Pointer( at.At( 256 ) ) is { } sun ) (light.SunColor, light.ToSun) = (Floats( zone, sun.At( 8 ), 3 ), Floats( zone, sun.At( 20 ), 3 ));
		(light.FogStart, light.FogHalf, light.FogBase, light.FogHalfHeight) = (zone.F32( at.At( 192 ) ), zone.F32( at.At( 196 ) ), zone.F32( at.At( 200 ) ), zone.F32( at.At( 204 ) ));
		(light.FogColor, light.FogCover) = (Floats( zone, at.At( 224 ), 3 ), zone.F32( at.At( 236 ) ));

		light._stops = zone.F32( at.At( 184 ) );
		if ( zone.Pointer( at.At( 296 ) ) is { } rooms && zone.Pointer( at.At( 304 ) ) is { } walls )
		{
			light._rooms = new (float, float[])[zone.U32( at.At( 292 ) )];
			for ( int i = 0; i < light._rooms.Length; i++ )
			{
				// Which of the walls are a room's is packed: the last one's number, and where they start
				uint which = zone.U32( rooms.At( i * 24 ) );
				light._rooms[i] = (zone.F32( rooms.At( i * 24 + 4 ) ), Floats( zone, walls.At( (int)(which >> 16) * 16 ), ((int)(which >> 8 & 255) + 1) * 4 ));
			}
		}
		if ( zone.Pointer( at.At( 412 ) ) is { } sheets )
		{
			light.Sheets = new ZoneImage[zone.U32( at.At( 408 ) )];
			for ( int i = 0; i < light.Sheets.Length; i++ ) light.Sheets[i] = zone.AssetAt<ZoneImage>( sheets.At( i * 8 + 4 ) );
		}

		var grid = at.At( 464 );
		for ( int i = 0; i < 3; i++ ) (light._least[i], light._most[i]) = (zone.U16( grid.At( 4 + i * 2 ) ), zone.U16( grid.At( 10 + i * 2 ) ));
		(light._rowAxis, light._columnAxis) = ((int)zone.U32( grid.At( 20 ) ), (int)zone.U32( grid.At( 24 ) ));
		if ( light._rowAxis > 2 || light._columnAxis > 2 || zone.Pointer( grid.At( 28 ) ) is not { } rows || zone.Pointer( grid.At( 36 ) ) is not { } runs
			|| zone.Pointer( grid.At( 44 ) ) is not { } entries || zone.Pointer( grid.At( 60 ) ) is not { } hulls ) return light;
		light._rows = new ushort[light._most[light._rowAxis] - light._least[light._rowAxis] + 1];
		for ( int i = 0; i < light._rows.Length; i++ ) light._rows[i] = zone.U16( rows.At( i * 2 ) );
		light._runs = zone.Bytes( runs, (int)zone.U32( grid.At( 32 ) ) ).ToArray();
		light._entries = zone.Bytes( entries, (int)zone.U32( grid.At( 40 ) ) * 4 ).ToArray();
		light._hulls = zone.Bytes( hulls, (int)zone.U32( grid.At( 56 ) ) * HullSize ).ToArray();
		return light;
	}

	/// <summary>The lamps, which are kept apart from the rest. The first two are nothing and the sun.</summary>
	internal static ZoneLamp[] ReadLamps( Zone zone, ZonePtr at )
	{
		const int size = 196, skip = 2;
		int count = (int)zone.U32( at.At( 8 ) ) - skip;
		if ( count <= 0 || zone.Pointer( at.At( 12 ) ) is not { } lamps ) return [];
		var all = new ZoneLamp[count];
		for ( int i = 0; i < count; i++ )
		{
			var l = lamps.At( (i + skip) * size );
			all[i] = new( Floats( zone, l.At( 8 ), 3 ), Floats( zone, l.At( 20 ), 3 ), Floats( zone, l.At( 32 ), 3 ), zone.F32( l.At( 44 ) ), zone.F32( l.At( 48 ) ), zone.F32( l.At( 52 ) ) );
		}
		return all;
	}

	static float[] Floats( Zone zone, ZonePtr at, int count )
	{
		var all = new float[count];
		for ( int i = 0; i < count; i++ ) all[i] = zone.F32( at.At( i * 4 ) );
		return all;
	}

	/// <summary>The two ends of the grid, along one axis.</summary>
	public (float From, float To) Reach( int axis )
	{
		int step = axis == 2 ? GridRise : GridStep;
		return (_least[axis] * step - GridStart, _most[axis] * step - GridStart);
	}

	/// <summary>Add the light around a place to the 27 numbers of it.</summary>
	/// <returns>How sure that is, or 0 when there's nothing known there, such as inside a wall.</returns>
	public float Gather( float x, float y, float z, float[] hull )
	{
		float gx = (x + GridStart) / GridStep, gy = (y + GridStart) / GridStep, gz = (z + GridStart) / GridRise, total = 0;
		int ix = (int)MathF.Floor( gx ), iy = (int)MathF.Floor( gy ), iz = (int)MathF.Floor( gz );
		Array.Clear( hull );
		Span<int> at = stackalloc int[3];
		for ( int i = 0; i < 8; i++ )
		{
			(at[0], at[1], at[2]) = (ix + (i & 1), iy + (i >> 1 & 1), iz + (i >> 2));
			float weight = (1 - MathF.Abs( gx - at[0] )) * (1 - MathF.Abs( gy - at[1] )) * (1 - MathF.Abs( gz - at[2] ));
			int entry = weight > 0.001f ? Find( at ) : -1;
			if ( entry < 0 || entry * 4 + 1 >= _entries.Length ) continue;
			int from = BitConverter.ToUInt16( _entries, entry * 4 ) * HullSize;
			// Points inside of walls are black
			if ( from + HullSize > _hulls.Length || Wave( from, 0 ) + Wave( from, 1 ) + Wave( from, 2 ) < 0.0005f ) continue;
			for ( int k = 0; k < hull.Length; k++ ) hull[k] += Wave( from, k ) * Waves[k / 3] * weight;
			total += weight;
		}
		if ( total > 0 )
			for ( int k = 0; k < hull.Length; k++ ) hull[k] /= total;
		return total;
	}

	float Wave( int from, int index ) => (BitConverter.ToUInt16( _hulls, from + index * 2 ) - Middle) / (float)Middle;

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

	/// <summary>How much light a side that faces this way gets, in one of the three colours.</summary>
	public static float Shine( float[] hull, int color, float x, float y, float z ) => MathF.Max( 0,
		hull[color] + hull[3 + color] * x + hull[6 + color] * y + hull[9 + color] * z + hull[12 + color] * x * y + hull[15 + color] * y * z
		+ hull[18 + color] * z * x + hull[21 + color] * (3 * z * z - 1) + hull[24 + color] * (x * x - y * y) );
}
