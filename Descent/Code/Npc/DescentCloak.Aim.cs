using System;

namespace Descent;

// autorun/server/descent_cloaked_target_aim.lua. Independently built mounts
// resolve this single stateless delegate only when firing at a tagged target.
public sealed partial class DescentCloak
{
	public static Func<GameObject, GameObject, Ray, Ray> BulletAim { get; } = Redirect;

	static Ray Redirect( GameObject shooter, GameObject target, Ray shot )
	{
		if ( !Networking.IsHost || !shooter.IsValid() || !target.IsValid() ) return shot;
		var actor = DescentRobot.Actor( target );
		var robot = actor.GetComponent<DescentRobot>();
		bool enemy = robot.IsValid() && robot.Cloaked;
		if ( !enemy && !IsCloaked( actor ) ) return shot;
		var center = enemy ? robot.CloakCenter : DescentRobot.AimCenter( actor );
		var delta = center - shot.Position;
		if ( delta.LengthSquared < 1 || shot.Forward.Dot( delta.Normal ) < 0.85f ) return shot;

		var roster = actor.Scene.GetOrAddComponent<RobotSceneState>();
		int slot = roster.ActorIndex( shooter );
		Vector3? belief = enemy ? robot.GetCloakBelief( slot ) : actor.GetComponent<DescentCloak>().Belief( slot );
		if ( !belief.HasValue ) return shot;
		var offset = belief.Value - center;
		if ( offset.LengthSquared < 1 ) return shot;
		float limit = MathF.Min( enemy ? robot.CloakAimLimit : 48, delta.Length * 0.12f );
		if ( offset.Length > limit ) offset = offset.Normal * limit;
		var direction = delta + offset;
		return direction.LengthSquared < 1 ? shot : new Ray( shot.Position, direction.Normal );
	}
}

public sealed partial class DescentRobot
{
	internal Vector3 CloakCenter => Center;
	internal float CloakAimLimit => Math.Clamp( VisualRadius * 1.15f, 32, 260 );
}
