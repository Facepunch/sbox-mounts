using System;
using System.Collections.Generic;
using System.IO;

namespace BlueCastle;

// Some areas reference shared finishes by name without bundling a
// second copy of the texture. Look at the other zone directories only
// on a miss, and read just the requested BCT from its original file.
internal sealed class FortuneTextures( Func<string, Stream> open )
{
	readonly Dictionary<string, (string Path, Entry Image)> index = new( StringComparer.OrdinalIgnoreCase );
	readonly MapTextures shared = new();
	bool ready;

	internal MapTextures.Image? Read( string name )
	{
		if ( name is "" or "$glass" or "crowdsprite" or "seatsprite" or "gselfillumtexture" ) return null;
		name = name switch
		{
			"case_cm6ee9" => "attache_case_cm",
			"backstage2americana_lod_cm" => "americana_lod_cm",
			"color_black_cm" => "color_black",
			"floor_marble_brown" => "floor_marble_brown_cm",
			_ => name
		};
		if ( !ready ) Index();
		if ( shared.Read( name ) is { } local ) return local;
		if ( !index.TryGetValue( name, out var source ) ) return null;

		using var stream = open( source.Path );
		var bytes = source.Image.Read( stream );
		var image = ItemTexture.Read( bytes, new Entry( 0, bytes.Length, bytes.Length, false ) );
		return image is null ? null : new MapTextures.Image( bytes, image );
	}

	void Index()
	{
		var visited = new HashSet<string>();
		foreach ( var area in FortuneCity.Layouts( open ) )
			foreach ( var zone in area.Zones )
			{
				string path = FortuneZone.ZonePath( area, zone );
				if ( !visited.Add( path ) ) continue;
				using var stream = open( path );
				if ( stream is null ) continue;
				foreach ( var (name, bank) in BigArchive.Open( stream ) )
				{
					if ( !name.EndsWith( ".tex", StringComparison.OrdinalIgnoreCase ) || bank.Compressed || bank.Length < 24 ) continue;
					stream.Position = bank.Offset;
					foreach ( var (file, entry) in BigArchive.Open( stream, bank.Length, bank.Offset, out _ ) )
					{
						string key = file.EndsWith( ".bct", StringComparison.OrdinalIgnoreCase ) ? file[..^4] : file;
						if ( !index.TryGetValue( key, out var old ) || old.Image.Length < entry.Length )
							index[key] = (path, entry);
					}
				}
			}

		foreach ( string path in new[] { BigArchive.Filename, "data/cine_props.big" } )
		{
			using var stream = open( path );
			if ( stream is null ) continue;
			var directory = BigArchive.Open( stream );
			foreach ( string model in new[] { "moneybooth", "spotlight", "sbvaulthandledoor", "cine_attachecase_bottom" } )
			{
				if ( directory.TryGetValue( model + ".big", out var bundle ) ) shared.AddEmbedded( bundle.Read( stream ) );
			}
		}
		using var stack = open( "data/models/interactables/dollarstack.tex" );
		if ( stack is not null && stack.Length is >= 24 and <= 16777216 )
		{
			var bytes = new byte[(int)stack.Length];
			stack.ReadExactly( bytes );
			shared.Add( bytes );
		}
		ready = true;
	}
}
