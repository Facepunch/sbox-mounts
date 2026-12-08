namespace Doom;

public sealed class RocketLauncher : ChargedLauncher
{
	protected override int ReleaseTic => 8;

	public override void DrawHud( Painter painter, Vector2 center )
	{
		if ( Owner is not { ThirdPerson: false } || Frames?.Length != 6 ) return;
		int tic = AttackTic;
		DrawFrame( painter, center, tic is >= 0 and < 20 ? 1 : 0 );
		if ( tic is >= 0 and < 15 ) DrawFrame( painter, center, tic switch { < 3 => 2, < 7 => 3, < 11 => 4, _ => 5 } );
	}
}
