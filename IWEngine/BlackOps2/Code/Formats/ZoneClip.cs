using System;
using System.Collections.Generic;

namespace BlackOps2.Formats;

/// <summary>A solid block of a level: the corners of its hull, three numbers each, and what it stops.</summary>
public readonly record struct ZoneBrush( float[] Corners, uint Stops )
{
	/// <summary>Nobody can stand still on it.</summary>
	public bool IsSlippery { get; init; }
}

/// <summary>What is solid in a level but can't always be seen, such as the walls that keep players in.</summary>
public sealed class ZoneClip
{
	const int BrushSize = 96, ModelSize = 76, NodeSize = 20;
	/// <summary>Bits of what a block stops: everything, players and the undead.</summary>
	public const uint Solid = 1, Players = 0x10000, Monsters = 0x20000;
	/// <summary>The bit of a side's surface that says it's slippery.</summary>
	const uint Slippery = 2;

	/// <summary>The blocks of the level itself, and then those of each thing in it that can move.</summary>
	public ZoneBrush[][] Models = [];

	internal static ZoneClip Read( Zone zone, ZonePtr at )
	{
		var clip = new ZoneClip();
		int count = zone.U16( at.At( 64 ) );
		if ( zone.Pointer( at.At( 68 ) ) is not { } brushes || zone.Pointer( at.At( 148 ) ) is not { } models ) return clip;
		var all = new ZoneBrush[count];
		for ( int i = 0; i < count; i++ ) all[i] = ReadBrush( zone, brushes.At( i * BrushSize ) );

		var nodes = zone.Pointer( at.At( 36 ) );
		clip.Models = new ZoneBrush[zone.U32( at.At( 144 ) )][];
		var taken = new HashSet<int>();
		for ( int i = clip.Models.Length - 1; i >= 0; i-- )
		{
			var found = new HashSet<int>();
			// The level's own blocks are all that no other model has
			if ( i > 0 && nodes is { } first ) Collect( zone, first, (int)zone.U32( models.At( i * ModelSize + 68 ) ), found );
			else for ( int k = 0; k < count; k++ ) if ( !taken.Contains( k ) ) found.Add( k );
			taken.UnionWith( found );
			clip.Models[i] = [.. System.Linq.Enumerable.Select( found, x => all[x] )];
		}
		return clip;
	}

	static void Collect( Zone zone, ZonePtr nodes, int index, HashSet<int> found )
	{
		if ( index == 0 ) return;
		var node = nodes.At( index * NodeSize );
		int count = (short)zone.U16( node.At( 2 ) );
		if ( count > 0 )
		{
			if ( zone.Pointer( node.At( 8 ) ) is { } brushes )
				for ( int i = 0; i < count; i++ ) found.Add( zone.U16( brushes.At( i * 2 ) ) );
			return;
		}
		if ( count < 0 ) Collect( zone, nodes, index + 1, found );
		for ( int i = 0; i < 2; i++ )
			if ( zone.U16( node.At( 16 + i * 2 ) ) is > 0 and var child ) Collect( zone, nodes, index + child, found );
	}

	internal static ZoneBrush ReadBrush( Zone zone, ZonePtr at )
	{
		int count = (int)zone.U32( at.At( 84 ) );
		var corners = new float[count * 3];
		if ( zone.Pointer( at.At( 88 ) ) is { } points )
			for ( int i = 0; i < corners.Length; i++ ) corners[i] = zone.F32( points.At( i * 4 ) );
		// The six straight sides first, then the others
		bool slips = false;
		for ( int i = 0; i < 6; i++ ) slips |= (zone.U32( at.At( 60 + i * 4 ) ) & Slippery) != 0;
		if ( zone.Pointer( at.At( 32 ) ) is { } sides )
			for ( int i = 0; i < zone.U32( at.At( 28 ) ); i++ ) slips |= (zone.U32( sides.At( i * 12 + 8 ) ) & Slippery) != 0;
		return new( corners, zone.U32( at.At( 12 ) ) ) { IsSlippery = slips };
	}
}
