namespace Source1.JabroniBrawl;

public sealed class Flashbang : GrenadeWeapon
{
	protected override string Pullback => "pullback_high";
	protected override string Throw => "throw";
	protected override float FuseTime => 2;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 500;
	protected override float BlastDamage => 0;
	protected override bool CooksFuse => true;
	protected override float? SecondaryFuseTime => FuseTime;
	protected override float SpinScale => 1;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
	{
		var grenade = SpawnGrenade<ThrownFlashbang>( origin, velocity, rotation, "models/weapons/flash_grenade_projectile.mdl" );
		if ( grenade.IsValid() ) grenade.ContactDetonation = SecondaryPrimed;
		return grenade;
	}
}
