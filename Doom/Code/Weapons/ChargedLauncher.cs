namespace Doom;

public abstract class ChargedLauncher : ProjectileWeapon
{
	protected abstract int ReleaseTic { get; }
	protected int AttackTic => attack is { } elapsed ? (int)(elapsed * 35) : -1;
	private TimeSince? attack;
	private bool pending;

	public override void PrimaryAttack()
	{
		if ( pending ) Launch( AimRay.Forward );
		if ( !HasPrimaryAmmo() ) return;
		attack = 0;
		pending = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy || !IsActive || !pending || attack is not { } elapsed || elapsed < ReleaseTic / 35f ) return;
		pending = false;
		Launch( AimRay.Forward );
	}

	protected override void OnHolstered()
	{
		pending = false;
		attack = null;
		base.OnHolstered();
	}
}
