using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace REEngine.DeadRising;

internal sealed class ItemPrefabs( MapSource source )
{
	readonly Dictionary<int, SceneFile.Instance[]> numbered = new();
	readonly Dictionary<string, SceneFile.Instance[]> prefabs = new();

	SceneFile.Instance[] Prefab( string path )
	{
		if ( prefabs.TryGetValue( path, out var existing ) ) return existing;
		if ( !source.Has( path ) ) return [];
		var scene = new SceneFile( source.Read( path ) );
		return prefabs[path] = scene.Models.Where( x => x.Path.EndsWith( ".mesh" ) &&
			(x.Path.StartsWith( "item/" ) || x.Path.StartsWith( "event/" ) || x.Path.StartsWith( "setmodel/" )) ).ToArray();
	}

	SceneFile.Instance[] Numbered( string model, int number )
	{
		if ( numbered.TryGetValue( number, out var result ) ) return result;
		SceneFile.Instance[] Find( string id ) => Prefab( $"item/prefab/iteminstance/pref_item{id}_{number}.pfb.18" );
		result = model.Length > 2 ? Find( model[2..] ) : [];
		// Some layout names identify a class shared by several models.
		// The instance number in the prefab name disambiguates the item.
		for ( int i = 1; result.Length == 0 && i <= 0x23b; ++i ) result = Find( $"{i:x4}" );
		return numbered[number] = result;
	}

	internal IEnumerable<SceneFile.Instance> Resolve( ObjectLayout row )
	{
		string label = row.Label;
		bool vehicle = label.StartsWith( "uvehicleom" );
		string model = "";
		if ( vehicle || label.StartsWith( "uom" ) )
		{
			var id = label[(vehicle ? 10 : 3)..].Split( '_' )[0];
			if ( id.Length is >= 1 and <= 4 && id.All( char.IsAsciiHexDigit ) ) model = "om" + id.PadLeft( 4, '0' );
		}
		if ( vehicle )
		{
			var type = model switch
			{
				"om0009" => "2doorcar",
				"om0098" => "4doorcar",
				"om0099" => "truck",
				"om009a" => "hammer",
				"om009b" => "bike",
				"om009d" => "bicycle",
				_ => ""
			};
			return Prefab( $"character/vehicle/prefab/vehicle_{model}_{type}.pfb.18" );
		}

		if ( row.Number is >= 0 and < 65534 )
		{
			var choices = Numbered( model, row.Number );
			if ( choices.Length != 0 )
			{
				foreach ( var part in choices )
					if ( part.Path.Contains( "/" + model + "/" ) ) return [part];
				return [choices[0]];
			}
		}
		if ( label == "uevitem" ) label = model = Path.GetFileName( row.Resource );
		foreach ( var folder in new[] { "omitem", "evitem", "om/door", "om/autodoor", "om", "om/bomb" } )
		{
			var parts = Prefab( $"item/prefab/{folder}/pref_{label}.pfb.18" );
			if ( parts.Length != 0 ) return parts;
		}

		if ( model.Length == 0 || model == "om009e" ) return [];
		string path = (model.StartsWith( "evo" ) ? "event/model/ev/" : "item/model/om/") + model + "/" + model;
		if ( !source.Has( path + ".mesh.240424828" ) ) return [];
		return [new( path + ".mesh", path + ".mdf2", MapPlacement.Identity )];
	}
}
