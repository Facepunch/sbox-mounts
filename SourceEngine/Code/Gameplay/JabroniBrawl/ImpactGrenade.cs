namespace Source1.JabroniBrawl;

public sealed class ImpactGrenade : GrenadeWeapon
{
	protected override string Pullback => "windup";
	protected override string Throw => "throw";
	protected override float FuseTime => 30;
	protected override float ThrowSpeed => 600;
	protected override float BlastRadius => 200;
	protected override float BlastDamage => 350;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownImpactGrenade>( origin, velocity, rotation, "models/jb/proj_impact_grenade.mdl" );
}
