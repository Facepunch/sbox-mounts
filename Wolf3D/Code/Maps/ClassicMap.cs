using System;
using System.Collections.Generic;
using System.IO;

namespace Wolf3D;

/// <summary>WL6 Build3DMap in logical map coordinates. Level.GetCell already reflects the DOS X axis.</summary>
internal sealed class ClassicMap
{
	public const float Tile = 96, Height = 115.2f;
	public const int Floor = -25; // Negative identifiers select flat palette colors.
	public const float Inset = 0.001f * 16; // GetAtlasUV, converted from atlas to page coordinates.
	public readonly record struct Face( float X, float Y, float EndX, float EndY, int Page, bool ReverseU = true );
	public readonly record struct Box( float X, float Y, float Z, float Width, float Depth, float Tall, int Page = -1, int Jambs = 0 );
	public readonly record struct Door( int X, int Y, bool Vertical, int Sign, int Page, int Lock );
	public readonly record struct Block( int X, int Y, int Page );
	public readonly record struct Decoration( int X, int Y, int Sprite, bool Solid );
	public readonly List<Face> Faces = [];
	public readonly List<Box> Boxes = [];
	public readonly List<Door> Doors = [];
	public readonly List<(int X, int Y)> Elevators = [];
	public readonly List<Block> Secrets = [];
	public readonly List<Decoration> Decorations = [];
	public readonly List<(int X, int Y, int Id)> Bonuses = [];
	public readonly ushort[] Simulation = new ushort[8192];
	public (int X, int Y, int Yaw) Start { get; }

	static bool Wall( int tile ) => tile is >= 1 and < 106;
	static bool IsDoor( int tile ) => tile is >= 90 and <= 101;
	static bool Frame( int tile ) => Wall( tile ) && !IsDoor( tile );

	public int Slot { get; }
	readonly bool spear;
	internal static int Song( int slot, bool sod = false ) => sod ? SpearSongs[slot] : Songs[slot];
	static ReadOnlySpan<int> SpearSongs => [4, 0, 2, 22, 15, 1, 5, 9, 10, 15, 8, 3, 12, 11, 13, 15, 21, 15, 18, 0, 17];
	static ReadOnlySpan<int> SpearCeilings => [111, 79, 29, 222, 223, 46, 127, 158, 174, 127, 29, 222, 223, 222, 223, 222, 225, 220, 46, 29, 220];
	static ReadOnlySpan<int> SpearPars => [90, 210, 165, 210, 0, 270, 195, 165, 285, 0, 390, 270, 165, 270, 360, 0, 360, 0, 0, 0, 0];
	static readonly int[] Songs = [
		3,11,9,12,3,11,9,12,2,0, 8,18,17,4,8,18,4,17,2,1, 6,20,22,21,6,20,22,21,19,26,
		3,11,9,12,3,11,9,12,2,0, 8,18,17,4,8,18,4,17,2,1, 6,20,22,21,6,20,22,21,19,15
	];
	static readonly int[] Ceilings = [
		29,29,29,29,29,29,29,29,29,191, 78,78,78,29,141,78,29,45,29,141,
		29,29,29,29,29,45,221,29,29,152, 29,157,45,221,221,157,45,77,29,221,
		125,29,45,45,221,215,29,29,29,45, 29,29,29,29,221,221,125,221,221,221
	];
	internal static int Ceiling( int slot, bool sod = false ) => sod ? -SpearCeilings[slot] : -Ceilings[slot];
	internal static string Name( int slot, bool sod = false ) => sod ? $"map{slot + 1:D2}" : $"e{slot / 10 + 1}m{slot % 10 + 1}";

	// sh_wolf3d_campaign.lua uses zero-based slots. Victory skips the secret floor.
	internal static int NextSlot( int slot, bool sod, bool secret, bool victory )
	{
		if ( sod )
		{
			if ( victory || slot == 20 ) return -1;
			if ( slot == 17 ) return 20; // Spear pickup
			if ( secret ) return slot switch { 3 => 18, 11 => 19, _ => -1 };
			return slot switch { 18 => 4, 19 => 12, _ => slot + 1 };
		}
		int episode = slot / 10;
		if ( victory ) return (episode + 1) % 6 * 10;
		if ( secret ) return episode * 10 + 9;
		ReadOnlySpan<int> returns = [1, 1, 7, 3, 5, 3];
		return slot % 10 == 9 ? episode * 10 + returns[episode] : slot + 1;
	}

	// Keep both source words intact. Plane 1 uses 255 for a hard mutant
	// and 256..259 for patrols. Static blocking comes from StaticInfo.
	internal static bool Solid( int thing, bool sod = false ) => sod && (thing - 23) is 15 or 40 or 44 or 48 or 50 ? thing - 23 != 40 : (thing - 23) is 1 or 2 or 3 or 5 or 7 or 8 or 10 or 11 or 12 or 13 or 16 or 17 or 18 or 22 or 35 or 36 or 37 or 39 or 40 or 45 or 46;
	internal string Encode()
	{
		var data = new byte[Simulation.Length * 2];
		for ( int i = 0; i < Simulation.Length; i++ )
			System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian( data.AsSpan( 2 * i ), Simulation[i] );
		return Convert.ToBase64String( data );
	}
	internal static ushort[] Decode( string encoded )
	{
		var data = Convert.FromBase64String( encoded );
		if ( data.Length != 16384 ) throw new InvalidDataException( "Invalid WL6 scene plane length" );
		var result = new ushort[8192];
		for ( int i = 0; i < result.Length; i++ )
			result[i] = System.Buffers.Binary.BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( 2 * i ) );
		return result;
	}
	internal static int Par( int slot, bool sod = false ) => sod ? SpearPars[slot] : ParSeconds[slot];
	static readonly int[] ParSeconds = [
		90,120,120,210,180,180,150,150,0,0, 90,210,180,120,240,360,60,180,0,0,
		90,90,150,150,210,150,120,360,0,0, 120,120,90,60,270,210,120,270,0,0,
		150,90,150,150,240,180,270,210,0,0, 390,240,270,360,300,330,330,510,0,0
	];
	internal static bool Supported( int slot ) => slot is >= 0 and < 60;
	internal static bool CanUse( int doorLock, int keys ) => doorLock is < 1 or > 4 || (keys & (1 << (doorLock - 1))) != 0;

	public ClassicMap( Level level, int spriteStart, bool sod = false )
	{
		spear = sod;
		Slot = level.Slot;
		if ( !Supported( Slot ) || spear && Slot >= 21 ) throw new InvalidDataException( "Unsupported WL6 episode floor" );
		int Cell( int x, int y ) => Level.GetCell( level.Geometry, x, y ) ?? 0;
		int Thing( int x, int y ) => Level.GetCell( level.Entities, x, y ) ?? 0;
		int doorBase = spriteStart - 8;
		bool found = false;
		var open = new bool[64 * 64];

		// The native scene collider uses one floor slab per 8x8 chunk, including solid tiles.
		for ( int y = 0; y < 64; y += 8 )
			for ( int x = 0; x < 64; x += 8 )
				Boxes.Add( new( x * Tile, y * Tile, -16, Tile * 8, Tile * 8, 16 ) );

		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int tile = Cell( x, y ), thing = Thing( x, y );
				if ( thing is >= 19 and <= 22 )
				{
					Start = (x, y, (thing - 16) * 90 % 360);
					found = true;
				}

				// StaticInfo, WL6 dressing and blockers only. Bonuses are separate gameplay entities.
				int item = thing - 23;
				if ( item <= 47 && Equipment.IsBonus( item ) || spear && item is 49 or 51 ) Bonuses.Add( (x, y, item) );
				if ( thing == 124 ) Decorations.Add( new( x, y, spear ? 99 : 95, false ) );
				bool solid = Solid( thing, spear );
				if ( solid || spear && item == 40 || item is 0 or 4 or 9 or 14 or 15 or 19 or 23 or 41 or 42 or 43 or 44 or 47 )
				{
					Decorations.Add( new( x, y, item + 2, solid ) );
					if ( solid ) Boxes.Add( new( x * Tile + 8, y * Tile + 8, 2, 80, 80, Height ) );
				}

				int index = DosWorld.Logical( x, y );
				Simulation[index] = checked((ushort)tile);
				Simulation[index + 4096] = checked((ushort)thing);
				bool secret = thing == 98 && Wall( tile );
				if ( !Wall( tile ) || IsDoor( tile ) || secret )
				{
					open[y * 64 + x] = true;
					if ( secret ) Secrets.Add( new( x, y, (tile - 1) * 2 ) );
					else if ( IsDoor( tile ) )
					{
						bool vertical = tile % 2 == 0;
						int dx = vertical ? 0 : 1, dy = 1 - dx;
						bool neg = Frame( Cell( x - dx, y - dy ) ), pos = Frame( Cell( x + dx, y + dy ) );
						int sign = neg != pos ? (neg ? -1 : 1) : (vertical ? 1 : -1);
						int page = doorBase + (tile >= 100 ? 4 : tile >= 92 ? 6 : 0) + dy;
						Doors.Add( new( x, y, vertical, sign, page, (tile - 90) / 2 ) );
					}
					continue;
				}

				// BuildElevators supplies its own pressable full-tile hull. Keep the wall faces batched.
				if ( tile == 21 ) Elevators.Add( (x, y) );
				int jambs = 0;
				int pageNS = (tile - 1) * 2;
				Side( x, y - 1, x + 1, y, x, y, 0 );
				Side( x, y + 1, x, y + 1, x + 1, y + 1, 0 );
				Side( x + 1, y, x + 1, y + 1, x + 1, y, 1 );
				Side( x - 1, y, x, y, x, y + 1, 1 );

				if ( tile != 21 ) Boxes.Add( new( x * Tile, y * Tile, 0, Tile, Tile, Height, pageNS, jambs ) );

				void Side( int nx, int ny, int ax, int ay, int bx, int by, int shade )
				{
					int neighbor = Cell( nx, ny );
					if ( Frame( neighbor ) && Thing( nx, ny ) != 98 ) return;
					bool jamb = IsDoor( neighbor );
					if ( jamb ) jambs |= nx < x ? 1 : nx > x ? 2 : ny < y ? 4 : 8;
					int page = (jamb ? doorBase + 2 : pageNS) + shade;
					Faces.Add( new( ax, ay, bx, by, page ) );
				}
			}
		if ( !found ) throw new InvalidDataException( "Missing original player start" );
		MergeFlats( open );
	}

	// sh_wolf3d_elevators.FacingCardinal in the mounted map's yaw convention.
	internal static int Facing( float yaw )
	{
		yaw = (yaw % 360 + 360) % 360;
		return yaw < 45 || yaw >= 315 ? 0 : yaw < 135 ? 1 : yaw < 225 ? 2 : 3;
	}

	// DOSCompletionBonus, WL6. TimeCount is already in 70 Hz tics.
	internal static int FloorBonus( int slot, int tics, int kills, int enemies, int found, int secrets, int taken, int treasure, bool sod = false )
	{
		static int Perfect( int count, int total ) => total > 0 && count * 100 / total == 100 ? 10000 : 0;
		if ( sod ? slot is 4 or 9 or 15 or >= 17 : slot % 10 >= 8 ) return 15000;
		return Math.Max( 0, Par( slot, sod ) - tics / 70 ) * 500 + Perfect( kills, enemies ) + Perfect( found, secrets ) + Perfect( taken, treasure );
	}

	// cl_real_surfaces.lua MergeRealSurfaces, with the default 32-tile render chunks.
	void MergeFlats( bool[] open )
	{
		for ( int y = 0; y < 64; y++ )
			for ( int x = 0; x < 64; x++ )
			{
				int i = y * 64 + x;
				if ( !open[i] ) continue;
				int w = 1, h = 1;
				while ( (x + w) % 32 != 0 && open[i + w] ) w++;
				while ( (y + h) % 32 != 0 && !open.AsSpan( i + h * 64, w ).Contains( false ) ) h++;
				for ( int row = 0; row < h; row++ ) open.AsSpan( i + row * 64, w ).Clear();
				Faces.Add( new( x, y, x + w, y + h, Floor ) );
				Faces.Add( new( x, y + h, x + w, y, Ceiling( Slot, spear ) ) );
			}
	}
}
