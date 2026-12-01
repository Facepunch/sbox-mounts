namespace Source1.JabroniBrawl;

public sealed class Railgun : BulletWeapon
{
	public Railgun()
	{
		PrimaryDelay = 1.05f;
		TracerFrequency = 1;
		PunchPitch = new( -18, -14 );
		PunchYaw = new( -15, 15 );
	}

	protected override int PrimaryAmmoPerShot => 5;
	internal override bool UseDefaultMuzzleFlash => false;
	public override Vector2 CurrentSpread => Vector2.Zero;

	public override bool HasPrimaryAmmo() => !IsHeld || !UsesAmmo || Ammo1 >= PrimaryAmmoPerShot;

	protected override void DrawTracer( Vector3 start, Vector3 end ) => RailgunEffect.Create( start, end );
}
