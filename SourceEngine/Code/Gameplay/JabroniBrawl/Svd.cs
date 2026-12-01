namespace Source1.JabroniBrawl;

public sealed class Svd : ScopedRifle
{
	public Svd()
	{
		PunchPitch = new( -10.8f, -7.2f );
		PunchYaw = new( -3.6f, 3.6f );
	}

	protected override string ScopeTexture => "scope_sniper_pso1";
	protected override float HipSpread => 0.0325f;
}
