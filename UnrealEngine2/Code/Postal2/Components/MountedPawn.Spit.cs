using Sandbox;
using Sandbox.Npcs.Schedules;
using Sandbox.Npcs.Tasks;
using System;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	public record struct SpitAttack( GameObject Projectile, GameObject Head, float Range, float Chance, Vector2 Speed, float? Damage, bool LeadsTarget );
	[Property] public SpitAttack Spit { get; set; }

	sealed class ZombieSpitSchedule : BaseSchedule
	{
		internal Vector3 Focus { get; private set; }
		public override int Priority => SchedulePriorities.Combat;
		public override bool Interruptible => false;
		protected override void OnStart()
		{
			var zombie = (MountedPawn)Npc;
			zombie.Movement.Stop();
			Focus = zombie.opponent.WorldPosition;
			zombie.Animation.SetLookTarget( Focus );
			zombie.PlayGesture( "z_spit" );
			AddTask( new WaitTask( zombie.Strikes["z_spit"] + GestureFade ) );
		}
		protected override void OnEnd() => Npc.Animation.ClearLookTarget();
	}

	void SpitBall( Vector3 focus )
	{
		var forward = (focus - WorldPosition).WithZ( 0 ).Normal;
		var origin = (Spit.Head.IsValid() ? Spit.Head.WorldPosition : EyePosition) + forward * (15 * Units.InchesPerUnit);
		var shot = Spit.Projectile.Clone( origin, WorldRotation );
		var ball = shot.GetComponent<Weapons.VomitProjectile>();
		var speed = Game.Random.Float( Spit.Speed.x, Spit.Speed.y );
		var gravity = -ball.Gravity.z;
		var distance = opponent.IsValid() ? opponent.WorldPosition.Distance( WorldPosition ) : Game.Random.Float( 400, 800 ) * Units.InchesPerUnit;
		var velocity = (forward * speed).WithZ( 0.5f * gravity * distance / speed );
		if ( Spit.Damage.HasValue && opponent.IsValid() && HasLineOfSight( opponent ) )
		{
			var aim = (opponent.GetComponent<MountedPawn>()?.CollisionCenter ?? CalculateAimPoint( opponent )) - CollisionCenter;
			velocity = LowArc( aim, speed, gravity, out bool reachable );
			if ( reachable && Spit.LeadsTarget )
				velocity = LowArc( aim + GetVelocity( opponent ) * (aim.Length / MathF.Max( 1, velocity.WithZ( 0 ).Length )), speed, gravity, out _ );
		}
		ball.Launch( GameObject, velocity, Spit.Damage );
		shot.NetworkSpawn();
		Vocalize( SpitSounds );
	}

	static Vector3 LowArc( Vector3 offset, float speed, float gravity, out bool reachable )
	{
		var flat = offset.WithZ( 0 );
		float distance = flat.Length, speedSquared = speed * speed;
		float discriminant = speedSquared * speedSquared - gravity * (gravity * distance * distance + 2 * offset.z * speedSquared);
		reachable = discriminant >= 0;
		if ( distance < 0.001f ) return Vector3.Up * (offset.z >= 0 ? speed : -speed);
		// Retail uses a 45-degree lob when the target lies beyond the ballistic range.
		float slope = reachable ? (speedSquared - MathF.Sqrt( discriminant )) / (gravity * distance) : 1;
		return (flat.Normal + Vector3.Up * slope).Normal * speed;
	}
}
