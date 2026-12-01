namespace Source1.JabroniBrawl;

public sealed class Xm16 : BulletWeapon
{
	public Xm16()
	{
		UsesAmmo = false;
		UsesClips = false;
		PunchPitch = new( -6.75f, -5.5f );
		PunchYaw = new( -3.2f, 3.2f );
	}

	protected override bool UseSpreadDisk => true;
	public override Vector2 CurrentSpread => SpreadDegrees( 0.05f );

	internal override string SelectAttackClip( WeaponClips clips ) => $"fire{Game.Random.Int( 1, 3 )}";
}
