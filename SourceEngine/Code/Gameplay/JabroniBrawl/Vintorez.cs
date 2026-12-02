namespace Source1.JabroniBrawl;

public sealed class Vintorez : ScopedRifle
{
	public Vintorez()
	{
		PunchPitch = new( -6.7f, -5.2f );
		PunchYaw = new( -3.6f, 3.6f );
	}

	protected override string ScopeTexture => "scope_sniper_pso1";
	protected override float HipSpread => 0.035f;
}
