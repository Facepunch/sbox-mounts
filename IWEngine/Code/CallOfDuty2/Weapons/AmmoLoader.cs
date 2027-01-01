namespace IWEngine.CallOfDuty2;

/// <summary>Rounds that fit into one kind of gun.</summary>
sealed class AmmoLoader( GunKind gun ) : ResourceLoader<GameMount>
{
	protected override object Load() => new BaseAmmoResource { Title = gun.Title, MaxReserve = Math.Max( gun.Weapon.MaxAmmo, gun.Weapon.StartAmmo ) };
}
