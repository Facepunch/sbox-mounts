namespace Source1.JabroniBrawl;

public sealed class LightGun : InstagibWeapon
{
	static readonly Color DeepOrange = new Color32( 245, 103, 8, 255 );
	static readonly Color LightOrange = new Color32( 237, 151, 27, 255 );

	protected override void DrawTracer( Vector3 start, Vector3 end )
	{
		var direction = (end - start).Normal;
		if ( direction.LengthSquared <= 0 ) return;

		DrawZapTracer( start, end, DeepOrange );
		DrawZapTracer( start, end, LightOrange );
		MountedEffects.Spawn( "zap_fire_muzzleflash", new Transform( start, Rotation.LookAt( direction ) ), Mount.GameId );
		MountedEffects.Spawn( "zap_fire_impact", new Transform( end, Rotation.LookAt( -direction ) ), Mount.GameId );
	}
}
