namespace Quake;

internal sealed partial class DamageRules
{
	internal static bool CanDamage( Component source, Vector3 origin, GameObject target, bool copper )
	{
		bool Clear( Vector3 end ) => origin.DistanceSquared( end ) < 0.01f ||
			!source.Scene.Trace.Ray( origin, end ).IgnoreGameObjectHierarchy( source.GameObject )
				.IgnoreGameObjectHierarchy( target ).WithoutTags( "trigger", "player", "npc", "projectile" ).Run().Hit;

		if ( target.Tags.Has( "world" ) )
		{
			var center = target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
			var hit = source.Scene.Trace.Ray( origin, center ).IgnoreGameObjectHierarchy( source.GameObject )
				.WithoutTags( "trigger", "player", "npc", "projectile" ).Run();
			return !hit.Hit || hit.GameObject == target;
		}
		// Mounted actors stand at their feet; the original Quake origin is 24 units higher.
		var position = target.WorldPosition;
		bool player = target.GetComponent<PlayerController>().IsValid();
		if ( player || target.GetComponent<Monster>().IsValid() ) position += Vector3.Up * 24;
		if ( Clear( position ) ) return true;

		Vector3 corner = new( 15, 15, 0 );
		var bottom = position;
		if ( copper )
		{
			var bounds = player
				? new BBox( position + new Vector3( -16, -16, -24 ), position + new Vector3( 16, 16, 32 ) )
				: target.GetComponent<Collider>()?.GetWorldBounds() ?? new BBox( position, position );
			if ( Clear( position.WithZ( bounds.Maxs.z ) ) ) return true;
			corner = (bounds.Size * 0.5f - Vector3.One).WithZ( 0 );
			bottom = position.WithZ( bounds.Mins.z );
		}
		var opposite = new Vector3( -corner.x, corner.y, 0 );
		return Clear( position + corner ) || Clear( position - corner )
			|| Clear( position + opposite ) || Clear( position - opposite ) || (copper && Clear( bottom ));
	}
}
