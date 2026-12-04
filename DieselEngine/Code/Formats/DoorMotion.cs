namespace Diesel;

/// <summary>A rigid authored motion representable by the native rotating/sliding door motor.</summary>
sealed record DoorMotion( bool Sliding, Transform Frame, Transform Rest, Vector3 Offset, float Angle )
{
	public float Distance => Sliding ? Offset.Length : Angle;

	public static DoorMotion Find( Transform closed, Transform opened, Vector3 pivot )
	{
		if ( closed.Scale.Distance( Vector3.One ) > .001f || opened.Scale.Distance( Vector3.One ) > .001f ) return null;
		var delta = opened.Rotation * closed.Rotation.Inverse;
		float angle = delta.Angle();
		var offset = opened.Position - closed.Position;
		if ( angle < .01f )
			return offset.Length > .01f ? new( true, Transform.Zero, closed, offset, 0 ) : null;

		// Native hinges require a fixed pivot; screw motion uses the custom pose path.
		var hinge = closed.PointToWorld( pivot );
		if ( hinge.Distance( opened.PointToWorld( pivot ) ) > .01f ) return null;
		var axis = new Vector3( delta.x, delta.y, delta.z );
		if ( delta.w < 0 ) axis = -axis;
		axis = axis.Normal;
		if ( axis.LengthSquared < .5f || angle > 180.001f ) return null;
		var forward = Vector3.Cross( MathF.Abs( axis.z ) < .9f ? Vector3.Up : Vector3.Left, axis ).Normal;
		var frame = new Transform( hinge, Rotation.LookAt( forward, axis ) );
		var motion = new DoorMotion( false, frame, frame.ToLocal( closed ), Vector3.Zero, angle );
		// Verify the native motor's end pose rather than assuming quaternion conventions.
		var end = motion.Pose( 1 );
		return end.Position.Distance( opened.Position ) < .02f && end.Rotation.Distance( opened.Rotation ) < .02f ? motion : null;
	}

	public Transform Pose( float amount ) => Frame.ToWorld( Sliding
		? new Transform( Offset * amount )
		: new Transform( Vector3.Zero, Rotation.FromYaw( Angle * amount ) ) ).ToWorld( Rest );
}
