using Sandbox;
using Sandbox.Mounting;
using System;
using System.Text.Json.Nodes;

namespace SourceEngine2.Base;

// Loose s&box games already contain particle components. Only import the effect hierarchy.
sealed class NativeParticleLoader( Content content, string file ) : ResourceLoader
{
	PrefabFile prefab;

	protected override object Load()
	{
		if ( content.Read( file ) is not { } bytes ) return null;
		var block = CompiledResource.Read( bytes ).GetBlock( "DATA" );
		if ( JsonNode.Parse( block.TrimEnd( (byte)0 ) )?["RootObject"] is not JsonObject root ) return null;

		var builder = new PrefabBuilder().WithName( Path );
		using ( builder.Scope() )
			new GameObject( false ).Deserialize( Effect( root ), new GameObject.DeserializeOptions { DisableScripts = true } );
		return prefab = builder.Create();
	}

	JsonObject Effect( JsonObject node )
	{
		var result = new JsonObject();
		foreach ( var key in new[] { "__guid", "__version", "Name", "Position", "Rotation", "Scale", "Enabled" } )
			if ( node[key] is { } value ) result[key] = value.DeepClone();

		var components = new JsonArray();
		if ( node["Components"] is JsonArray source )
		{
			foreach ( JsonObject data in source )
			{
				var type = (string)data["__type"];
				if ( type is not ("Sandbox.ParticleEffect" or "Sandbox.ParticleSphereEmitter" or "Sandbox.ParticleConeEmitter"
					or "Sandbox.ParticleSpriteRenderer" or "Sandbox.ParticleTrailRenderer" or "TemporaryEffect") ) continue;

				var component = data.DeepClone();
				if ( component["Sprite"] is JsonObject sprite && sprite["data"]?["Animations"] is JsonArray animations && animations is [JsonObject animation]
					&& animation["Frames"] is JsonArray frames && frames is [JsonObject frame] )
				{
					var texture = frame["Texture"];
					var name = (string)(texture is JsonObject obj ? obj["compiled"] : texture);
					if ( content.FindDependency( name, ResourceType.Texture ) is { } path )
						component["Sprite"] = path + "/static.sprite";
				}
				components.Add( component );
			}
		}
		result["Components"] = components;
		if ( node["Children"] is JsonArray children )
		{
			var effects = new JsonArray();
			foreach ( JsonObject child in children ) effects.Add( Effect( child ) );
			result["Children"] = effects;
		}
		return result;
	}

	protected override void Shutdown()
	{
		if ( prefab is not null ) PrefabBuilder.Destroy( prefab );
		prefab = null;
	}
}
