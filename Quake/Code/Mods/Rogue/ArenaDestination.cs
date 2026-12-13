namespace Quake.Mods.Rogue;

internal static class ArenaDestination
{
	internal static readonly BBox Hull = new( new Vector3( -16, -16, 0 ), new Vector3( 16, 16, 56 ) );

	internal static Transform? Find( Monster actor, Transform[] markers, GameObject target )
	{
		var origin = target.IsValid() ? target.WorldPosition : Vector3.Zero;
		var forward = target.IsValid() ? target.GetComponent<PlayerController>()?.EyeAngles.ToRotation().Forward ?? target.WorldRotation.Forward : Vector3.Forward;
		Transform? preferred = null, furthest = null;
		float maxDistance = 0;
		foreach ( var marker in markers )
		{
			var trace = actor.Scene.Trace.Box( Hull, marker.Position, marker.Position ).WithoutTags( "trigger" ).Run();
			if ( trace.Hit || trace.StartedSolid ) continue;
			var delta = marker.Position - origin;
			float distance = delta.Length;
			if ( distance > 150 && delta.Normal.Dot( forward ) > 0.6f ) preferred = marker;
			if ( distance > maxDistance ) { furthest = marker; maxDistance = distance; }
		}
		return preferred ?? furthest;
	}
}
