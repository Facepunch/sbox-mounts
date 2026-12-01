namespace Source1.JabroniBrawl;

public sealed class Snowball : GrenadeWeapon
{
	protected override string Pullback => "pullback";
	protected override string Throw => "throw";
	protected override float FuseTime => 30;
	protected override float ThrowSpeed => 1200;
	protected override float BlastDamage => 5;
	protected override float BlastRadius => 0;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownSnowball>( origin, velocity, rotation, "models/weapons/snowball_projectile.mdl" );
}
