namespace Doom;

public sealed class RocketLauncher : ChargedLauncher
{
	protected override int ReleaseTic => 8;

	protected override void DrawFirstPerson( Painter painter, Vector2 center )
	{
		int tic = AttackTic;
		UpdateReadyBob( tic, 20 );
		DrawFrame( painter, center, tic is >= 0 and < 20 ? 1 : 0 );
		if ( tic is >= 0 and < 15 ) DrawFrame( painter, center, tic switch { < 3 => 2, < 7 => 3, < 11 => 4, _ => 5 } );
	}
}
