namespace Source1.JabroniBrawl;

public sealed class FragGrenade : GrenadeWeapon
{
	protected override string Pullback => "drawbackhigh";
	protected override string Throw => "throw";
	protected override float FuseTime => 2.25f;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 550;
	protected override bool CooksFuse => true;
	protected override bool CanRoll => true;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation )
		=> SpawnGrenade<ThrownFragGrenade>( origin, velocity, rotation, "models/weapons/frag_grenade_projectile.mdl" );
}
