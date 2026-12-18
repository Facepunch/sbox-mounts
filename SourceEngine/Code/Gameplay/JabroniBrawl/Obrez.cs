namespace Source1.JabroniBrawl;

public sealed class Obrez : ScopedRifle
{
	const string FireClip = "fire01";
	const string BoltClip = "bolt_pull";
	const float FireDuration = 20f / 30f;
	const float BoltDuration = 62f / 30f;

	TimeUntil? _boltStarts;
	TimeUntil _boltEnds;

	public Obrez()
	{
		PunchPitch = new( -40, -30 );
		PunchYaw = new( -10, 10 );
	}

	protected override string ScopeTexture => "scope_sniper_ul";
	protected override float HipSpread => 0.04f;

	bool CyclingBolt => _boltStarts.HasValue || _boltEnds > 0;

	public override bool CanPrimaryAttack() => !CyclingBolt && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !CyclingBolt && base.CanSecondaryAttack();
	public override bool CanReload() => !CyclingBolt && base.CanReload();

	public override void PrimaryAttack()
	{
		var rounds = Clip1;
		base.PrimaryAttack();
		if ( Clip1 < rounds ) _boltStarts = (TimeUntil)Duration( FireClip, FireDuration );
	}

	protected override void Think()
	{
		base.Think();
		if ( _boltStarts is not { } start || start > 0 || IsDeploying || IsReloading ) return;

		_boltStarts = null;
		SetZoom( 0 );
		if ( Clip1 == 0 )
		{
			SetNextFire( 0 );
			return;
		}

		var duration = Duration( BoltClip, BoltDuration );
		_boltEnds = duration;
		SetNextFire( duration );
		(WeaponModel as SourceViewModel)?.PlayBolt();
	}

	protected override void OnHolstered()
	{
		if ( _boltEnds > 0 ) _boltStarts = (TimeUntil)0;
		_boltEnds = 0;
		base.OnHolstered();
	}

	float Duration( string clip, float fallback )
	{
		var duration = WeaponClips.Duration( Setup.ViewModel, clip );
		return duration > 0 ? duration : fallback;
	}
}
