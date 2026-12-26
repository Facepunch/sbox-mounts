using Sandbox;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// One component on each SOTE world. A menu pickup or NPC on a Sandbox map
// never installs this. Preserve selection and charge across campaign travel.
public sealed class MapLoadout : Component, Component.INetworkListener
{
	readonly HashSet<PlayerController> equipped = new();
	readonly List<PlayerController> players = new();

	bool authority;
	protected override void OnStart() => authority = Networking.IsHost;
	void INetworkListener.OnBecameHost( Connection previous ) => authority = true;

	protected override void OnFixedUpdate()
	{
		if ( !authority || !Networking.IsHost || !MountedNpc.IsGameplay( Scene ) ) return;
		if ( Sandbox.Mounting.Directory.Get( "sote" ) is not GameMount { HasWeapons: true } ) return;
		equipped.RemoveWhere( static pc => !pc.IsValid() );
		Scene.GetAll( players );
		foreach ( var pc in players )
		{
			if ( !pc.Active || pc.GetComponentInParent<IDamageable>() is not { Health: > 0 } )
			{
				equipped.Remove( pc );
				continue;
			}
			if ( equipped.Contains( pc ) || pc.GetComponentInParent<BaseInventoryComponent>() is not {} inventory ) continue;
			if ( PickupGrant.Find( inventory, 0 ).IsValid() || PickupGrant.Grant( inventory, 0 ).IsValid() )
				equipped.Add( pc );
		}
		players.Clear();
	}

	protected override void OnDisabled()
	{
		equipped.Clear();
		players.Clear();
	}
}
