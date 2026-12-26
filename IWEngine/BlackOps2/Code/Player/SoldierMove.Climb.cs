namespace BlackOps2;

// Getting on top of vehicles, which is too high to jump
public sealed partial class SoldierMove
{
	const float ClimbReach = 40, LeastClimb = 20, MostClimb = 98, ClimbSpeed = 130, LeastClimbTime = 0.25f;

	/// <summary>Where someone climbs, seen from what they climb on.</summary>
	(GameObject On, Vector3 From, Vector3 To, float Time)? _climb;
	TimeSince _sinceClimb;

	bool TryClimb( Rotation facing, Vector3 input )
	{
		if ( Stance != Stance.Standing || input.x < 0.3f || !Input.Pressed( "jump" ) && !(Input.Down( "jump" ) && !Controller.IsOnGround) ) return false;
		var feet = Controller.WorldPosition;
		var over = feet + facing.Forward * ClimbReach;
		var hit = Scene.Trace.Ray( over + Vector3.Up * (MostClimb + 4), over + Vector3.Up * LeastClimb ).WithTag( Ride.Tag ).Run();
		if ( !hit.Hit || hit.StartedSolid || hit.Normal.z < 0.7f || hit.GameObject?.GetComponentInParent<Ride>() is not { } ride ) return false;
		var top = hit.HitPosition + Vector3.Up * 2;
		float side = Controller.BodyRadius * 0.45f;
		var room = Scene.Trace.Box( new BBox( new Vector3( -side, -side, 2 ), new Vector3( side, side, CrouchHeight ) ), top, top ).IgnoreGameObjectHierarchy( Controller.GameObject ).WithCollisionRules( Controller.Tags ).Run();
		if ( room.Hit || room.StartedSolid ) return false;
		var place = ride.WorldTransform;
		_climb = (ride.GameObject, place.PointToLocal( feet ), place.PointToLocal( top ), MathF.Max( LeastClimbTime, (top.z - feet.z) / ClimbSpeed ));
		_sinceClimb = 0;
		return true;
	}

	/// <summary>Crouch before something hits this player's head.</summary>
	internal void Duck()
	{
		if ( Stance == Stance.Standing ) Change( Stance.Crouched );
	}

	/// <summary>Go up first, and over the edge at the end.</summary>
	bool Climb()
	{
		if ( _climb is not { } climb ) return false;
		if ( !climb.On.IsValid() || ZombiesMode.IsDown( Controller ) )
		{
			_climb = null;
			return false;
		}
		float share = Math.Clamp( _sinceClimb / climb.Time, 0, 1 );
		var at = Vector3.Lerp( climb.From, climb.To, MathF.Max( 0, share * 2 - 1 ) );
		at.z = MathX.Lerp( climb.From.z, climb.To.z, MathF.Min( 1, share * 1.6f ) );
		Controller.WorldPosition = climb.On.WorldTransform.PointToWorld( at );
		Controller.Body.Velocity = Vector3.Zero;
		if ( share >= 1 ) _climb = null;
		return true;
	}
}
