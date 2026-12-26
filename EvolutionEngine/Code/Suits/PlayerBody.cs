namespace EvolutionEngine;

/// <summary>
/// Copies what the game needs from the model of a player: bodies to fall over with, boxes to be hit in, and places to hold things.
/// </summary>
internal static class PlayerBody
{
	/// <param name="source">Has all bones of the model that is built.</param>
	public static void Copy( Model source, ModelBuilder builder )
	{
		foreach ( var attachment in source.Attachments.All )
			builder.AddAttachment( attachment.Name, attachment.LocalTransform.Position, attachment.LocalTransform.Rotation, attachment.Bone?.Name );
		CopyHitboxes( source, builder );
		if ( source.Physics is { } physics ) CopyPhysics( physics, builder );
	}

	static void CopyHitboxes( Model source, ModelBuilder builder )
	{
		var set = builder.AddHitboxSet( "default" );
		foreach ( var hitbox in source.HitboxSet.All )
		{
			if ( hitbox.Bone is not { } bone ) continue;
			var added = hitbox.Shape switch
			{
				Capsule capsule => set.AddCapsule( hitbox.Name, bone.Name, capsule ),
				Sphere sphere => set.AddSphere( hitbox.Name, bone.Name, sphere ),
				BBox box => set.AddBox( hitbox.Name, bone.Name, box ),
				_ => null
			};
			if ( added is null ) continue;
			added.WithSurface( hitbox.SurfaceName );
			foreach ( var tag in hitbox.Tags.TryGetAll() ) added.AddTag( tag );
		}
	}

	static void CopyPhysics( PhysicsGroupDescription physics, ModelBuilder builder )
	{
		foreach ( var part in physics.Parts )
		{
			var body = builder.AddBody( part.Mass, part.Parts.FirstOrDefault()?.Surface, part.BoneName ).SetBindPose( part.Transform ).SetDamping( part.LinearDamping, part.AngularDamping );
			foreach ( var sphere in part.Spheres ) body.AddSphere( sphere.Sphere );
			foreach ( var capsule in part.Capsules ) body.AddCapsule( capsule.Capsule );
			foreach ( var hull in part.Hulls ) body.AddHull( hull.GetPoints().ToArray() );
		}
		foreach ( var joint in physics.Joints )
		{
			// Those of a body have a motor that does not turn, which slows them down.
			if ( joint.Type == PhysicsGroupDescription.JointType.Hinge )
			{
				var hinge = builder.AddHingeJoint( joint.Body1, joint.Body2, joint.Frame1, joint.Frame2, joint.EnableCollision );
				if ( joint.EnableTwistLimit ) hinge.WithTwistLimit( joint.TwistMin, joint.TwistMax );
				if ( joint.EnableAngularMotor ) hinge.WithTargetVelocity( joint.AngularTargetVelocity ).WithMaxTorque( joint.MaxTorque );
			}
			else if ( joint.Type == PhysicsGroupDescription.JointType.Ball )
			{
				var ball = builder.AddBallJoint( joint.Body1, joint.Body2, joint.Frame1, joint.Frame2, joint.EnableCollision );
				if ( joint.EnableSwingLimit ) ball.WithSwingLimit( joint.SwingMax );
				if ( joint.EnableTwistLimit ) ball.WithTwistLimit( joint.TwistMin, joint.TwistMax );
				if ( joint.EnableAngularMotor ) ball.WithTargetVelocity( joint.AngularTargetVelocity ).WithMaxTorque( joint.MaxTorque );
			}
		}
	}
}
