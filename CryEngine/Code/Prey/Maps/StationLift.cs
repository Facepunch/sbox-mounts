using Sandbox;

namespace Prey.Maps;

/// <summary>
/// One of the choices on the panel of a lift. There's a cabin at every stop, each just like the others, and whoever rides
/// it comes to be in the same spot of the one where they're going.
/// </summary>
[Title( "Talos I Lift" ), Category( "Prey" ), Icon( "elevator" ), Hide]
public sealed class StationLift : Component, Component.IPressable
{
	internal StationLevel.Lift Lift;
	internal StationWorld World;

	/// <summary>Around the panel, all of its choices together.</summary>
	internal BBox Panel;

	bool IPressable.CanPress( IPressable.Event e ) => World.IsValid();

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !World.IsValid() || !e.Source.IsValid() )
			return false;
		var who = e.Source.GameObject.Root;
		var at = who.WorldPosition + Lift.Carry + Vector3.Up;
		World.MakeSolid( at, 900, double.MaxValue );
		World.Bring( who, Aboard( who, at ), null );
		return true;
	}

	/// <summary>
	/// Whoever reaches over the rail of an open one would come out beside it, with nothing under them. They get to be by the
	/// panel then, as near as can be to where they'd have been.
	/// </summary>
	Vector3 Aboard( GameObject who, Vector3 at )
	{
		if ( Floor( who, at, 60 ) is not null )
			return at;
		var panel = WorldTransform.PointToWorld( Panel.Center ) + Lift.Carry;
		Vector3? best = null;
		foreach ( float away in new[] { 36f, 52f, 70f } )
		{
			for ( int i = 0; i < 12; i++ )
			{
				var spot = (panel + Rotation.FromYaw( i * 30 ).Forward * away).WithZ( at.z + 40 );
				if ( Floor( who, spot, 90 ) is { } on && (best is not { } other || on.Distance( at ) < other.Distance( at )) )
					best = on;
			}
		}
		return best ?? at;
	}

	/// <summary>Where somebody would stand who's there, if there's room and it isn't far down. On top of a rail isn't anywhere to stand.</summary>
	Vector3? Floor( GameObject who, Vector3 at, float down )
	{
		var body = new BBox( new Vector3( -15, -15, 0 ), new Vector3( 15, 15, 68 ) );
		var fits = Scene.Trace.Box( body, at + Vector3.Up * 6, at + Vector3.Down * down ).IgnoreGameObjectHierarchy( who ).IgnoreDynamic().Run();
		if ( !fits.Hit || fits.StartedSolid )
			return null;
		foreach ( var side in new[] { Vector3.Zero, new Vector3( 11, 11 ), new Vector3( 11, -11 ), new Vector3( -11, 11 ), new Vector3( -11, -11 ) } )
		{
			var on = fits.EndPosition + side;
			if ( !Scene.Trace.Ray( on + Vector3.Up * 4, on + Vector3.Down * 12 ).IgnoreGameObjectHierarchy( who ).IgnoreDynamic().Run().Hit )
				return null;
		}
		return fits.EndPosition + Vector3.Up;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e ) => new IPressable.Tooltip( Lift.Title, "elevator", "Lift" );

	protected override void OnEnabled()
	{
		float each = Panel.Size.z / Lift.Of;
		var box = AddComponent<BoxCollider>();
		box.Scale = new Vector3( Panel.Size.x + 3, Panel.Size.y + 2, each - 0.25f );
		box.Center = Panel.Center.WithZ( Panel.Maxs.z - each * (Lift.Which + 0.5f) );
		box.Static = true;
	}
}
