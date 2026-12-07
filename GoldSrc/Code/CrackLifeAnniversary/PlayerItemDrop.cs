using GoldSrc.Maps;

namespace GoldSrc.CrackLifeAnniversary;

/// <summary>player_giveitem spawns a pickup at the recipient's feet.</summary>
[Hide]
public sealed class PlayerItemDrop : MapEntity
{
	[Property] public string PrefabPath { get; set; }

	public override void Trigger( GameObject activator = null )
	{
		if ( !Networking.IsHost || !CanTrigger ) return;
		var player = activator?.GetComponentInParent<PlayerController>()
			?? Scene.GetAllComponents<PlayerController>().FirstOrDefault();
		if ( !player.IsValid() || GameObject.GetPrefab( PrefabPath ) is not { IsValid: true } prefab ) return;

		var pickup = prefab.Clone( new Transform( player.WorldPosition ) );
		pickup.NetworkSpawn( true, null );
	}

	public override void TurnOff( GameObject activator = null ) => Trigger( activator );
}
