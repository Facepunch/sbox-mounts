using Sandbox.Npcs.Layers;

namespace GoldSrc.ConditionZeroDeletedScenes;

[Hide]
public sealed class GunshipFlightLayer : FlyingLayer
{
	static readonly BBox FlightHull = new( new Vector3( -64, -64, -128 ), new Vector3( 64, 64, 0 ) );

	Angles _turnRate;
	float _lift;

	internal Angles TurnRate => _turnRate;
	internal float Lift => _lift;
	public override bool IsMoving => Npc is CampaignGunship { UseMapFlight: true }
		? Velocity.WithZ( 0 ).Length > 20 : base.IsMoving;

	internal void Restore( Vector3 velocity, Angles turnRate, float lift )
	{
		Velocity = velocity;
		_turnRate = turnRate;
		_lift = lift;
	}

	internal void Steer( Vector3 target, Vector3 heading, float speed )
	{
		MoveTarget = target;
		var motion = new GunshipSteering( Velocity, _turnRate, _lift ).Step( WorldPosition, Attitude, target, heading, speed );
		Restore( motion.Velocity, motion.TurnRate, motion.Lift );
	}

	Angles Attitude
	{
		get
		{
			var angles = WorldRotation.Angles();
			return new Angles( -angles.pitch, angles.yaw, angles.roll );
		}
	}

	protected override void OnUpdate()
	{
		if ( Npc is not CampaignGunship { UseMapFlight: true } gunship || Npc.PhysicsCarrier.IsValid() ||
			GetComponent<Rigidbody>() is { MotionEnabled: true } )
		{
			base.OnUpdate();
			return;
		}
		if ( !Networking.IsHost || gunship.WaitingForTrigger || !Npc.Animation.IsValid() ) return;

		var from = WorldPosition;
		var step = Velocity * Time.Delta;
		if ( !step.IsNearlyZero() )
		{
			var trace = Scene.Trace.Box( FlightHull, from, from + step ).IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "npc", "player", "playercontroller", "trigger", "ragdoll", "debris" ).Run();
			if ( !trace.StartedSolid ) WorldPosition = trace.EndPosition;
			if ( trace.Hit && !trace.Normal.IsNearlyZero() )
				Velocity += trace.Normal * (Velocity.Length + 200);
		}
		WorldRotation = GunshipSteering.Basis( Attitude + _turnRate * Time.Delta );
		Npc.Animation.SetMove( Time.Delta > 0 ? (WorldPosition - from) / Time.Delta : default );
		Npc.Animation.IsGrounded = false;
	}
}
