using System;
using System.Collections.Generic;
using System.Text;

namespace BlackOps2.Formats;

/// <summary>Triangles of the level itself that share a material.</summary>
/// <param name="Sheet">Which picture of the light belongs to it, if there are that many.</param>
public readonly record struct ZoneWorldSurface( ZonePtr Vertices, int VertexCount, ZonePtr Triangles, int TriangleCount, ZoneMaterial Material, int Sheet );

/// <summary>A model that the level's makers put somewhere for good. The axes point forward, left and up.</summary>
public readonly record struct ZoneWorldModel( string Name, float[] Origin, float[] Axes, float Scale )
{
	/// <summary>How far away it's still there, or 0.</summary>
	public float Far { get; init; }
	public int Index { get; init; }
}

/// <summary>The visible part of a level.</summary>
public sealed class ZoneWorld
{
	public const int VertexSize = 36;
	const int SurfaceSize = 80, ModelSize = 152;

	public ZoneWorldSurface[] Surfaces = [];
	public ZoneWorldModel[] Models = [];
	public ZoneLight Light;
	/// <summary>The rooms it's split into.</summary>
	public ZoneCells Cells = new();

	internal static ZoneWorld Read( Zone zone, ZonePtr at )
	{
		var world = new ZoneWorld { Light = ZoneLight.Read( zone, at ) };
		// The first part of the surfaces belongs to the level, the rest to things that move
		int still = (int)zone.U32( at.At( 788 ) );
		if ( zone.Pointer( at.At( 432 ) ) is { } vertices && zone.Pointer( at.At( 456 ) ) is { } triangles && zone.Pointer( at.At( 872 ) ) is { } surfaces )
		{
			world.Surfaces = new ZoneWorldSurface[Math.Min( still, (int)zone.U32( at.At( 16 ) ) )];
			for ( int i = 0; i < world.Surfaces.Length; i++ )
			{
				var s = surfaces.At( i * SurfaceSize );
				int count = zone.U16( s.At( 42 ) );
				var first = triangles.At( (int)zone.U32( s.At( 44 ) ) * 2 );
				// Some surfaces share the vertices of others and don't say how many there are
				int most = 0;
				for ( int k = 0; k < count * 3; k++ ) most = Math.Max( most, zone.U16( first.At( k * 2 ) ) + 1 );
				world.Surfaces[i] = new( vertices.At( (int)zone.U32( s.At( 12 ) ) ), most, first, count, zone.AssetAt<ZoneMaterial>( s.At( 48 ) ), zone.U8( s.At( 52 ) ) );
			}
		}
		if ( zone.Pointer( at.At( 876 ) ) is { } models )
		{
			world.Models = new ZoneWorldModel[zone.U32( at.At( 784 ) )];
			for ( int i = 0; i < world.Models.Length; i++ )
			{
				var m = models.At( i * ModelSize );
				world.Models[i] = new( zone.AssetAt<ZoneModel>( m.At( 56 ) )?.Name, Floats( zone, m.At( 4 ), 3 ), Floats( zone, m.At( 16 ), 9 ), zone.F32( m.At( 52 ) ) ) { Far = zone.F32( m ), Index = i };
			}
		}
		world.Cells = ZoneCells.Read( zone, at, still );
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
