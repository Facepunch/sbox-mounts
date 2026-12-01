namespace Source1.JabroniBrawl;

public sealed class BouncyGrenade : GrenadeWeapon
{
	protected override string Pullback => "pullback";
	protected override string Throw => "throw";
	protected override float FuseTime => 300;
	protected override float ThrowSpeed => 400;
	protected override float BlastRadius => BlastDamage * 3.5f;
	protected override bool HasSecondary => false;
	protected override float SpinScale => 1;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownBouncyGrenade>( origin, velocity, rotation, "models/weapons/bounce_grenade_projectile.mdl" );
}
