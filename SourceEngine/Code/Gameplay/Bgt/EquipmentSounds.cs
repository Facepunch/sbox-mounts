namespace Source1.Bgt;

/// <summary>BGT's draw and holster sounds are weapon-script events.</summary>
public sealed class EquipmentSounds : Component, BaseCombatWeapon.IEvents
{
	void BaseCombatWeapon.IEvents.OnWeaponEvent( BaseCombatWeapon weapon, string name )
	{
		if ( Application.IsDedicatedServer || name is not (WeaponEvents.Deploy or WeaponEvents.Holster) || weapon is not Weapon mounted ) return;
		mounted.Setup.Data ??= WeaponSetup.ReadData( mounted );
		Sounds.PlayWeaponSound( mounted, name );
	}
}
