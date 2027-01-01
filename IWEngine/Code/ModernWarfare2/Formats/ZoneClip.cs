using System;
using System.Collections.Generic;
using System.Linq;

namespace IWEngine.ModernWarfare2.Formats;

/// <summary>A solid block of a level: the corners of its hull, three numbers each, and what it stops.</summary>
public readonly record struct ZoneBrush( float[] Corners, uint Stops )
{
	/// <summary>What cuts it out of its box: which way each side looks, and how far that is from the middle of the map.</summary>
	public (float X, float Y, float Z, float Far)[] Sides { get; init; } = [];
	/// <summary>All sides and what they are like, for blocks that say where players can climb.</summary>
	public (float X, float Y, float Z, float Far, uint Flags)[] Climbs { get; init; }
}

/// <summary>What is solid in a level but can't always be seen, such as the walls that keep players in.</summary>
public sealed class ZoneClip
{
	const int BrushSize = 48, SideSize = 16, BoxSize = 24, ModelSize = 68, NodeSize = 24, NodeOfModel = 64;
	/// <summary>What the sides are painted with.</summary>
	const int LookSize = 16, LookFlags = 8;
	/// <summary>Corners may be this far outside of the other sides, as their numbers aren't exact, and closer ones count as one.</summary>
	const float Slack = 0.1f, Same = 0.05f;
	/// <summary>Bits of what a block stops: everything, and players.</summary>
	public const uint Solid = 1, Players = 0x10000;

	/// <summary>The blocks of the level itself, and then those of each thing in it that can move.</summary>
	public ZoneBrush[][] Models = [];

	internal static ZoneClip Read( Zone zone, ZonePtr at )
	{
		var clip = new ZoneClip();
		var looks = zone.Pointer( at.At( 48 ) );
		int count = zone.U16( at.At( 272 ) );
		if ( zone.Pointer( at.At( 280 ) ) is not { } brushes || zone.Pointer( at.At( 264 ) ) is not { } models || zone.Pointer( at.At( 288 ) ) is not { } boxes || zone.Pointer( at.At( 296 ) ) is not { } stops ) return clip;
		var all = new ZoneBrush[count];
		for ( int i = 0; i < count; i++ ) all[i] = ReadBrush( zone, brushes.At( i * BrushSize ), boxes.At( i * BoxSize ), zone.U32( stops.At( i * 4 ) ), looks );

		var nodes = zone.Pointer( at.At( 128 ) );
		clip.Models = new ZoneBrush[zone.U32( at.At( 256 ) )][];
		var taken = new HashSet<int>();
		for ( int i = clip.Models.Length - 1; i >= 0; i-- )
		{
			var found = new HashSet<int>();
			// The level's own blocks are all that no other model has
			if ( i > 0 && nodes is { } first ) Collect( zone, first, (int)zone.U32( models.At( i * ModelSize + NodeOfModel ) ), found );
			else for ( int k = 0; k < count; k++ ) if ( !taken.Contains( k ) ) found.Add( k );
			taken.UnionWith( found );
			clip.Models[i] = [.. found.Select( x => all[x] )];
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

	/// <summary>The game only stores the sides of a block: a box around it, and what cuts pieces off that.</summary>
	static ZoneBrush ReadBrush( Zone zone, ZonePtr at, ZonePtr box, uint stops, ZonePtr? looks )
	{
		var planes = new List<(double X, double Y, double Z, double Far)>();
		var flags = new List<uint>();
		uint look( int material ) => looks is { } first ? zone.U32( first.At( material * LookSize + LookFlags ) ) : 0;
		for ( int i = 0; i < 3; i++ )
		{
			double middle = zone.F32( box.At( i * 4 ) ), half = zone.F32( box.At( 12 + i * 4 ) ), low = middle - half, high = middle + half;
			planes.Add( (i == 0 ? 1 : 0, i == 1 ? 1 : 0, i == 2 ? 1 : 0, high) );
			planes.Add( (i == 0 ? -1 : 0, i == 1 ? -1 : 0, i == 2 ? -1 : 0, -low) );
			flags.Add( look( zone.U16( at.At( 24 + 6 + i * 2 ) ) ) );
			flags.Add( look( zone.U16( at.At( 24 + i * 2 ) ) ) );
		}
		if ( zone.Pointer( at.At( 8 ) ) is { } sides )
			for ( int i = 0; i < zone.U16( at ); i++ )
			{
				if ( zone.Pointer( sides.At( i * SideSize ) ) is not { } plane ) continue;
				planes.Add( (zone.F32( plane ), zone.F32( plane.At( 4 ) ), zone.F32( plane.At( 8 ) ), zone.F32( plane.At( 12 ) )) );
				flags.Add( look( (int)zone.U16( sides.At( i * SideSize + 8 ) ) ) );
			}
		return new( CornersOf( planes ), stops ) { Sides = planes.Skip( 6 ).Select( x => ((float)x.X, (float)x.Y, (float)x.Z, (float)x.Far) ).ToArray(), Climbs = flags.Any( ClimbMarks.IsMarked ) ? planes.Select( ( x, i ) => ((float)x.X, (float)x.Y, (float)x.Z, (float)x.Far, flags[i]) ).ToArray() : null };
	}

	/// <summary>Where three sides meet that no other side cuts off.</summary>
	internal static float[] CornersOf( List<(double X, double Y, double Z, double Far)> planes )
	{
		var corners = new List<(double X, double Y, double Z)>();
		for ( int i = 0; i < planes.Count; i++ )
			for ( int j = i + 1; j < planes.Count; j++ )
			{
				var (a, b) = (planes[i], planes[j]);
				double cx = a.Y * b.Z - a.Z * b.Y, cy = a.Z * b.X - a.X * b.Z, cz = a.X * b.Y - a.Y * b.X;
				if ( cx * cx + cy * cy + cz * cz < 1e-8 ) continue;
				for ( int k = j + 1; k < planes.Count; k++ )
				{
					var c = planes[k];
					double size = cx * c.X + cy * c.Y + cz * c.Z;
					if ( Math.Abs( size ) < 1e-5 ) continue;
					double x = (a.Far * (b.Y * c.Z - b.Z * c.Y) + b.Far * (c.Y * a.Z - c.Z * a.Y) + c.Far * cx) / size;
					double y = (a.Far * (b.Z * c.X - b.X * c.Z) + b.Far * (c.Z * a.X - c.X * a.Z) + c.Far * cy) / size;
					double z = (a.Far * (b.X * c.Y - b.Y * c.X) + b.Far * (c.X * a.Y - c.Y * a.X) + c.Far * cz) / size;
					bool cut = false;
					foreach ( var p in planes )
						if ( p.X * x + p.Y * y + p.Z * z > p.Far + Slack )
						{
							cut = true;
							break;
						}
					if ( cut || corners.Exists( p => Math.Abs( p.X - x ) < Same && Math.Abs( p.Y - y ) < Same && Math.Abs( p.Z - z ) < Same ) ) continue;
					corners.Add( (x, y, z) );
				}
			}
		return corners.SelectMany( p => new[] { (float)p.X, (float)p.Y, (float)p.Z } ).ToArray();
	}
}
