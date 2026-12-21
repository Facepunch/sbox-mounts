using Sandbox;
using Sandbox.Mounting;
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace SourceEngine2.Base;

// Loose s&box games store game resources as JSON in the compiled DATA block.
sealed class NativeResourceLoader( Content content, string file ) : ResourceLoader
{
	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var block = CompiledResource.Read( bytes ).GetBlock( "DATA" );
		if ( JsonNode.Parse( block.TrimEnd( (byte)0 ), new JsonNodeOptions { PropertyNameCaseInsensitive = true } ) is not JsonObject data ) return null;

		if ( file.EndsWith( ".sound_c", StringComparison.OrdinalIgnoreCase ) )
		{
			if ( Application.IsHeadless || data["Sounds"] is not JsonArray sounds ) return null;
			data.Remove( "Sounds" );
			var sound = new SoundEvent();
			sound.Deserialize( data );
			sound.Sounds = sounds.Select( x => content.FindDependency( Reference( x ), ResourceType.Sound ) )
				.Where( x => x is not null ).Select( x => SoundFile.Load( x ) ).Where( x => x is not null ).ToList();
			return sound.Sounds.Count > 0 ? sound : null;
		}

		if ( data["SoundCollection"] is JsonObject collection )
		{
			foreach ( var (key, value) in collection.ToArray() )
				if ( Reference( value ) is { } name )
					collection[key] = Application.IsHeadless ? null : content.FindDependency( name, ResourceType.GameResource ) ?? name;
		}

		var surface = new Surface();
		surface.Deserialize( data );
		return surface;
	}

	static string Reference( JsonNode node ) => (node is JsonObject obj ? obj["Path"] : node)?.GetValue<string>();
}
