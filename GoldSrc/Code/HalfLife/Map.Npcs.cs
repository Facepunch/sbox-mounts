using GoldSrc.Bsp;
using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc;

public partial class HalfLifeMount
{
	// Movable brushes, including chairs, can support a seated actor.
	private static IEnumerable<BBox> PushableBounds( BspFile bsp )
	{
		foreach ( var entity in bsp.Entities )
		{
			if ( entity.ClassName != "func_pushable" || entity.BrushModelIndex <= 0 || entity.BrushModelIndex >= bsp.Models.Length ) continue;
			var model = bsp.Models[entity.BrushModelIndex];
			var offset = entity.Origin + Vector3.Up;
			yield return new BBox( model.Mins + offset, model.Maxs + offset );
		}
	}

	private static Vector3 PlacePerson( BspFile bsp, Vector3 origin, Npc npc )
	{
		var radius = npc.Definition.Radius;
		var mins = new Vector3( -radius, -radius, 0 );
		var floor = bsp.DropToHumanHull( origin, mins, npc is SittingScientist );
		var end = floor ?? origin + Vector3.Down * 256;
		foreach ( var box in PushableBounds( bsp ) )
		{
			if ( origin.x + radius <= box.Mins.x || origin.x - radius >= box.Maxs.x
				|| origin.y + radius <= box.Mins.y || origin.y - radius >= box.Maxs.y
				|| origin.z + npc.Definition.Height <= box.Mins.z || end.z > box.Maxs.z ) continue;

			// Preserve the authored origin when the actor already overlaps its support.
			if ( origin.z <= box.Maxs.z ) return origin;
			floor = end = origin.WithZ( box.Maxs.z );
		}
		return floor ?? origin;
	}

	internal override bool TrySpawnPointEntity( MapBuilder map, BspFile bsp, Entity entity ) =>
		TrySpawnPickup( map, entity ) || TrySpawnNpc( map, bsp, entity );

	private bool TrySpawnNpc( MapBuilder map, BspFile bsp, Entity entity )
	{
		var path = $"mount://{Ident}/entities/npcs/{entity.ClassName}.prefab";
		if ( GetByPath( path ) is not NpcPrefabLoader ) return false;

		var prefab = PrefabFile.Load( path );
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

	private static void ConfigureMapNpc( MapBuilder map, BspFile bsp, Entity entity, Npc npc )
	{
		if ( npc is Personnel or GMan )
		{
			npc.HoldMapPosition();
			if ( npc is Personnel person ) person.PreDisaster = (entity.SpawnFlags & 256) != 0;
			npc.WorldPosition = PlacePerson( bsp, entity.Origin, npc );
			if ( npc is SittingScientist seated ) seated.PlacedOnMapHull = true;
		}
		if ( entity.ClassName is "monster_generic" or "monster_furniture"
			&& map.LoadMountedModel( entity.GetString( "model" ) ) is { IsError: false } model )
		{
			npc.ModelPath = model.ResourcePath;
			npc.Renderer.Model = model;
		}
	}
}
