namespace Diesel;

partial class PaydayCharacter
{
	public int RagdollBodyCount { get; private set; }
	public string RagdollUnsupported { get; private set; }

	void AddAuthoredRagdoll( ModelBuilder builder, XmlNode obj )
	{
		var definition = new RagdollDefinition( obj );
		RagdollUnsupported = definition.Validate();
		if ( RagdollUnsupported is not null ) return;
		Transform Bone( string name ) => Bind[Bones.First( b => b.Name == name ).Id];
		var types = definition.Bodies.SelectMany( b => b.Shapes ).ToDictionary( s => IdString.Hash( s.Name ), s => s.Type );
		var geometry = File.ReadGeometry( types.Keys.ToHashSet(), IdString.Hash( orientation ) )
			.Select( g => (g.Name, Points: g.Positions) )
			.Concat( File.ReadCollisionPrimitives( types, IdString.Hash( orientation ) ).Select( p => (p.Name, p.Points) ) )
			.ToDictionary( p => p.Name, p => p.Points );
		// Validate the complete plan before adding bodies: never leave disconnected partial physics.
		foreach ( var body in definition.Bodies )
		{
			_ = Bone( body.Bone );
			foreach ( var shape in body.Shapes )
			{
				_ = Bone( shape.Name );
				if ( !geometry.TryGetValue( IdString.Hash( shape.Name ), out var points ) || points.Length < 3 )
					throw new InvalidDataException( $"Missing ragdoll collision geometry: {shape.Name}" );
			}
		}
		Transform Frame( RagdollDefinition.Joint joint )
		{
			string[] pivot = joint.Pivot?.Split( ':' );
			if ( pivot is not { Length: 2 } || pivot[0] != "position" ) throw new InvalidDataException( $"Unsupported ragdoll pivot {joint.Pivot}" );
			Vector3 Axis( string expression )
			{
				var parts = expression?.Split( ':' );
				if ( parts is not { Length: 2 } ) throw new InvalidDataException( $"Unsupported joint axis {expression}" );
				return Bone( parts[1] ).Rotation * (parts[0] switch
				{
					"xaxis" => Vector3.Right, "yaxis" => Vector3.Forward, "zaxis" => Vector3.Up,
					_ => throw new InvalidDataException( $"Unsupported joint axis {expression}" )
				});
			}
			// Native hinges and ball twist limits use local Z as their rotation axis.
			return new Transform( Bone( pivot[1] ).Position, Rotation.LookAt( Axis( joint.Plane ), Axis( joint.Axis ) ) );
		}
		var frames = definition.Joints.Select( Frame ).ToArray();
		foreach ( var body in definition.Bodies )
		{
			var bind = Bone( body.Bone );
			var target = builder.AddBody( body.Shapes.Sum( s => s.Mass ), DieselSurfaces.Get( "flesh" ), body.Bone )
				.SetBindPose( bind ).SetDamping( body.LinearDamping, body.AngularDamping );
			foreach ( var shape in body.Shapes )
			{
				var shapeBind = Bone( shape.Name );
				var points = geometry[IdString.Hash( shape.Name )];
				var bounds = BBox.FromPoints( points.Select( p => shapeBind.PointToLocal( p ) ) );
				var pose = bind.ToLocal( shapeBind );
				var half = bounds.Size * .5f;
				if ( shape.Type == "sphere" )
					target.AddSphere( new Sphere( pose.PointToWorld( bounds.Center ), Math.Max( half.x, Math.Max( half.y, half.z ) ) ) );
				else if ( shape.Type == "capsule" )
				{
					int axis = half.x > half.y && half.x > half.z ? 0 : half.y > half.z ? 1 : 2;
					float radius = axis == 0 ? Math.Min( half.y, half.z ) : axis == 1 ? Math.Min( half.x, half.z ) : Math.Min( half.x, half.y );
					float length = Math.Max( 0, (axis == 0 ? half.x : axis == 1 ? half.y : half.z) - radius );
					var offset = (axis == 0 ? Vector3.Forward : axis == 1 ? Vector3.Left : Vector3.Up) * length;
					target.AddCapsule( new Capsule( pose.PointToWorld( bounds.Center - offset ), pose.PointToWorld( bounds.Center + offset ), radius ) );
				}
				else
					target.AddHull( points.Select( p => bind.PointToLocal( p ) ).ToArray().AsSpan() );
			}
		}
		for ( int i = 0; i < definition.Joints.Length; i++ )
		{
			var joint = definition.Joints[i];
			int a = Array.FindIndex( definition.Bodies, b => b.Name == joint.A ), b = Array.FindIndex( definition.Bodies, b => b.Name == joint.B );
			var frameA = Bone( definition.Bodies[a].Bone ).ToLocal( frames[i] );
			var frameB = Bone( definition.Bodies[b].Bone ).ToLocal( frames[i] );
			if ( joint.Type == "limited_hinge" )
				builder.AddHingeJoint( a, b, frameA, frameB ).WithTwistLimit( joint.Min, joint.Max );
			else
				builder.AddBallJoint( a, b, frameA, frameB ).WithTwistLimit( joint.Min, joint.Max )
					.WithSwingLimit( Math.Min( 89, Math.Min( joint.ConeY, joint.ConeZ ) ) );
		}
		RagdollBodyCount = definition.Bodies.Length;
	}
}
