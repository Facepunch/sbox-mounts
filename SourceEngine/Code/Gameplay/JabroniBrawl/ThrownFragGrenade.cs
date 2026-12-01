namespace Source1.JabroniBrawl;

public sealed class ThrownFragGrenade : ThrownGrenade
{
	protected override Color TrailTint => new Color32( 140, 200, 140, 64 );
	protected override string BounceSound => "JB.Projectile.Grenade_Frag.Bounce";
	protected override string ExplosionSound => "JB.Projectile.Grenade_Frag.Explode";
}
