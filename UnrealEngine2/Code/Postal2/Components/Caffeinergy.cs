using Sandbox;

namespace UnrealEngine2.Postal2;

public sealed class Caffeinergy : Weapons.Weapon
{
	[Property] public string DrinkSoundPath { get; set; }

	public override void PrimaryAttack() => Drink();
	public override bool CanSecondaryAttack() => false;

	[Rpc.Host( NetFlags.OwnerOnly )]
	void Drink()
	{
		if ( Inventory is not { } inventory || !IsActive ) return;
		var effect = inventory.GetComponent<CaffeinergyEffect>();
		bool first = !effect.IsValid();
		if ( first ) effect = inventory.GameObject.AddComponent<CaffeinergyEffect>();
		effect.Activate();
		if ( first ) inventory.GameObject.Network.Refresh( effect );
		PlayDrink( inventory.WorldPosition );
		inventory.Remove( this );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayDrink( Vector3 position )
	{
		if ( !Application.IsHeadless && SoundFile.Load( DrinkSoundPath ) is { } sample && Sound.PlayFile( sample ) is { } handle )
			handle.Position = position;
	}
}

public sealed class CaffeinergyEffect : Component
{
	[Sync( SyncFlags.FromHost )] TimeUntil expires { get; set; }
	public bool Active => expires > 0;
	internal void Activate() => expires = 29.9f;
}
