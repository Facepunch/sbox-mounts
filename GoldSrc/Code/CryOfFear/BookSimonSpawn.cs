using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Hide]
public sealed class BookSimonSpawn : MapEntity, Component.ITriggerListener
{
	const string PrefabPath = "mount://cof/entities/npcs/monster_booksimon.prefab";

	[Property, Hide] public string SpawnMarker { get; set; }

	bool _fired;

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || !CanTrigger || _fired || !other.IsValid() ||
			!other.GetComponentInParent<PlayerController>().IsValid() ) return;

		_fired = true;
		if ( Map.Find( SpawnMarker ) is { } marker && GameObject.GetPrefab( PrefabPath ) is { IsValid: true } prefab )
		{
			var actor = Monster.CloneSpawn( prefab, Map, marker.WorldTransform, "monster_booksimon" );
			Map.Entities.Add( actor );
			actor.GameObject.Enabled = true;
		}

		Fire( OnTrigger, GameObject, detached: true );
		RemoveAfter( 0.1f );
	}
}
