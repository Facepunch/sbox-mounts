namespace Source1.JabroniBrawl;

public sealed class ChaffGrenade : GrenadeWeapon
{
	protected override string Pullback => "pullback_high";
	protected override string Throw => "throw";
	protected override float FuseTime => 3;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 172;
	protected override float BlastDamage => 0;
	protected override bool CooksFuse => true;
	protected override float? SecondaryFuseTime => FuseTime;
	protected override float SpinScale => 1;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
	{
		var grenade = SpawnGrenade<ThrownChaffGrenade>( origin, velocity, rotation, "models/weapons/chaff_grenade_projectile.mdl" );
		if ( grenade.IsValid() ) grenade.ContactDetonation = SecondaryPrimed;
		return grenade;
	}
}
