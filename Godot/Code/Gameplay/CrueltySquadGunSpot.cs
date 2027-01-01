using System;

namespace CrueltySquad;

/// <summary>
/// Where a level has a gun lying (Gun_Pickup.tscn): puts the real one there when the game starts, to fall and settle as the
/// game's does (<see cref="CrueltySquadDroppedGun"/>). It isn't built into the level because a gun is its own networked object.
/// </summary>
public sealed class CrueltySquadGunSpot : Component
{
	[Property] public string WeaponId { get; set; }

	protected override void OnStart()
	{
		if ( Scene.IsEditor || !Networking.IsHost || string.IsNullOrEmpty( WeaponId ) )
			return;

		try
		{
			var gun = GameObject.GetPrefab( $"mount://crueltysquad/weapons/{WeaponId}.prefab" )?.Clone( new Transform( WorldPosition, WorldRotation ) );
			if ( gun is null )
				return;
			gun.Components.Get<CrueltySquadDroppedGun>( FindMode.EverythingInSelfAndDescendants )?.Toss( Vector3.Zero );
			gun.NetworkSpawn();
		}
		catch ( Exception e )
		{
			Log.Warning( $"Cruelty Squad: placing {WeaponId}: {e.Message}" );
		}
	}
}
