namespace Source1.JabroniBrawl;

public sealed class SmokeGrenade : GrenadeWeapon
{
	protected override string Pullback => "pullback_high";
	protected override string Throw => "throw";
	protected override float FuseTime => 3;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 0;
	protected override float BlastDamage => 0;
	protected override bool CooksFuse => true;
	protected override float? SecondaryFuseTime => 0;
	protected override float SpinScale => 1;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownSmokeGrenade>( origin, velocity, rotation, "models/weapons/smoke_grenade_projectile.mdl" );
}
