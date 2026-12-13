namespace Quake;

[Hide]
public sealed class SupplyOrigin : Component
{
	internal SupplyRespawn Spawn { get; set; }

	internal void Collected( BaseInventoryComponent inventory )
	{
		if ( !Spawn.IsValid() ) return;
		_ = Spawn.Restock( GetComponent<HealthPickup>() is { Amount: 100 } ? inventory.GetComponentInParent<PlayerController>() : null );
		Spawn = null;
	}
}

[Hide]
public sealed class SupplyRespawn : Component
{
	[Property] public GameObject Template { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public string Sound { get; set; }

	protected override void OnStart()
	{
		if ( Networking.IsHost ) Place();
	}

	internal async Task Restock( PlayerController megaHealthOwner )
	{
		if ( megaHealthOwner.IsValid() )
		{
			await GameTask.DelaySeconds( 5 );
			while ( IsValid && megaHealthOwner.IsValid() && CampaignLoadout.Vitals( megaHealthOwner ) is { } health
				&& health.Health > DamageRules.HealthLimit( health ) )
				await GameTask.DelaySeconds( 1 );
		}
		await GameTask.DelaySeconds( Delay );
		if ( !IsValid ) return;
		Place();
		if ( Sound is not null ) MapAudio.Play( Sound, WorldPosition );
	}

	private void Place()
	{
		if ( !Template.IsValid() ) return;
		var item = Template.Clone( WorldTransform, GameObject, false );
		item.AddComponent<SupplyOrigin>().Spawn = this;
		item.Enabled = true;
		if ( Networking.IsActive ) item.NetworkSpawn();
	}
}
