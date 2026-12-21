namespace Quake;

internal static class CutsceneMovement
{
	private static readonly BBox RangerHull = new( new Vector3( -16, -16, -24 ), new Vector3( 16, 16, 32 ) );

	internal static Vector3 SpawnPosition( Scene scene, Vector3 origin )
	{
		var trace = scene.Trace.Box( RangerHull, origin, origin ).WithTag( "world" ).WithoutTags( "trigger" );
		if ( !trace.Run().StartedSolid ) return origin;
		var floor = trace.FromTo( origin + Vector3.Up * 24, origin ).Run();
		return floor.Hit && !floor.StartedSolid && floor.Normal.z > 0.69f ? floor.EndPosition + Vector3.Up * 0.1f : origin;
	}

	internal static bool WalkTo( Component actor, Vector3 goal, float distance, ref float fallSpeed )
	{
		var delta = (goal - actor.WorldPosition).WithZ( 0 );
		var trace = actor.Scene.Trace.Box( RangerHull, actor.WorldPosition, actor.WorldPosition ).WithTag( "world" ).WithoutTags( "trigger" );
		var move = new CharacterControllerHelper( trace, actor.WorldPosition, delta.ClampLength( distance ) * 10 ) { MaxStandableAngle = 46 };
		move.TryMoveWithStep( 0.1f, 18 );
		fallSpeed += 80;
		var ground = move.TraceFromTo( move.Position + Vector3.Up * 0.1f, move.Position + Vector3.Down * System.MathF.Max( 18, fallSpeed * 0.1f ) );
		if ( ground.Hit && ground.Normal.z > 0.69f )
		{
			move.Position = ground.EndPosition + Vector3.Up * 0.05f;
			fallSpeed = 0;
		}
		else move.TraceMove( Vector3.Down * fallSpeed * 0.1f );
		actor.WorldPosition = move.Position;
		if ( !delta.IsNearlyZero() ) actor.WorldRotation = Rotation.FromYaw( Rotation.LookAt( delta ).Yaw() );
		return (goal - move.Position).WithZ( 0 ).Length < 1 && System.MathF.Abs( goal.z - move.Position.z ) <= 18;
	}
}
