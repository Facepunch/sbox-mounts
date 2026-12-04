namespace Diesel;

public sealed partial class PaydayMount
{
	/// <summary>Discover resources from the game's own path dictionary, without an external hashlist.</summary>
	(List<string> Banks, List<string> Levels) IndexResources( MountContext context )
	{
		ulong worldType = IdString.Hash( "world" );
		ulong textureType = IdString.Hash( "texture" );
		ulong unitType = IdString.Hash( "unit" );
		ulong animationType = IdString.Hash( "animation" );
		ulong effectType = IdString.Hash( "effect" );
		ulong materialType = IdString.Hash( "material_config" );
		ulong bankType = IdString.Hash( "bnk" );
		if ( !Database.Entries.ContainsKey( (IdString.Hash( "idstring_lookup" ), IdString.Hash( "idstring_lookup" )) ) )
			throw new InvalidDataException( "PAYDAY idstring lookup is missing." );
		int maps = 0, textures = 0, models = 0, materials = 0;
		var banks = new List<string>();
		var levels = new List<string>();
		foreach ( var (hash, name) in Database.Names )
		{
			bool Has( ulong type ) => Database.Entries.ContainsKey( (type, hash) );
			if ( Has( effectType ) )
			{
				try
				{
					var definition = GetEffect( name );
					context.Add( ResourceType.GameResource, $"{name}.pdeffect", new PaydayEffectLoader( name ) );
					if ( definition.HasPlayback )
					{
						var effect = new PaydayEffectPrefabLoader( name );
						effect.Tags.Add( "entity" );
						context.Add( ResourceType.PrefabFile, $"entities/{name}.prefab", effect );
					}
				}
				catch ( Exception e ) { IndexError( context, $"effect {name}", e ); }
			}
			if ( Has( animationType ) ) animationPaths.Add( name );
			if ( Has( bankType ) ) banks.Add( name );
			if ( Has( materialType ) )
			{
				try
				{
					// Slots may contain path separators; hashes preserve their identities.
					foreach ( var (slot, definition) in MaterialConfig.Read( Database.Find( "material_config", name ) ) )
					{
						if ( definition.Hidden ) continue;
						IndexEnvironmentalDecal( name, slot, definition );
						context.Add( ResourceType.Material, $"{name}.material_config/{slot:x16}",
							new DieselMaterialLoader( BrowserMaterials, name, slot, definition.Name ) );
						materials++;
					}
				}
				catch ( Exception e ) { IndexError( context, $"material {name}", e ); }
			}
			if ( Has( textureType ) )
			{
				context.Add( ResourceType.Texture, $"{name}.texture", new DieselTextureLoader( Textures, name ) );
				textures++;
			}
			if ( Has( unitType ) )
			{
				UnitNames.TryAdd( hash, name );
				UnitMetadata metadata = null;
				try { metadata = GetUnitMetadata( name ); }
				catch ( Exception e ) { IndexError( context, $"unit {name}", e ); }
				if ( metadata is not null )
				{
					RegisterDebris( context, name, metadata.Object );
					try
					{
						if ( UnitModel.DescribeForBrowser( Database, name, metadata.Unit, metadata.ObjectPath, metadata.Object ) is { } info )
						{
							bool ragdoll = info.Kind == UnitKind.Character && new RagdollDefinition( metadata.Object ).Validate() is null;
							context.Add( ResourceType.Model, $"{name}.unit", new PaydayModelLoader( name, info, ragdoll ) );
							models++;
						}
					}
					catch ( Exception e ) { IndexError( context, $"model {name}", e ); }
				}
			}
			if ( name.StartsWith( "levels/", StringComparison.Ordinal ) && Has( worldType ) )
			{
				context.Add( ResourceType.Scene, $"{name}.world", new MapLoader( name ) );
				levels.Add( name[..name.LastIndexOf( '/' )] );
				maps++;
			}
		}
		if ( maps == 0 ) context.AddError( "No PAYDAY worlds were found in the installed bundles." );
		Log.Info( $"PAYDAY: indexed {Database.Entries.Count} resources, {maps} worlds, {textures} textures, {models} models and {materials} materials." );
		return (banks, levels.Distinct( StringComparer.Ordinal ).ToList());
	}

	void IndexError( MountContext context, string resource, Exception exception )
	{
		string message = $"PAYDAY {resource}: {exception.Message}";
		Log.Warning( message );
		context.AddError( message );
	}
}
