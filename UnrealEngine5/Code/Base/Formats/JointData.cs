namespace UnrealEngine5;

/// <summary>Constraint frames are local to the child (1) and parent (2) physics bodies.</summary>
internal sealed class JointData
{
	public string Parent, Child;
	readonly Transform parent, child;
	bool collision = true;
	readonly float[] degrees = [45, 45, 45];
	readonly byte[] motion = new byte[3];

	public JointData( PackageData data, int index )
	{
		var r = data.Open( index );
		Vector3 pos1 = default, pos2 = default, x1 = Vector3.Forward, x2 = Vector3.Forward;
		Vector3 y1 = Vector3.Right, y2 = Vector3.Right;
		foreach ( int property in r.Properties() )
		{
			if ( property != 0 ) break;
			foreach ( int field in r.Properties() )
			{
				switch ( field )
				{
					case 0: r.Take( 8 ); break;
					case 1: Child = data.Name( r ); break;
					case 2: Parent = data.Name( r ); break;
					case 3: pos1 = r.Position3(); break;
					case 4: x1 = r.Direction(); break;
					case 5: y1 = r.Direction(); break;
					case 6: pos2 = r.Position3(); break;
					case 7: x2 = r.Direction(); break;
					case 8: y2 = r.Direction(); break;
					case 11: ReadLimits( r ); break;
					default: throw new NotSupportedException( $"Constraint property {field}." );
				}
			}
		}

		parent = new Transform( pos2, Rotation.LookAt( x2, y2.Cross( x2 ) ) );
		child = new Transform( pos1, Rotation.LookAt( x1, y1.Cross( x1 ) ) );
	}

	void ReadLimits( UnrealReader r )
	{
		foreach ( int field in r.Properties() )
		{
			switch ( field )
			{
				case 10:
					foreach ( int axis in r.Properties() ) r.Take( axis is >= 1 and <= 3 ? 1 : 4 );
					break;
				case 11:
					foreach ( int axis in r.Properties() )
					{
						if ( axis < 2 ) degrees[axis] = r.Float();
						else if ( axis < 4 ) motion[axis - 2] = r.Byte();
						else r.Float();
					}
					break;
				case 12:
					foreach ( int axis in r.Properties() )
					{
						if ( axis == 0 ) degrees[2] = r.Float();
						else motion[2] = r.Byte();
					}
					break;
				case 13: collision = r.Byte() == 0; break;
				default: return; // Drive settings follow the passive limits
			}
		}
	}

	float Limit( int axis ) => motion[axis] switch { 1 => degrees[axis], 2 => 0, _ => 180 };

	public PhysicsJointBuilder Add( ModelBuilder builder, int a, int b, MeshData.Bone parentBone, MeshData.Bone childBone, bool excluded )
	{
		// Shared physics assets may have been authored on a different reference pose.
		// Anchor both frames at the child's pivot on this mesh, retaining the authored axes.
		var pivot = childBone.Pose.PointToWorld( child.Position );
		var first = new Transform( parentBone.Bind.PointToLocal( pivot ), parent.Rotation );
		var second = new Transform( child.Position * childBone.Pose.Scale, child.Rotation );
		bool collide = collision && !excluded;
		float swing1 = Limit( 0 ), swing2 = Limit( 1 ), twist = Limit( 2 );
		int axes = (swing1 > 0 ? 1 : 0) + (swing2 > 0 ? 1 : 0) + (twist > 0 ? 1 : 0);
		if ( axes == 0 )
		{
			return builder.AddFixedJoint( a, b, first, second, collide );
		}

		// UE swing 1, swing 2 and twist rotate about Z, Y and X respectively.
		// Box3D uses local Z for both the hinge axis and the ball's twist axis.
		var axis = axes != 1 || twist > 0 ? Rotation.FromPitch( 90 )
			: swing2 > 0 ? Rotation.FromRoll( 90 ) : Rotation.Identity;
		first.Rotation *= axis;
		second.Rotation *= axis;
		if ( axes == 1 )
		{
			var hinge = builder.AddHingeJoint( a, b, first, second, collide );
			float limit = swing1 + swing2 + twist;
			if ( limit < 180 ) hinge.WithTwistLimit( -limit, limit );
			return hinge;
		}

		var ball = builder.AddBallJoint( a, b, first, second, collide );
		// Match the engine's conversion of two angular limits to one circular cone.
		float swing = (swing1 + swing2) * 0.5f;
		if ( swing < 180 ) ball.WithSwingLimit( swing );
		if ( twist < 180 ) ball.WithTwistLimit( -twist, twist );
		return ball;
	}
}
