using System;
using System.Collections.Generic;
using System.IO;

namespace BlueCastle;

internal sealed class CityLayout
{
	internal const string Root = "data/models/environment/san_paulino/";
	internal const string Catalogue = Root + "zonelist.big";
	internal static readonly Vector3 Start = new( 8881.73f, 22950.89f, 1093.55f );
	internal readonly List<Zone> Zones = new();
	internal readonly List<Group> Props = new();

	internal readonly record struct Group( string File, Entry Record, Vector3 Position, float Radius )
	{
		internal float Distance( Vector3 point ) => (point - Position).Length - Radius;
	}

	internal sealed record Zone( int Number, List<Group> Full, List<Group> Proxy )
	{
		// Coast, mountains and towers without a separate skyline model.
		internal bool Horizon => Number is 86 or 319 or 336 or 337 or >= 5000 and <= 5006 or 5011 or 5012 or 5021 or 5022;

		internal float Distance( Vector3 point )
		{
			float nearest = float.MaxValue;
			foreach ( var group in Full ) nearest = Math.Min( nearest, group.Distance( point ) );
			return nearest;
		}
	}

	internal CityLayout( Func<string, Stream> open )
	{
		using var directory = open( Catalogue );
		var entries = BigArchive.Open( directory );
		foreach ( string name in entries.Keys )
		{
			if ( name.Length != 13 || !name.StartsWith( "zone_" ) || !name.EndsWith( ".big" ) ||
				!int.TryParse( name.AsSpan( 5, 4 ), out int number ) || number < 0 ) continue;
			var path = $"{Root}assets/zone_{number:0000}";
			var full = ReadGroups( open, path + ".big" );
			if ( full.Count == 0 ) continue;
			Zones.Add( new( number, full, ReadGroups( open, path + "_lod.big" ) ) );
		}

		foreach ( string file in new[] { "static_props_groups", "launch_static_props_groups" } )
			Props.AddRange( ReadGroups( open, $"{Root}placements/{file}.big" ) );
	}

	static List<Group> ReadGroups( Func<string, Stream> open, string file )
	{
		var groups = new List<Group>();
		using var stream = open( file );
		if ( stream is null ) return groups;
		var entries = BigArchive.Open( stream );
		if ( !entries.TryGetValue( "tStreamingGroupRecordArray", out var records ) ) return groups;
		var data = records.Read( stream );
		if ( data.Length % 36 != 0 ) throw new InvalidDataException( "Invalid streaming group table." );
		for ( int i = 0; i < data.Length; i += 36 )
		{
			if ( !entries.TryGetValue( $"{i / 36}.big", out var block ) ) continue;
			var position = Placement.Convert( BitConverter.ToSingle( data, i ), BitConverter.ToSingle( data, i + 4 ), BitConverter.ToSingle( data, i + 8 ) );
			float radius = BitConverter.ToSingle( data, i + 12 ) * Placement.Inches;
			if ( radius < 0 || !float.IsFinite( position.LengthSquared + radius ) )
				throw new InvalidDataException( "Invalid streaming sphere." );
			groups.Add( new( file, block, position, radius ) );
		}
		return groups;
	}

	// Mesh coordinates in the zone packages are absolute. Prop packages
	// contain local geometry and one scale, quaternion, translation per use.
	internal static Placement[] Instances( byte[] bytes )
	{
		if ( !BigArchive.Open( bytes ).TryGetValue( "tStreamingGroupSQTArray.bin", out var record ) ) return [];
		var data = record.View( bytes );
		if ( data.Length % 40 != 0 ) throw new InvalidDataException( "Invalid prop placements." );
		var instances = new Placement[data.Length / 40];
		for ( int i = 0; i < instances.Length; ++i ) instances[i] = Placement.Read( data[(i * 40)..] );
		return instances;
	}
}
