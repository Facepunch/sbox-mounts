using System;
using System.Collections.Generic;

namespace BlakeStone;

internal sealed class Floor
{
	internal static string Name( int slot )
	{
		int local = slot % 15;
		string suffix = local == 0 ? "s1" : local >= 10 ? $"s{local - 8}" : $"f{local}";
		return $"m{slot / 15 + 1}{suffix}";
	}

	internal static int TransportIcon( Level level, int cell )
	{
		int i = cell ^ 63, icon = level.Entities[i];
		return icon >> 8 == 0xf5 && i + 1 < level.Entities.Length ? level.Entities[i + 1] : icon;
	}

	internal static (int Slot, int X, int Y)? Destination( int slot, int icon )
	{
		int x = 63 - (icon >> 8), y = icon & 255;
		if ( icon >> 8 == 0xf4 ) return (slot / 15 * 15 + y, -1, -1);
		return (uint)x < 64 && y < 64 ? (slot, x, y) : null;
	}

	internal readonly List<int> Lights = [];
	internal const float Tile = 86.4f, Height = 115.2f, Inset = .016f;
	internal readonly record struct Face( float X, float Y, float EndX, float EndY, int Page, int Shade = 255, int Flat = 0, int Switch = -1 );
	internal readonly List<Face> Faces = [];
	internal readonly List<int> Solid = [];

	// BS6 wall tile t uses VSWAP pages 2*(t-1) and 2*(t-1)+1.
	// Sandbox default is concrete. Blood and signage don't change the substrate.
	internal static string WallSurface( int tile ) => tile switch
	{
		3 or 4 or 5 or 7 or 8 or 23 => "default", // brick and block
		47 or 54 or 55 or 56 => "default", // cavern rock
		_ => "metal"
	};

	internal readonly record struct WallPart( float X, float Y, float Width, float Depth, string Surface );

	// Like Side, only the face adjoining a door is a metal jamb. Cut the
	// facing out of the tile so a trace never hits two coincident hulls.
	internal static int WallParts( Level level, int x, int y, Span<WallPart> parts )
	{
		var material = WallSurface( Level.GetCell( level.Geometry, x, y ).Value );
		bool Frame( int dx, int dy ) => Level.GetCell( level.Geometry, x + dx, y + dy ) is >= 88 and <= 105;
		int n = 0;
		float left = 0, right = Tile, top = 0, bottom = Tile;
		if ( material != "metal" )
		{
			if ( Frame( -1, 0 ) ) { parts[n++] = new( 0, 0, 1, Tile, "metal" ); left++; }
			if ( Frame( 1, 0 ) ) { parts[n++] = new( Tile - 1, 0, 1, Tile, "metal" ); right--; }
			if ( Frame( 0, -1 ) ) { parts[n++] = new( left, 0, right - left, 1, "metal" ); top++; }
			if ( Frame( 0, 1 ) ) { parts[n++] = new( left, Tile - 1, right - left, 1, "metal" ); bottom--; }
		}
		parts[n++] = new( left, top, right - left, bottom - top, material );
		return n;
	}
	internal readonly List<int> Mechanisms = [];
	internal (int X, int Y, int Yaw)? Start { get; }
	internal int? CeilingColor { get; }
	internal int? FloorColor { get; }

	internal Floor( Level level, int spriteStart, VSwap pictures )
	{
		int Cell( int x, int y ) => Level.GetCell( level.Geometry, x, y ) ?? 0;
		int Thing( int x, int y ) => Level.GetCell( level.Entities, x, y ) ?? 0;
		int floor = 255, ceiling = 255;
		bool textures = false;
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int value = Thing( x, y );
				if ( value == 160 ) Lights.Add( y * 64 + x );
				if ( value is >= 19 and <= 22 ) Start = (x, y, (value - 16) * 90 % 360);
				int tile = Cell( x, y );
				if ( tile is >= 1 and < 88 )
				{
					if ( value == 98 || tile is 15 or 18 or 21 or 32 or 45 or 57 ) Mechanisms.Add( y * 64 + x );
					else Solid.Add( y * 64 + x );
				}
				// NextCell follows the file order even though the scan mirrors X.
				int next = y * 64 + 63 - x + 1;
				int payload = next < level.Entities.Length ? level.Entities[next] : 0;
				if ( value >> 8 == 0xfe && CeilingColor == null )
				{
					CeilingColor = payload >> 8;
					FloorColor = payload & 255;
				}
				if ( value >> 8 == 0xfb && !textures )
				{
					ceiling = 125 + (payload >> 8);
					floor = 125 + (payload & 255);
					textures = true;
				}
			}
		if ( Start == null ) return;
		int Red( int? index, int fallback )
		{
			if ( textures ) return 255;
			if ( index == null ) return fallback;
			System.Span<byte> rgba = stackalloc byte[4];
			pictures.WriteColor( index.Value, rgba );
			return rgba[0];
		}
		int bottom = Red( FloorColor, 112 ), top = Red( CeilingColor, 56 );
		var open = new bool[4096];
		var ceilings = new List<Face>();
		var walls = new List<Face>();
		for ( int cy = 0; cy < 64; cy += 32 )
			for ( int cx = 0; cx < 64; cx += 32 )
			{
				walls.Clear();
				for ( int y = cy; y < cy + 32; y++ )
					for ( int x = cx; x < cx + 32; x++ )
					{
						int tile = Cell( x, y );
						if ( tile is < 1 or >= 88 || Thing( x, y ) == 98 )
						{
							open[y * 64 + x] = true;
							continue;
						}
						void Side( int nx, int ny, int ax, int ay, int bx, int by, int shadow )
						{
							int n = Cell( nx, ny );
							if ( n is >= 1 and < 88 && Thing( nx, ny ) != 98 ) return;
							int page = n is >= 88 and <= 105 ? spriteStart - 44 + Door.Jamb( n ) : (tile - 1) * 2;
							walls.Add( new( ax, ay, bx, by, page + shadow, shadow == 1 ? 160 : 255, Switch: tile is 45 or 57 && n is not (>= 88 and <= 105) ? y * 64 + x : -1 ) );
						}
						Side( x, y - 1, x + 1, y, x, y, 0 );
						Side( x, y + 1, x, y + 1, x + 1, y + 1, 0 );
						Side( x + 1, y, x + 1, y + 1, x + 1, y, 1 );
						Side( x - 1, y, x, y, x, y + 1, 1 );
					}
				if ( !textures ) Faces.AddRange( walls );
				ceilings.Clear();
				for ( int y = cy; y < cy + 32; y++ )
					for ( int x = cx; x < cx + 32; x++ )
					{
						int i = y * 64 + x;
						if ( !open[i] ) continue;
						int w = 1, h = 1;
						while ( x + w < cx + 32 && open[i + w] ) w++;
						while ( y + h < cy + 32 && !open.AsSpan( i + h * 64, w ).Contains( false ) ) h++;
						for ( int row = 0; row < h; row++ ) open.AsSpan( i + row * 64, w ).Clear();
						Faces.Add( new( x, y, x + w, y + h, floor, bottom, -1 ) );
						ceilings.Add( new( x, y + h, x + w, y, ceiling, top, 1 ) );
					}
				Faces.AddRange( ceilings );
				// Repeating surfaces are submitted before the atlas chunk.
				if ( textures ) Faces.AddRange( walls );
			}
	}
}
