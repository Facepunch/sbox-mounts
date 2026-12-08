namespace UnrealEngine2.Postal2.Weapons;

internal readonly record struct EquipSounds( string Select, string Holster )
{
	public void Apply( Weapon weapon, string mount )
	{
		weapon.SelectSoundPath = Path( Select );
		weapon.HolsterSoundPath = Path( Holster );

		string Path( string sample ) => string.IsNullOrEmpty( sample ) ? null : $"mount://{mount}/sounds/{sample}.vsnd";
	}
}
