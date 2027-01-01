using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace IWEngine.CallOfDuty2.Formats;

/// <param name="Flags">What the surface is like.</param>
/// <param name="Contents">What it's for: walls, water, or keeping only players out.</param>
public sealed record WorldMaterial( string Name, uint Flags, uint Contents )
{
	public const uint Solid = 0x11, Foliage = 2, Water = 0x20, Missiles = 0x80, PlayerClip = 0x10000;
	public bool IsLadder => (Flags & 8) != 0;
	public bool IsSky => (Flags & 4) != 0;
	public bool IsHidden => (Flags & 0x80) != 0;
	/// <summary>What it is made of, as the game numbers it.</summary>
	public int Ground => (int)(Flags >> 20 & 31);
	public static string[] Grounds => ["default", "bark", "brick", "carpet", "cloth", "concrete", "dirt", "flesh", "foliage", "glass", "grass", "gravel", "ice", "metal", "mud", "paper", "plaster", "rock", "sand", "snow", "water", "wood", "asphalt"];
}

/// <param name="Along">The way in which its picture goes to the right.</param>
/// <param name="Mirrored">Its picture is the other way around.</param>
public record struct WorldVertex( Vec3 Position, Vec3 Normal, Vec3 Along, bool Mirrored, float U, float V, float LightU, float LightV, byte R, byte G, byte B, byte A );

/// <summary>A part of the level that looks the same all over.</summary>
/// <param name="Sheet">Which picture of light it has, or -1.</param>
/// <param name="Indices">Counted from the first vertex of the level.</param>
public sealed record WorldSurface( int Material, int Sheet, int[] Indices );

/// <summary>A block with flat sides, each of which everything in it is behind.</summary>
public sealed record WorldBrush( int Material, (Vec3 Normal, float Distance, int Material)[] Sides, Vec3 Mins, Vec3 Maxs );

/// <summary>Something that moves or can be shown by itself. The first one is the level.</summary>
public sealed record WorldPart( Vec3 Mins, Vec3 Maxs, int FirstSurface, int Surfaces, int FirstBrush, int Brushes );

/// <summary>A compiled level.</summary>
public sealed class GameWorld
{
	const int Mark = 0x50534249, Version = 4, Lumps = 39;
	/// <summary>How wide each picture of light is, and that of where the sun shines.</summary>
	public const int LightSize = 512, SunSize = 1024;
	const int SheetBytes = LightSize * LightSize * 4 * 3 + SunSize * SunSize, NoSheet = 31;

	public WorldMaterial[] Materials { get; private init; }
	/// <summary>
	/// Pictures of light: one for red, green and blue each, of which the first of every four numbers counts for a flat wall, and then one of where the
	/// sun shines.
	/// </summary>
	public byte[][] Sheets { get; private init; }
	public WorldVertex[] Vertices { get; private init; }
	public WorldSurface[] Surfaces { get; private init; }
	public WorldBrush[] Brushes { get; private init; }
	public WorldPart[] Parts { get; private init; }
	/// <summary>Everything that was put into the level, as names and values.</summary>
	public Dictionary<string, string>[] Things { get; private init; }

	/// <summary>Read only what was put into a level.</summary>
	public static Dictionary<string, string>[] ReadThings( byte[] file ) => ReadThings( Encoding.Latin1.GetString( Lump( file, 37 ).Take( Lump( file, 37 ).Left ) ) );

	static ByteReader Lump( byte[] file, int number )
	{
		if ( file.Length < 8 + Lumps * 8 || BitConverter.ToInt32( file, 0 ) != Mark || BitConverter.ToInt32( file, 4 ) != Version ) throw new InvalidDataException( "Not a level of this game" );
		int length = BitConverter.ToInt32( file, 8 + number * 8 ), at = BitConverter.ToInt32( file, 12 + number * 8 );
		if ( length < 0 || at < 0 || (long)at + length > file.Length ) throw new InvalidDataException( "A level that's cut short" );
		return new( file.AsSpan( at, length ).ToArray() );
	}

	static T[] All<T>( ByteReader reader, int size, Func<ByteReader, T> read )
	{
		var all = new T[reader.Left / size];
		for ( int i = 0; i < all.Length; i++ ) all[i] = read( reader );
		return all;
	}

	public static GameWorld Read( byte[] file )
	{
		var materials = All( Lump( file, 0 ), 72, x => new WorldMaterial( x.Text( 64 ).ToLowerInvariant(), x.U32(), x.U32() ) );
		var vertices = All( Lump( file, 8 ), 68, x =>
		{
			var (at, normal) = (x.Vec(), x.Vec());
			byte blue = x.U8(), green = x.U8(), red = x.U8(), left = x.U8();
			var (u, v, lightU, lightV, along, across) = (x.F32(), x.F32(), x.F32(), x.F32(), x.Vec(), x.Vec());
			return new WorldVertex( at, normal, along, Vec3.Dot( Vec3.Cross( normal, along ), across ) < 0, u, v, lightU, lightV, red, green, blue, left );
		} );
		var indices = All( Lump( file, 9 ), 2, x => x.U16() );
		var surfaces = All( Lump( file, 7 ), 16, x =>
		{
			int material = x.U16(), sheet = x.U16(), first = x.I32(), count = x.U16(), length = x.U16(), start = x.I32();
			var own = new int[length];
			// The game's front faces wind the other way
			for ( int i = 0; i < length; i++ ) own[i] = first + indices[start + i / 3 * 3 + (3 - i % 3) % 3];
			return new WorldSurface( material, sheet == NoSheet ? -1 : sheet, own );
		} );
		return new()
		{
			Materials = materials,
			Vertices = vertices,
			Surfaces = surfaces,
			Brushes = ReadBrushes( file ),
			Sheets = All( Lump( file, 1 ), SheetBytes, x => x.Take( SheetBytes ).ToArray() ),
			Parts = All( Lump( file, 35 ), 48, x =>
			{
				var (low, high, first, count) = (x.Vec(), x.Vec(), x.I32(), x.I32());
				x.Take( 8 );
				return new WorldPart( low, high, first, count, x.I32(), x.I32() );
			} ),
			Things = ReadThings( file )
		};
	}

	static WorldBrush[] ReadBrushes( byte[] file )
	{
		var planes = All( Lump( file, 4 ), 16, x => (Normal: x.Vec(), Distance: x.F32()) );
		var sides = All( Lump( file, 5 ), 8, x => (Bits: x.U32(), Material: x.I32()) );
		int at = 0;
		return All( Lump( file, 6 ), 4, x =>
		{
			int count = x.U16(), material = x.U16();
			var own = new (Vec3, float, int)[count];
			Span<float> edges = stackalloc float[6];
			for ( int i = 0; i < count; i++ )
			{
				var side = sides[at++];
				if ( i >= 6 )
				{
					own[i] = (planes[side.Bits].Normal, planes[side.Bits].Distance, side.Material);
					continue;
				}
				// The first six are a box: its lowest and highest place along each axis
				float edge = edges[i] = BitConverter.UInt32BitsToSingle( side.Bits ), sign = i % 2 == 0 ? -1 : 1;
				own[i] = (new( i / 2 == 0 ? sign : 0, i / 2 == 1 ? sign : 0, i / 2 == 2 ? sign : 0 ), edge * sign, side.Material);
			}
			return new WorldBrush( material, own, new( edges[0], edges[2], edges[4] ), new( edges[1], edges[3], edges[5] ) );
		} );
	}

	static Dictionary<string, string>[] ReadThings( string text )
	{
		var things = new List<Dictionary<string, string>>();
		string name = null;
		for ( int at = 0; at < text.Length; at++ )
		{
			if ( text[at] == '{' ) things.Add( new( StringComparer.OrdinalIgnoreCase ) );
			if ( text[at] != '"' || things.Count == 0 ) continue;
			int end = text.IndexOf( '"', at + 1 );
			if ( end < 0 ) break;
			var word = text[(at + 1)..end];
			at = end;
			if ( name is null ) name = word;
			else
			{
				things[^1][name] = word;
				name = null;
			}
		}
		return things.ToArray();
	}

	public static float Number( string text, float otherwise = 0 ) => float.TryParse( text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number ) ? number : otherwise;

	/// <summary>Three numbers with spaces between them.</summary>
	public static Vec3 Three( string text )
	{
		var words = (text ?? "").Split( ' ', StringSplitOptions.RemoveEmptyEntries );
		return new( Number( words.ElementAtOrDefault( 0 ) ), Number( words.ElementAtOrDefault( 1 ) ), Number( words.ElementAtOrDefault( 2 ) ) );
	}
}
