using Sandbox;

namespace SourceEngine2.Base;

sealed partial class MapObjects
{
	void ConnectJoint( GameObject world, MapLoader.ObjectEntry entity )
	{
		var first = entity.GetString( "attach1" );
		var second = entity.GetString( "attach2" );
		if ( string.IsNullOrEmpty( first ) ) (first, second) = (second, first);
		if ( string.IsNullOrEmpty( first ) || !named.TryGetValue( first, out var anchor ) ) return;
		GameObject target = null;
		if ( !string.IsNullOrEmpty( second ) && !named.TryGetValue( second, out target ) ) return;
		if ( anchor == target || !networked.Contains( anchor ) ) return;

		if ( entity.TypeName == "phys_keepupright" )
		{
			anchor.AddComponent<UprightJoint>();
			return;
		}

		// Joint resolves the rigidbody from the parent. Both frames start at the same map-space pivot.
		var frame = entity.Transform;
		if ( entity.TypeName == "phys_hinge" )
		{
			var axis = entity.GetValue( "hingeaxis", entity.Position ) - entity.Position;
			if ( axis.LengthSquared < 0.0001f ) return;
			frame.Rotation = Rotation.FromToRotation( Vector3.Up, axis.Normal );
		}

		var pivot = world.WorldTransform.ToWorld( frame );
		var go = new GameObject( anchor, true, entity.TypeName ) { WorldTransform = pivot };
		Joint joint;
		if ( entity.TypeName == "phys_hinge" )
		{
			var hinge = go.AddComponent<HingeJoint>();
			hinge.MinAngle = entity.GetValue<float>( "min_rotation" );
			hinge.MaxAngle = entity.GetValue<float>( "max_rotation" );
			hinge.LimitEnabled = hinge.MaxAngle > hinge.MinAngle;
			hinge.Friction = entity.GetValue<float>( "hingefriction" );
			joint = hinge;
		}
		else
		{
			var socket = go.AddComponent<BallJoint>();
			socket.TwistLimitEnabled = entity.GetValue<bool>( "enable_twist_limit" );
			socket.TwistLimit = new Vector2( entity.GetValue<float>( "min_twist_angle" ), entity.GetValue<float>( "max_twist_angle" ) );
			socket.SwingLimitEnabled = entity.GetValue<bool>( "enable_swing_limit" );
			socket.SwingLimit = new Vector2( entity.GetValue<float>( "swing_limit" ) );
			socket.Friction = entity.GetValue<float>( "friction" );
			joint = socket;
		}

		if ( target is not null ) joint.Body = new GameObject( target, true, "Joint target" ) { WorldTransform = pivot };
		// Player movement blockers often enclose the moving prop. Keep its world contacts intact.
		if ( playerClip is not null ) anchor.AddComponent<PhysicsFilter>().Body = playerClip;
		joint.EnableCollision = (entity.GetValue<int>( "spawnflags" ) & 1) == 0;
		joint.BreakForce = entity.GetValue<float>( "forcelimit" );
		joint.BreakTorque = entity.GetValue<float>( "torquelimit" );
	}
}
