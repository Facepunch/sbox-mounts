namespace Source1.JabroniBrawl;

public sealed class GoldenGun : InstagibWeapon
{
	static readonly Color TracerTint = new Color32( 253, 187, 8, 255 );

	protected override void DrawTracer( Vector3 start, Vector3 end ) => DrawZapTracer( start, end, TracerTint );
}
