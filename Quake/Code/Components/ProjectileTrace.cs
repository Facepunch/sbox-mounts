namespace Quake;

internal static class ProjectileTrace
{
	// A ray ending exactly on a face can miss it again when the next tick starts there.
	internal static SceneTraceResult Move( Component projectile, Vector3 direction, float distance, GameObject ignore, bool ignoreProjectiles = false )
	{
		var start = projectile.WorldPosition;
		var end = start + direction * distance;
		var trace = projectile.Scene.Trace.Ray( start, end + direction * 0.03125f ).WithoutTags( "trigger" ).UseHitboxes();
		if ( ignoreProjectiles ) trace = trace.WithoutTags( "projectile" );
		if ( ignore.IsValid() ) trace = trace.IgnoreGameObjectHierarchy( ignore );
		var hit = trace.Run();
		projectile.WorldPosition = hit.Hit || hit.StartedSolid ? hit.EndPosition : end;
		return hit;
	}
}
