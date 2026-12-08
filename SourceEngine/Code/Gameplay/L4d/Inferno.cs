namespace Source1.L4d;

[Hide]
public sealed class Inferno : GroundFire
{
	protected override int MaxFlames => 32;
	protected override float Spacing => 50;
	protected override float Lifetime => 15;
	protected override float BurnDamage( GameObject target ) => target.GetComponent<PlayerController>().IsValid() ? 2 : 10;
}
