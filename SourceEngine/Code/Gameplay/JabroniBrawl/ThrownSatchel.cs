namespace Source1.JabroniBrawl;

public sealed class ThrownSatchel : SurfaceCharge
{
	protected override float HullSize => 10;
	protected override float Gravity => 480;
	protected override string BlastSound => "JB.Projectile.Satchel.Explode";

	protected override void Hit( SceneTraceResult hit )
	{
		if ( hit.HasTag( "source1_sky" ) || hit.StartedSolid )
		{
			GameObject.Destroy();
			return;
		}
		Attach( ConfirmContactFace( hit ), 0.6f );
	}
}
