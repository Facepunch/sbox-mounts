using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc;

public abstract partial class GameMount
{
	internal virtual void ConfigureMapNpc( MapBuilder map, BspFile bsp, Entity entity, Npc npc ) { }

	internal bool TrySpawnNpc( MapBuilder map, BspFile bsp, Entity entity )
	{
		var path = $"mount://{Ident}/entities/npcs/{entity.ClassName}.prefab";
		if ( GetByPath( path ) is not NpcPrefabLoader ) return false;

		var prefab = PrefabFile.Load( path );
		if ( prefab is null ) return false;
		var go = GameObject.Clone( prefab, new Transform( entity.Origin, entity.Rotation ), startEnabled: false );
		go.Name = MapBuilder.EntityName( entity );
		if ( go.GetComponent<Npc>( true ) is { } npc )
		{
			npc.ApplyMapSettings( entity );
			npc.Body = entity.GetInt( "body" );
			npc.Skin = entity.GetInt( "skin" );
			if ( npc.Definition?.UsesSkillHealth != true && entity.GetFloat( "health" ) > 0 ) npc.Health = entity.GetFloat( "health" );
			ConfigureMapNpc( map, bsp, entity, npc );
			var actor = npc.AddMapActor();
			actor.Npc = npc;
			map.RegisterMonster( actor, entity, npc.Renderer );
			npc.ConfigureMapEntity( entity );
		}
		else
		{
			go.GetComponent<PosedCorpse>( true )?.ConfigureMapEntity( entity );
			if ( !string.IsNullOrEmpty( entity.TargetName ) )
			{
				var marker = go.AddComponent<Relay>();
				marker.TargetName = entity.TargetName;
				map.RegisterTarget( entity, marker, null, null, null, nameof( MapEntity.Kill ) );
			}
		}
		go.Enabled = true;
		return true;
	}
}
