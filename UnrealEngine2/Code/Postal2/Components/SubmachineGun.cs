using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class SubmachineGun : SelectFire
{
	[Property] public float PrepTime { get; set; }
	[Property] public float EndTime { get; set; }
	enum Stage { Idle, Prepare, Firing }
	Stage right, left;

	public override void PrimaryAttack() => Start( false );
	public override void SecondaryAttack()
	{
		if ( Powered ) Start( true );
		else base.SecondaryAttack();
	}

	void Start( bool offhand )
	{
		if ( !PrimaryAutomatic || Holder is not PlayerController )
		{
			Shoot( offhand );
			return;
		}
		if ( offhand ) left = Stage.Prepare;
		else right = Stage.Prepare;
		Delay( offhand, PrepTime );
		(offhand ? LeftView : WeaponModel)?.Renderer?.Animation.Parameters.TrySet( "cycling", true );
	}

	void Shoot( bool offhand )
	{
		if ( offhand ) base.SecondaryAttack();
		else base.PrimaryAttack();
	}

	void Delay( bool offhand, float time )
	{
		if ( !Powered ) SetNextFire( time );
		else if ( offhand ) SetNextSecondaryFire( time );
		else SetNextPrimaryFire( time );
	}

	protected override void Think()
	{
		base.Think();
		Advance( ref right, false );
		if ( Powered ) Advance( ref left, true );
		else left = Stage.Idle;
	}

	void Advance( ref Stage stage, bool offhand )
	{
		if ( stage == Stage.Idle || (offhand ? NextSecondaryFire : NextPrimaryFire) > 0 ) return;
		// Even a tap completes preparation and fires the first round.
		if ( HasPrimaryAmmo() && (stage == Stage.Prepare || (offhand ? WantsSecondaryAttack() : WantsPrimaryAttack())) )
		{
			stage = Stage.Firing;
			Delay( offhand, PrimaryDelay );
			Shoot( offhand );
			return;
		}
		stage = Stage.Idle;
		Delay( offhand, EndTime );
		(offhand ? LeftView : WeaponModel)?.Renderer?.Animation.Parameters.TrySet( "cycling", false );
	}

	public override bool CanPrimaryAttack() => right == Stage.Idle && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => (Powered ? left : right) == Stage.Idle && base.CanSecondaryAttack();
	public override bool CanReload() => right == Stage.Idle && left == Stage.Idle && base.CanReload();

	protected override void OnHolstered()
	{
		right = left = Stage.Idle;
		base.OnHolstered();
	}
}
