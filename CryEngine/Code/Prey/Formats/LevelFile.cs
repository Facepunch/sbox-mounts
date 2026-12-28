using System;
using System.Collections.Generic;
using System.IO;

namespace Prey.Formats;

using Vector3 = System.Numerics.Vector3;
using Matrix4x4 = System.Numerics.Matrix4x4;

/// <summary>What one of the game's levels has standing in it: its terrain.dat, for what's outside, and its indoor.dat, room by room.</summary>
internal sealed class LevelFile
{
	/// <param name="Material">What it's covered in when that isn't its own material, or null.</param>
	/// <param name="Room">The room it's in, or -1.</param>
	/// <param name="Scene">1 for what's really there, 2 for what only the game's large screens and false windows show, and 3 for both.</param>
	public readonly record struct Placed( string Model, string Material, int Layer, uint Flags, int ViewRatio, Matrix4x4 World, int Room, int Scene );

	/// <summary>A decal, with how far it reaches to its right, up, and along what it faces.</summary>
	public readonly record struct Decal( string Material, int Layer, Vector3 Position, Vector3 Right, Vector3 Up, Vector3 Front, int Order, int Room );

	public readonly record struct Plant( string Model, Vector3 Position, float Scale, float Yaw );

	/// <summary>Water, as the outline of its surface.</summary>
	public readonly record struct Pool( Vector3[] Outline );

	/// <summary>A room, or a portal between rooms: the outline of its floor, how high it is, and the numbers of what it leads to.</summary>
	public sealed record Room( string Name, bool Portal, Vector3[] Outline, float Height, Vector3 Least, Vector3 Most, int[] Links, uint Flags );

	public List<Placed> Models { get; } = new();
	public List<Decal> Decals { get; } = new();
	public List<Plant> Plants { get; } = new();
	public List<Pool> Pools { get; } = new();
	public List<Room> Rooms { get; } = new();

	/// <summary>The ground's height every few metres, by row. Null when it's all flat, which is no ground at all.</summary>
	public float[] Ground { get; private set; }

	/// <summary>What the ground is made of at each of those places, or that there's none.</summary>
	public byte[] GroundKinds { get; private set; }
	public const byte NoGround = 255, AnyGround = 254;
	public int GroundSize { get; private set; }
	public float GroundUnit { get; private set; }

	string[] models, materials, plants;
	byte[] data;

	int I32( int at ) => BitConverter.ToInt32( data, at );
	uint U32( int at ) => BitConverter.ToUInt32( data, at );
	int U16( int at ) => BitConverter.ToUInt16( data, at );
	float F32( int at ) => BitConverter.ToSingle( data, at );
	Vector3 V( int at ) => new( F32( at ), F32( at + 4 ), F32( at + 8 ) );
	static int Even( int at ) => (at + 3) & ~3;

	public static LevelFile Read( byte[] outside, byte[] inside )
	{
		var level = new LevelFile { data = outside };
		level.ReadOutside();
		if ( inside is not null )
		{
			level.data = inside;
			level.ReadInside();
		}
		level.data = null;
		return level;
	}

	void ReadOutside()
	{
		const int NameLength = 256, PlantLength = 360;
		if ( I32( 4 ) != data.Length )
			throw new InvalidDataException( "Not a level this knows" );
		int units = I32( 8 ), unit = I32( 12 ), sector = I32( 16 );
		int at = 32;

		string[] Names( int size )
		{
			var names = new string[I32( at )];
			at += 4;
			for ( int i = 0; i < names.Length; i++, at += size )
				names[i] = Text( at, NameLength ).Replace( '\\', '/' );
			return names;
		}
		plants = Names( PlantLength );
		models = Names( NameLength );
		materials = Names( NameLength );

		// The ground, in squares of squares
		int across = units + 1;
		float[] ground = null;
		byte[] made = null;
		void Squares()
		{
			float left = F32( at + 4 ), bottom = F32( at + 8 ), width = F32( at + 16 ) - left;
			float low = F32( at + 28 ), step = F32( at + 32 );
			int size = I32( at + 36 ), kinds = I32( at + 40 );
			at += 44;
			if ( size > 2 || step != 0 )
			{
				ground ??= new float[across * across];
				made ??= new byte[across * across];
				int list = Even( at + size * size * 2 ) + 5 * 4;
				int x = (int)(left / unit), y = (int)(bottom / unit), apart = Math.Max( 1, (int)(width / unit) / Math.Max( 1, size - 1 ) );
				if ( apart == 1 )
				{
					// Heights go up by five centimetres, or by more where that wouldn't reach. The step in the file is only how far apart they'd be if they used all the bits
					float rise = 0.05f * Math.Max( 1, MathF.Ceiling( step * 320 - 0.001f ) );
					for ( int i = 0; i < size; i++ )
						for ( int j = 0; j < size; j++ )
						{
							if ( x + i >= across || y + j >= across )
								continue;
							// The low bits say which of this square's kinds it is there. Only the last one is a hole, the others that aren't listed are ground all the same
							int height = U16( at + (i * size + j) * 2 ), kind = height & 15;
							ground[(y + j) * across + x + i] = low + (height >> 4) * rise;
							made[(y + j) * across + x + i] = kind < kinds ? data[list + kind] : kind == 15 ? NoGround : AnyGround;
						}
				}
			}
			at = Even( at + size * size * 2 ) + 5 * 4;
			at = Even( at + kinds );
			if ( width <= sector )
				return;
			for ( int i = 0; i < 4; i++ )
				Squares();
		}
		Squares();
		(Ground, GroundKinds, GroundSize, GroundUnit) = (ground, made, across, unit);

		Tree( ref at, -1 );
		if ( at != data.Length )
			throw new InvalidDataException( "Something is left over outside" );
	}

	void ReadInside()
	{
		int rooms = I32( 8 ), portals = I32( 12 ), others = I32( 16 );
		int at = 20;
		for ( int i = 0; i < rooms + portals + others; i++ )
		{
			int o = at, size = I32( o + 0x54 ), corners = I32( o + 0x104 );
			var links = new List<int>();
			for ( int j = 0; j < 30; j++ )
			{
				if ( I32( o + 0x58 + j * 4 ) is >= 0 and var link )
					links.Add( link );
			}
			var outline = new Vector3[corners];
			for ( int j = 0; j < corners; j++ )
				outline[j] = V( o + 0x108 + j * 12 );
			if ( i < rooms + portals )
				Rooms.Add( new Room( Text( o + 52, 32 ), i >= rooms, outline, F32( o + 0xF0 ), V( o + 4 ), V( o + 16 ), links.ToArray(), U32( o + 0xD0 ) ) );
			at = o + 0x108 + corners * 12;
			if ( size > 0 )
				Tree( ref at, i < rooms + portals ? i : -1 );
		}
		if ( at != data.Length )
			throw new InvalidDataException( "Something is left over inside" );
	}

	/// <summary>The things in a box of space, and those in the eight smaller boxes in there.</summary>
	void Tree( ref int at, int room )
	{
		const int Model = 1, PlantKind = 2, DecalKind = 7, Water = 9, Road = 11, Grass = 23;
		if ( U16( at ) != 7 )
			throw new InvalidDataException( "Not a part of a level this knows" );
		int inside = U16( at + 2 ), end = at + 32 + I32( at + 28 );
		at += 32;
		while ( at < end )
		{
			int o = at;
			switch ( I32( o ) )
			{
				case Model:
					int number = U16( o + 36 ), cover = I32( o + 96 );
					var world = new Matrix4x4(
						F32( o + 44 ), F32( o + 60 ), F32( o + 76 ), 0,
						F32( o + 48 ), F32( o + 64 ), F32( o + 80 ), 0,
						F32( o + 52 ), F32( o + 68 ), F32( o + 84 ), 0,
						F32( o + 56 ), F32( o + 72 ), F32( o + 88 ), 1 );
					if ( number < models.Length && models[number].Length > 0 )
						Models.Add( new Placed( models[number], cover > 0 && cover < materials.Length ? materials[cover] : null, U16( o + 28 ), U32( o + 32 ), data[o + 38], world, room, data[o + 31] ) );
					at += 104;
					break;

				case DecalKind:
					int look = I32( o + 112 );
					if ( look >= 0 && look < materials.Length )
						Decals.Add( new Decal( materials[look], U16( o + 28 ), V( o + 48 ), new Vector3( F32( o + 72 ), F32( o + 84 ), F32( o + 96 ) ),
							new Vector3( F32( o + 76 ), F32( o + 88 ), F32( o + 100 ) ), new Vector3( F32( o + 80 ), F32( o + 92 ), F32( o + 104 ) ), I32( o + 116 ), room ) );
					at += 120;
					break;

				case PlantKind:
					int plant = data[o + 36];
					if ( plant < plants.Length )
						Plants.Add( new Plant( plants[plant], V( o + 44 ), F32( o + 56 ), data[o + 61] / 255f * MathF.Tau ) );
					at += 64;
					break;

				case Water:
					var outline = new Vector3[I32( o + 128 )];
					for ( int i = 0; i < outline.Length; i++ )
						outline[i] = V( o + 184 + i * 12 );
					if ( outline.Length > 2 )
						Pools.Add( new Pool( outline ) );
					at += 184 + outline.Length * 12;
					break;

				case Road:
					at += 72 + I32( o + 44 ) * 12;
					break;

				case Grass:
					at += 72 + I32( o + 44 ) * 8;
					break;

				default:
					throw new InvalidDataException( $"Something of kind {I32( o )} in a level" );
			}
		}
		if ( at != end )
			throw new InvalidDataException( "A part of a level that doesn't end where it should" );
		for ( int i = 0; i < 8; i++ )
		{
			if ( (inside & 1 << i) != 0 )
				Tree( ref at, room );
		}
	}

	string Text( int at, int most )
	{
		int end = at;
		while ( end < at + most && data[end] != 0 )
			end++;
		return System.Text.Encoding.UTF8.GetString( data, at, end - at );
	}
}
