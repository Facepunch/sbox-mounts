using System;
using System.Linq;

namespace BlackOps2.Formats;

/// <summary>What takes the place of some of a gun's materials.</summary>
/// <param name="Flags">What it brings along: 1 its pattern, 2 its own look.</param>
/// <param name="Numbers">Eight settings for its shader.</param>
public sealed record ZoneCamoMaterial( int Flags, ZoneMaterial[] From, ZoneMaterial[] To, float[] Numbers );

/// <summary>A picture to lay over a gun, and how.</summary>
public sealed record ZoneCamoPattern( ZoneImage Solid, ZoneImage Pattern, float X, float Y, float Scale );

/// <summary>All the finishes that a gun can have, by the game's own numbers.</summary>
public sealed class ZoneCamo
{
	public string Name;
	public ZoneImage SolidBase, PatternBase;
	public ZoneCamoPattern[] Patterns = [];
	public ZoneCamoMaterial[][] Materials = [];

	internal static ZoneCamo Read( Zone zone, ZonePtr at )
	{
		ZoneMaterial[] List( ZonePtr slot, int count ) => zone.Pointer( slot ) is { } list ? Enumerable.Range( 0, count ).Select( i => zone.AssetAt<ZoneMaterial>( list.At( i * 4 ) ) ).ToArray() : [];
		var camo = new ZoneCamo { Name = zone.String( at ), SolidBase = zone.AssetAt<ZoneImage>( at.At( 4 ) ), PatternBase = zone.AssetAt<ZoneImage>( at.At( 8 ) ) };
		if ( zone.Pointer( at.At( 12 ) ) is { } patterns )
			camo.Patterns = Enumerable.Range( 0, (int)zone.U32( at.At( 16 ) ) ).Select( i => patterns.At( i * 20 ) )
				.Select( p => new ZoneCamoPattern( zone.AssetAt<ZoneImage>( p ), zone.AssetAt<ZoneImage>( p.At( 4 ) ), zone.F32( p.At( 8 ) ), zone.F32( p.At( 12 ) ), zone.F32( p.At( 16 ) ) ) ).ToArray();
		if ( zone.Pointer( at.At( 20 ) ) is { } sets )
			camo.Materials = Enumerable.Range( 0, (int)zone.U32( at.At( 24 ) ) ).Select( i => sets.At( i * 8 ) )
				.Select( set => zone.Pointer( set.At( 4 ) ) is not { } list ? [] : Enumerable.Range( 0, (int)zone.U32( set ) ).Select( i => list.At( i * 44 ) )
					.Select( m => new ZoneCamoMaterial( zone.U16( m ), List( m.At( 4 ), zone.U16( m.At( 2 ) ) ), List( m.At( 8 ), zone.U16( m.At( 2 ) ) ),
						Enumerable.Range( 0, 8 ).Select( i => zone.F32( m.At( 12 + i * 4 ) ) ).ToArray() ) ).ToArray() ).ToArray();
		return camo;
	}
}
