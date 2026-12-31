using System;
using System.Collections.Generic;
using System.Text;

namespace IWEngine.WorldAtWar.Formats;

/// <summary>Triangles of the level itself that share a material.</summary>
/// <param name="Sheet">Which picture of the light belongs to it, if there are that many.</param>
public readonly record struct ZoneWorldSurface( ZonePtr Vertices, int VertexCount, ZonePtr Triangles, int TriangleCount, ZoneMaterial Material, int Sheet )
{
	/// <summary>Which of the map's lamps shines on it. The first is none.</summary>
	public int Lamp { get; init; }
}

/// <summary>A model that the level's makers put somewhere for good. The axes point forward, left and up.</summary>
public readonly record struct ZoneWorldModel( string Name, float[] Origin, float[] Axes, float Scale )
{
	/// <summary>How far away it's still there, or 0.</summary>
	public float Far { get; init; }
}

/// <summary>The visible part of a level.</summary>
public sealed class ZoneWorld
{
	public const int VertexSize = 44;
	const int SurfaceSize = 52, ModelSize = 92, ShapeSize = 56, Static = 604;

	/// <summary>Light for everything that isn't a wall.</summary>
	public ZoneGrid Grid;
	public ZoneWorldSurface[] Surfaces = [];
	/// <summary>What each of the things that can move looks like, seen from its own middle. Entities call them by number, and the first is the level itself.</summary>
	public ZoneWorldSurface[][] Shapes = [];
	public ZoneWorldModel[] Models = [];
	/// <summary>Where the sun's light goes and its colour, or null.</summary>
	public (float[] Way, float[] Color)? Sun;
	/// <summary>The model around the whole level.</summary>
	public string Sky;
	/// <summary>The picture of what is far away, on the six sides of a box.</summary>
	public ZoneImage SkyImage;
	/// <summary>Pictures of the light on the walls, each in two halves: plain light above light from one side. Which side is in the alpha of both.</summary>
	public ZoneImage[] Sheets = [];
	/// <summary>How much of its lamp reaches each part of a wall, in pictures that belong to those.</summary>
	public ZoneImage[] Reaches = [];

	internal static ZoneWorld Read( Zone zone, ZonePtr at )
	{
		var world = new ZoneWorld { Sky = zone.String( at.At( 48 ) ), Grid = ZoneGrid.Read( zone, at.At( 296 ) ) };
		if ( zone.Pointer( at.At( 216 ) ) is { } sun ) world.Sun = (Floats( zone, sun.At( 16 ), 3 ), Floats( zone, sun.At( 4 ), 3 ));
		world.SkyImage = zone.AssetAt<ZoneImage>( at.At( 40 ) );
		if ( zone.Pointer( at.At( 292 ) ) is { } sheets )
		{
			world.Sheets = new ZoneImage[zone.U32( at.At( 288 ) )];
			world.Reaches = new ZoneImage[world.Sheets.Length];
			for ( int i = 0; i < world.Sheets.Length; i++ ) world.Reaches[i] = zone.AssetAt<ZoneImage>( sheets.At( i * 8 ) );
			for ( int i = 0; i < world.Sheets.Length; i++ ) world.Sheets[i] = zone.AssetAt<ZoneImage>( sheets.At( i * 8 + 4 ) );
		}
		// The first part of the surfaces belongs to the level, the rest to things that move
		int still = (int)zone.U32( at.At( Static + 4 ) );
		if ( zone.Pointer( at.At( 56 ) ) is { } vertices && zone.Pointer( at.At( 20 ) ) is { } triangles && zone.Pointer( at.At( Static + 76 ) ) is { } surfaces )
		{
			ZoneWorldSurface Surface( int index )
			{
				var s = surfaces.At( index * SurfaceSize );
				return new( vertices.At( (int)zone.U32( s.At( 4 ) ) * VertexSize ), zone.U16( s.At( 8 ) ), triangles.At( (int)zone.U32( s.At( 12 ) ) * 2 ), zone.U16( s.At( 10 ) ),
					zone.AssetAt<ZoneMaterial>( s.At( 20 ) ), zone.U8( s.At( 24 ) ) )
				{ Lamp = zone.U8( s.At( 26 ) ) };
			}
			int all = (int)zone.U32( at.At( 24 ) );
			world.Surfaces = new ZoneWorldSurface[Math.Min( still, all )];
			for ( int i = 0; i < world.Surfaces.Length; i++ ) world.Surfaces[i] = Surface( i );
			if ( zone.Pointer( at.At( 364 ) ) is { } shapes )
			{
				world.Shapes = new ZoneWorldSurface[zone.U32( at.At( 360 ) )][];
				for ( int i = 0; i < world.Shapes.Length; i++ )
				{
					var shape = shapes.At( i * ShapeSize );
					int count = i == 0 ? 0 : zone.U16( shape.At( 48 ) ), first = zone.U16( shape.At( 52 ) );
					world.Shapes[i] = first + count > all ? [] : new ZoneWorldSurface[count];
					for ( int k = 0; k < world.Shapes[i].Length; k++ ) world.Shapes[i][k] = Surface( first + k );
				}
			}
		}
		if ( zone.Pointer( at.At( Static + 84 ) ) is { } models )
		{
			world.Models = new ZoneWorldModel[zone.U32( at.At( Static ) )];
			for ( int i = 0; i < world.Models.Length; i++ )
			{
				var m = models.At( i * ModelSize );
				world.Models[i] = new( zone.AssetAt<ZoneModel>( m.At( 56 ) )?.Name, Floats( zone, m.At( 4 ), 3 ), Floats( zone, m.At( 16 ), 9 ), zone.F32( m.At( 52 ) ) ) { Far = zone.F32( m ) };
			}
		}
		return world;
	}

	static float[] Floats( Zone zone, ZonePtr at, int count )
	{
		var all = new float[count];
		for ( int i = 0; i < count; i++ ) all[i] = zone.F32( at.At( i * 4 ) );
		return all;
	}

	/// <summary>The things in a level that do something, each a list of keys and values.</summary>
	internal static Dictionary<string, string>[] ReadEntities( Zone zone, ZonePtr at )
	{
		if ( zone.Pointer( at.At( 4 ) ) is not { } text ) return [];
		var all = new List<Dictionary<string, string>>();
		Dictionary<string, string> entity = null;
		foreach ( var line in Encoding.Latin1.GetString( zone.Bytes( text, (int)zone.U32( at.At( 8 ) ) ) ).Split( '\n' ) )
		{
			var row = line.Trim();
			if ( row == "{" ) entity = [];
			else if ( row == "}" && entity is not null )
			{
				all.Add( entity );
				entity = null;
			}
			else if ( entity is not null && row.Split( '"' ) is { Length: 5 } parts ) entity[parts[1]] = parts[3];
		}
		return all.ToArray();
	}
}
