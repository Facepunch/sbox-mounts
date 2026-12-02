namespace Source1.JabroniBrawl;

public abstract class InstagibWeapon : BulletWeapon
{
	internal const float RefireTime = 1.05f;

	protected InstagibWeapon()
	{
		UsesAmmo = false;
		PrimaryDelay = SecondaryDelay = RefireTime;
		SecondaryAutomatic = true;
		TracerFrequency = 1;
	}

	internal override bool UseDefaultMuzzleFlash => false;

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => Vector2.Zero;

	public override bool HasSecondaryAmmo() => true;
	public override bool CanSecondaryAttack() => NextSecondaryFire <= 0 && CanPrimaryAttack();
	public override void SecondaryAttack() => PrimaryAttack();

	public override void PrimaryAttack()
	{
		base.PrimaryAttack();
		SetNextFire( PrimaryDelay );
	}

	protected static void DrawZapTracer( Vector3 start, Vector3 end, Color tint )
	{
		var travel = end - start;
		if ( travel.LengthSquared <= 0 ) return;
		Tracer.Create( "particle/zap_white", start, travel.Normal, travel.Length, 256, 6, 5000, Mount.GameId, tint, growTime: 0.1f );
	}
}
