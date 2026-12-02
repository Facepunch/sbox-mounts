namespace Source1.JabroniBrawl;

public sealed class InstagibRailgun : InstagibWeapon
{
	protected override void DrawTracer( Vector3 start, Vector3 end ) => RailgunEffect.Create( start, end );
}
