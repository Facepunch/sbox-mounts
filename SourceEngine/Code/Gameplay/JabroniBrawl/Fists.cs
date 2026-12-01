namespace Source1.JabroniBrawl;

public sealed class Fists : DelayedMeleeWeapon
{
	public Fists() : base( 10, 0.15f )
	{
		SecondaryDelay = PrimaryDelay;
		SecondaryAutomatic = true;
		Handedness = WeaponHandedness.Both;
		PunchResponse = PunchResponses.AddImpulse;
	}

	protected override float ContactDelay => 0;

	public override bool CanPrimaryAttack() => !HasPendingContact && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !HasPendingContact && !IsReloading && NextSecondaryFire <= 0;
	public override void SecondaryAttack() => Swing( alternate: true );

	protected override string SwingClip( bool hit, bool alternate ) => alternate ? "right" : "left";

	protected override void OnSwingStarted( SceneTraceResult hit, bool alternate )
		=> KickView( new Angles( Game.Random.Float( -2, 2 ), alternate ? -5 : 5, 0 ) );

	public override void DrawCrosshair( Painter painter, Vector2 center ) { }
	protected override bool OnDrop() => false;
}
