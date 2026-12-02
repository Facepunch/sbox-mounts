namespace Source1.JabroniBrawl;

public sealed class ThrownImpactGrenade : ThrownGrenade
{
	protected override string ExplosionSound => "JB.Projectile.Grenade_Impact.Explode";
	protected override float TrailWidth => 12;

	protected override void OnContact( SceneTraceResult contact ) => Detonate( contact );
}
