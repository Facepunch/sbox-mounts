namespace Quake.Mods.Mg3;

[Hide]
public sealed class HealthUpgrades : Component, IHealthCapacity
{
	[Sync( SyncFlags.FromHost )] public int Flags { get; set; }
	float IHealthCapacity.Maximum => 50 + 10 * System.Numerics.BitOperations.PopCount( (uint)Flags );
}

[Hide]
public sealed class CapacityPickup : Component, Component.ITriggerListener
{
	[Property] public BaseAmmoResource Pool { get; set; }
	[Property] public int Flag { get; set; }
	[Property] public string Sound { get; set; }
	[Property] public Doo OnPickup { get; set; }

	void ITriggerListener.OnTriggerEnter( Collider other )
	{
		if ( !Networking.IsHost || GameObject.IsDestroyed || !other.IsValid() || other.GetComponentInParent<PlayerController>() is not { } player
			|| CampaignLoadout.Vitals( player ) is not { Health: > 0 } health ) return;
		bool acquired;
		float limit;
		if ( Pool is not null )
		{
			var inventory = player.GetComponentInChildren<BaseInventoryComponent>();
			if ( !inventory.IsValid() ) return;
			var upgrades = inventory.GetOrAddComponent<AmmoUpgrades>();
			int flags = upgrades.Flags.GetValueOrDefault( Pool.ResourcePath );
			acquired = (flags & Flag) == 0;
			upgrades.Flags[Pool.ResourcePath] = flags | Flag;
			limit = Ammo.Limit( inventory, Pool );
			if ( acquired ) inventory.SetAmmo( Pool, (int)limit );
		}
		else
		{
			var upgrades = player.GetOrAddComponent<HealthUpgrades>();
			acquired = (upgrades.Flags & Flag) == 0;
			upgrades.Flags |= Flag;
			limit = DamageRules.HealthLimit( health );
			if ( acquired ) health.Health = System.Math.Max( health.Health, limit );
		}
		var title = Pool?.Title ?? "health";
		MapSecrets.ShowMessage( acquired ? $"Maximum {title} increased to {limit:0}" : $"{title} upgrade already collected", player.Network.Owner );
		if ( Sound is not null ) MapAudio.Play( Sound, player.WorldPosition );
		player.RunDoo( OnPickup, c => c.SetArgument( "user", player.GameObject ) );
		GameObject.Destroy();
	}
}
