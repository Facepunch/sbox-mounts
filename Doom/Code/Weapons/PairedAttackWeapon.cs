namespace Doom;

public abstract class PairedAttackWeapon : Weapon
{
	protected int CycleTic => cycle is { } elapsed ? (int)(elapsed * 35) : -1;
	protected bool Struck { get; private set; }
	private TimeSince? cycle;
	private bool secondPending;

	public override void PrimaryAttack()
	{
		if ( secondPending ) SecondStrike();
		BeginPair();
		cycle = 0;
		secondPending = true;
		Struck = Strike();
	}

	protected virtual void BeginPair() { }
	protected abstract bool Strike();

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( IsProxy || !IsHeld || cycle is not { } elapsed ) return;
		if ( secondPending && elapsed >= 4f / 35 ) SecondStrike();
		if ( elapsed >= 9f / 35 ) cycle = null;
	}

	private void SecondStrike()
	{
		secondPending = false;
		Struck = Strike();
	}

	protected override void OnHolstered()
	{
		cycle = null;
		secondPending = false;
		base.OnHolstered();
	}
}
