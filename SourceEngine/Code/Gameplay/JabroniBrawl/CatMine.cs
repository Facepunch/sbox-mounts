namespace Source1.JabroniBrawl;

public sealed class CatMine : GrenadeWeapon
{
	protected override string Pullback => "attack_pullback";
	protected override string Throw => "attack_throw";
	protected override bool CanRoll => true;
	protected override float RollHeight => 0.325f;
	protected override float SpinScale => 1;
	protected override float FuseTime => 20;
	protected override float ThrowSpeed => 1200;
	protected override float BlastRadius => 450;
	protected override float BlastDamage => 300;

	protected override ThrownGrenade SpawnGrenade( Vector3 origin, Vector3 velocity, Rotation rotation ) =>
		SpawnGrenade<ThrownCatMine>( origin, velocity, rotation, CatMineActor.CatModel );
}
