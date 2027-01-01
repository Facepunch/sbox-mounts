using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace BlueCastle;

internal static class FortuneZone
{
	internal static string ZonePath( FortuneCity area, string zone )
	{
		var folder = zone == "main_menu" ? zone : area.Area;
		return $"{FortuneCity.Environment}/{folder}/{zone}.big";
	}

	internal static void CollectTextures( Func<string, Stream> open, FortuneCity area, string zone, MapTextures textures )
	{
		using var stream = open( ZonePath( area, zone ) );
		var files = BigArchive.Open( stream );
		foreach ( var (file, record) in files )
		{
			if ( !file.EndsWith( ".tex", StringComparison.OrdinalIgnoreCase ) || record.Length < 24 ) continue;
			textures.Add( record.Read( stream ) );
		}
	}

	internal static void Read( Func<string, Stream> open, FortuneCity area, string zone, Action<string, List<MapGeometry>, Placement> place )
	{
		using var stream = open( ZonePath( area, zone ) );
		var files = BigArchive.Open( stream );
		var organization = files["ZONE_ORGANIZATION.big"].Read( stream );
		foreach ( var (name, transform) in FortuneCity.Instances( organization ) )
		{
			if ( area.Name == "main_menu" && zone != "main_menu" && name is "s01_globe_02_b" or "s01_globe_03" ) continue;
			var bytes = files[name + ".big"].Read( stream );
			place( name, MapGeometry.Read( bytes, false ).ToList(), transform );
		}
	}

	internal static void SharedTextures( Func<string, Stream> open, FortuneCity layout, MapTextures textures )
	{
		using var bulk = open( $"data/models/special/bulk_{layout.Area}.big" );
		if ( bulk is null ) return;
		foreach ( var (file, entry) in BigArchive.Open( bulk ) )
			if ( file.EndsWith( ".big", StringComparison.OrdinalIgnoreCase ) ) textures.AddEmbedded( entry.Read( bulk ) );
	}

	internal static void Populate( Func<string, Stream> open, FortuneCity.ObjectList objects, MapTextures textures,
		Action<string, List<MapGeometry>, Placement> place )
	{
		using var assets = open( BigArchive.Filename );
		using var props = open( "data/cine_props.big" );
		var models = BigArchive.Open( assets );
		var cinematic = BigArchive.Open( props );

		byte[] Package( string file, Entry entry, Dictionary<string, Entry> directory, Stream source )
		{
			if ( directory.TryGetValue( file + ".tex", out var skin ) && skin.Length >= 24 ) textures.Add( skin.Read( source ) );
			return entry.Read( source );
		}

		byte[] Find( string key )
		{
			if ( models.TryGetValue( key + ".big", out var entry ) ) return Package( key, entry, models, assets );
			if ( cinematic.TryGetValue( key + ".big", out entry ) ) return Package( key, entry, cinematic, props );
			if ( !objects.Aliases.TryGetValue( key, out var aliases ) ) return null;
			foreach ( var alias in aliases )
			{
				string file = alias[(alias.LastIndexOf( '/' ) + 1)..] + ".big";
				if ( models.TryGetValue( file, out entry ) ) return Package( file[..^4], entry, models, assets );
				if ( cinematic.TryGetValue( file, out entry ) ) return Package( file[..^4], entry, cinematic, props );
				if ( !alias.StartsWith( "data/models/" ) ) continue;
				using var source = open( alias + ".big" );
				if ( source is null || source.Length is < 24 or > 67108864 ) continue;
				var bytes = new byte[(int)source.Length];
				source.ReadExactly( bytes );
				return bytes;
			}
			return null;
		}

		var items = new List<(string Name, Placement Pose)>( objects.Items );
		foreach ( var parents in objects.Attachments.GroupBy( a => a.Parent ) )
		{
			var data = Find( parents.Key );
			if ( data is null ) continue;
			var sockets = Sockets( data );
			foreach ( var parent in parents )
			{
				var used = new Dictionary<string, int>();
				foreach ( string child in parent.Children )
				{
					int index = used.GetValueOrDefault( child );
					used[child] = index + 1;
					string key = Socket( child, index );
					if ( key is not null && sockets.TryGetValue( key, out var socket ) )
						items.Add( (child, parent.Pose.Combine( socket )) );
				}
			}
		}
		foreach ( var group in items.GroupBy( item => item.Name ) )
		{
			var bytes = Find( group.Key );
			if ( bytes is null ) continue; // Logical items with no static model
			var parts = MapGeometry.Read( bytes, false ).ToList();
			if ( parts.Count == 0 ) continue;
			foreach ( var part in parts ) SelectDisplay( group.Key, part.Draws );
			textures.AddEmbedded( bytes );
			foreach ( var item in group ) place( item.Name, parts, item.Pose );
		}
	}

	// Slot machines and their controls store the dynamic, damaged, off and
	// winning displays on the same faces. Only _win placements show a win.
	static void SelectDisplay( string name, List<Draw> draws )
	{
		if ( name == "bouncer" )
		{
			draws.RemoveAll( AlternateBumper );
			return;
		}

		if ( !draws.Exists( d => d.Shape == "slot_screen_staticShape" ) ) return;
		bool won = name.EndsWith( "_win", StringComparison.Ordinal ) &&
			draws.Exists( d => d.Shape == "slot_screen_staticWinShape" );
		var screen = won ? "slot_screen_staticWinShape" : "slot_screen_staticShape";
		draws.RemoveAll( d => d.Shape.StartsWith( "slot_screen_", StringComparison.Ordinal ) && d.Shape != screen );

		// The roulette sign also has a second set of lights for a win.
		if ( name == "roulette_screen" )
			draws.RemoveAll( d => d.Shape.EndsWith( "WinShape", StringComparison.Ordinal ) );
	}

	// Keep the base red pads for the static arena. The ring meshes
	// already include the light panels under the team-colour overlays.
	static bool AlternateBumper( Draw draw )
	{
		var name = draw.Shape;
		if ( name.StartsWith( "geo_toplights_", StringComparison.Ordinal ) ||
			name.StartsWith( "geo_botlights_", StringComparison.Ordinal ) ) return true;

		if ( name.EndsWith( "_redShape", StringComparison.Ordinal ) ) return false;
		return name.StartsWith( "geo_top_bumper_", StringComparison.Ordinal ) ||
			name.StartsWith( "geo_bottom_bumper_", StringComparison.Ordinal );
	}

	static string Socket( string child, int index ) => child switch
	{
		"velvetpole" => index == 0 ? "pos" : "pos1",
		"beer" => index == 0 ? "loc_beer" : "loc_beer1",
		"garbagebag" => $"loc_garbage_{index + 1}",
		"plates" => "loc_plates",
		"coffeepot" => "loc_coffee",
		"wine" => "loc_vodka",
		"whiskey" => "loc_whisky",
		"pushbroom" => "loc_pushbroom",
		"acetylenetank" => "loc_item",
		"parasol" => "loc_parasol_attach_point",
		_ => null
	};

	// The handles, shelves and rope ends are named nodes in the parent.
	static Dictionary<string, Placement> Sockets( byte[] data )
	{
		var poses = new Dictionary<string, Placement>();
		foreach ( var mesh in MapGeometry.Read( data, false ) )
		{
			var nodes = new Dictionary<int, (string Name, int Parent, Placement Pose)>();
			foreach ( var (path, field) in BigArchive.Open( mesh.Data ) )
			{
				if ( field.Length != 52 || !(path.StartsWith( "geo_" ) || path.StartsWith( "LOC_" )) ) continue;
				var bytes = field.View( mesh.Data );
				string name = path[(path.LastIndexOf( '.' ) + 1)..].ToLowerInvariant();
				nodes[BitConverter.ToInt32( bytes )] = (name, BitConverter.ToInt32( bytes[4..] ), Placement.Read( bytes[12..], node: true ));
			}
			foreach ( var current in nodes.Values )
			{
				if ( !current.Name.StartsWith( "loc_" ) && !current.Name.StartsWith( "pos" ) ) continue;
				var pose = current.Pose;
				int id = current.Parent, count = 0;
				while ( nodes.TryGetValue( id, out var parent ) )
				{
					if ( ++count > nodes.Count ) throw new InvalidDataException( "Invalid attachment hierarchy." );
					pose = parent.Pose.Combine( pose );
					if ( parent.Parent == id ) break;
					id = parent.Parent;
				}
				poses[current.Name] = pose;
			}
		}
		return poses;
	}
}
