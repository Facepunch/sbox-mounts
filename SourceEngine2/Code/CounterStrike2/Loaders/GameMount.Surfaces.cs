using Sandbox;
using SourceEngine2.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace SourceEngine2.CounterStrike2;

sealed partial class GameMount
{
	internal override Dictionary<string, SurfaceImpact> ReadSurfaceImpacts( Content content )
	{
		if ( content.Read( "scripts/surfaceproperties_impact_effects.txt" ) is not { } bytes ) return null;

		var paths = new Dictionary<string, SurfaceImpact>( StringComparer.OrdinalIgnoreCase );
		foreach ( var row in SurfaceRows( bytes ) )
		{
			var group = row.GetValueOrDefault( "impactDecalName" );
			var decal = string.IsNullOrEmpty( group ) ? group : $"mount://{Ident}/{DecalGroups.File}/{group}.prefab";
			paths[row["surfacePropertyName"]] = new( row.GetValueOrDefault( "effect" ), decal );
		}
		return paths;
	}

	// Both CS2 surface tables contain flat records with fields in arbitrary order.
	internal static List<Dictionary<string, string>> SurfaceRows( byte[] bytes )
	{
		var rows = new List<Dictionary<string, string>>();
		var row = new Dictionary<string, string>();
		foreach ( var line in Encoding.UTF8.GetString( bytes ).AsSpan().EnumerateLines() )
		{
			var field = line.Trim();
			if ( field.StartsWith( "}" ) )
			{
				if ( row.ContainsKey( "surfacePropertyName" ) ) rows.Add( row );
				row = new();
				continue;
			}

			var separator = field.IndexOf( '=' );
			if ( separator < 0 ) continue;
			var value = field[(separator + 1)..].Trim();
			if ( value.StartsWith( "resource:" ) ) value = value["resource:".Length..];
			row[field[..separator].Trim().ToString()] = value.Trim( '"' ).ToString();
		}
		return rows;
	}

	internal override string[] SurfaceSoundBanks =>
		["game_sounds_footsteps",
		 "game_sounds_physics",
		 "ambience/game_sounds_inferno"];

	internal override void ApplySurfaceSounds( string name, SurfaceLibrary library, ref Surface.SurfaceSoundCollection sounds )
	{
		var step = $"CT_{name}.StepLeft";
		sounds.FootLeft = library.Sound( step, sounds.FootLeft );
		sounds.FootRight = library.Sound( step, sounds.FootRight );
		sounds.FootLand = library.Sound( $"Land_{name}.StepLeft", sounds.FootLand );
	}
}
