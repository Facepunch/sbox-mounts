namespace Doom;

public sealed class Chaingun : PairedAttackWeapon
{
	private bool accurate, repeating;

	protected override bool WantsPrimaryAttack()
	{
		bool held = base.WantsPrimaryAttack();
		if ( !held ) repeating = false;
		return held;
	}

	protected override void BeginPair()
	{
		accurate = !repeating;
		repeating = true;
	}

	protected override bool Strike()
	{
		if ( !TakePrimaryAmmo( 1 ) ) return false;
		FireHitscan( accurate ? 0 : 360f / 16384 );
		return true;
	}

	protected override void OnHolstered()
	{
		repeating = false;
		base.OnHolstered();
	}

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 4 ) return;
		int tic = CycleTic;
		DrawFrame( painter, center, tic is >= 4 and < 8 ? 1 : 0 );
		if ( Struck && tic is >= 0 and < 9 ) DrawFrame( painter, center, tic < 4 ? 2 : 3 );
	}
}
