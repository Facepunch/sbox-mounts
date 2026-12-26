namespace EvolutionEngine;

/// <summary>Adds the enemies to the mount.</summary>
internal static class WarframeNpcs
{
	public static void Register( MountContext context, WarframeMount mount )
	{
		foreach ( var definition in NpcDefinition.All )
		{
			// Reading an enemy's properties takes too long here, but animations show whether this version of the game has it.
			if ( !definition.Clips().All( x => mount.ModelHeaders.Contains( x.Path ) ) )
			{
				Log.Warning( $"Skipping {definition.Id}, because this version of the game lacks some of its animations" );
				continue;
			}

			var model = new NpcModelLoader( definition ) { HasRagdoll = true };
			context.Add( ResourceType.Model, ModelName( definition ), model );
			var prefab = new NpcPrefabLoader( definition, model );
			// The Sandbox game lists prefabs with this tag in its spawn menu.
			prefab.Tags.Add( "npc" );
			context.Add( ResourceType.PrefabFile, $"entities/npcs/{definition.Id}.prefab", prefab );
		}
	}

	static string ModelName( NpcDefinition definition ) => $"models/npcs/{definition.Id}";

	public static string ModelPath( WarframeMount mount, NpcDefinition definition ) => $"mount://{mount.Ident}/{ModelName( definition )}.vmdl";
}
