namespace GoldSrc.HalfLife;

[Hide]
public abstract class CrowbarWeapon : StudioWeapon
{
	static readonly BBox HeadHull = new( new Vector3( -16, -16, -18 ), new Vector3( 16, 16, 18 ) );

	public override Ray AimRay => Holder switch
	{
		PlayerController player => player.EyeTransform.ForwardRay,
		{ } holder => holder.CalculateAimRay( this ),
		null => UnheldAimRay
	};

	protected SceneTraceResult TraceSwing( Ray aim ) => TraceMelee( aim, Ballistics.Range );

	protected SceneTraceResult TraceMelee( Ray aim, float range ) => TraceMelee( aim, range, out _ );

	protected SceneTraceResult TraceMelee( Ray aim, float range, out bool usedHull ) =>
		TraceMelee( aim, BulletTrace( aim, range, 0 ), out usedHull );

	internal static SceneTraceResult TraceMelee( Ray aim, SceneTrace trace, out bool usedHull )
	{
		var line = trace.Run();
		usedHull = !line.Hit;
		if ( line.Hit ) return line;
		var hull = trace.Size( HeadHull ).Run();
		if ( !hull.Hit || hull.GameObject?.GetComponentInParent<IDamageable>() is not null ) return hull;

		// FindHullIntersection resolves a hull hit to a point on the actual surface.
		var end = aim.Position + (hull.EndPosition - aim.Position) * 2;
		line = trace.FromTo( aim.Position, end ).Run();
		if ( line.Hit ) return line;
		var nearest = float.MaxValue;
		foreach ( var corner in HeadHull.Corners )
		{
			line = trace.FromTo( aim.Position, end + corner ).Run();
			if ( !line.Hit || line.Distance >= nearest ) continue;
			nearest = line.Distance;
			hull = line;
		}
		return hull;
	}

	protected static float PlayMeleeSurfaceImpact( GameMount mount, char material, Vector3 position, GameMount fallback = null )
	{
		if ( Networking.MaxPlayers > 1 || mount is null ) return 1;
		if ( material == 'F' ) return 0;
		if ( (mount.GetSurfaceSound( material, "bullet" ) ?? fallback?.GetSurfaceSound( material, "bullet" )) is { } impact )
			Sound.Play( impact, position );
		if ( material == 'P' && Game.Random.Int( 0, 1 ) == 1 )
		{
			StudioSparks.Emit( position, 6 );
			var sample = $"buttons/spark{Game.Random.Int( 5, 6 )}.wav";
			NpcAudio.Play( mount.NpcAudio.Find( sample ) ?? fallback?.NpcAudio.Find( sample ), position, Game.Random.Float( 0.7f, 1 ) );
		}
		return material switch
		{
			'M' or 'V' => 0.3f,
			'D' => 0.1f,
			'G' => 0.5f,
			'T' or 'W' or 'P' or 'Y' or 'U' => 0.2f,
			'S' => 0,
			_ => 0.6f
		};
	}
}
