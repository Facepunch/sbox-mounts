using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class ProbeDroid
{
	sealed class Patrol( HothMission mission, int slot, Vector3 origin )
	{
		internal readonly HothMission Mission = mission;
		internal readonly int Slot = slot, Generation = mission.Battle.Generation;
		internal readonly Vector3 Origin = origin;
		internal int State = 1, Counter = 240, Waypoint;
		internal float Hover = 1, Distance, Dot;
		internal Vector3 Aim;
		internal NpcClock Clock;
	}

	Patrol patrol;
	internal override bool CombatReady => patrol == null || patrol.Mission.IsValid() &&
		patrol.Mission.Engaged && patrol.Mission.Battle?.Generation == patrol.Generation;

	[Sync( SyncFlags.FromHost )] Vector4 PatrolStep { get; set; }
	[Sync( SyncFlags.FromHost )] float Hover { get; set; }
	internal void Resume( HothMission owner, HothWake entry )
	{
		var step = PatrolStep;
		patrol = new Patrol( owner, entry.Slot, entry.Position );
		if ( step.x > 0 )
		{
			patrol.State = (int)step.x;
			patrol.Counter = (int)step.y;
			patrol.Waypoint = (int)step.z;
			phase = (int)step.w;
			patrol.Hover = Hover;
		}
		blasts = SpeederAssets.Current().BlastersFor( Scene );
		RegisterActor( 0 );
		if ( Health <= 0 ) mode = Mode.Dying;
		else if ( bank.Loop != null ) hum = Sound.Play( bank.Loop, WorldPosition );
	}

	internal void BindPatrol( HothMission owner, int slot, Vector3 origin )
	{
		patrol = new Patrol( owner, slot, origin );
	}

	// 43D0CA creates a triangle around the wave position, not the parked PRBT.
	internal static Vector3 WaypointOffset( int index ) => index switch
	{
		0 => new( 0, 240, 0 ), 1 => new( -240, -240, 0 ), 2 => new( 240, -240, 0 ),
		_ => throw new ArgumentOutOfRangeException( nameof(index) )
	};

	void Scan()
	{
		const float range = 350*S;
		var eye = WorldPosition + Facing * (3*S);
		if ( !ImperialTargets.Hostile( Target, this ) || eye.DistanceSquared( HothGun.Center( Target ) ) >= range*range )
		{
			Target = ImperialTargets.Nearest( this, eye, Facing, -1, range*range, false,
				receivers: patrol.Mission.Candidates() );
			Target = patrol.Mission.ProbeTarget( this, eye, Target );
		}
		if ( Target.IsValid() ) AimAt( HothGun.Center( Target ) - eye );
	}

	void AimAt( Vector3 delta )
	{
		patrol.Distance = delta.Length / S;
		patrol.Aim = delta.Normal;
		patrol.Dot = Facing.Dot( patrol.Aim );
	}

	void SetPatrolState( int state )
	{
		patrol.State = state;
		patrol.Counter = state switch { 1 => 240, 2 => (int)((Game.Random.Float() + .5f) * 30), _ => 0 };
		if ( state == 3 ) { Target = null; Scan(); }
		if ( state == 4 ) { sequence = 0; reload = ProbeStats.Delay( 0 ); }
	}

	// 43B8D4 dispatches the decision before 43C330 updates the pose.
	void Decide( float dt )
	{
		var p = patrol;
		if ( p.State <= 2 )
		{
			if ( --p.Counter <= 0 ) SetPatrolState( 3 - p.State );
			else if ( (p.Counter & 15) == 0 && CombatReady )
			{
				Scan();
				if ( Target.IsValid() ) SetPatrolState( 3 );
			}
			return;
		}
		bool poll = (++p.Counter & 15) == 0;
		if ( poll ) Scan();
		if ( p.State == 3 )
		{
			if ( Target.IsValid() && (poll || p.Distance <= 350) ) SetPatrolState( 4 );
			else if ( poll ) SetPatrolState( 2 );
			return;
		}
		if ( !Target.IsValid() || p.Distance > 350 || Math.Abs( WorldPosition.z - Target.WorldPosition.z ) > 50*S )
		{
			SetPatrolState( 3 );
			return;
		}
		if ( (reload -= dt) > 0 ) return;
		sequence = (sequence + 1) % 9;
		reload = ProbeStats.Delay( sequence );
		if ( p.Distance > 300 || p.Dot < .5f || !ImperialTargets.Hostile( Target, this ) ) return;
		var hit = Scene.Trace.Ray( WorldPosition, WorldPosition + p.Aim * (300*S) )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		if ( hit.GameObject.IsValid() && (hit.GameObject.GetComponentInParent<ProbeDroid>().IsValid() ||
			hit.GameObject.GetComponentInParent<HothScout>().IsValid() ||
			hit.GameObject.GetComponentInParent<HothWalker>().IsValid()) ) return;
		// 43BE68 passes the body transform, not the obstruction ray, to 42A070.
		var shot = Rotation.FromYaw( Game.Random.Float( -2, 2 ) ) * Rotation.LookAt( Facing )
			* Rotation.FromPitch( Game.Random.Float( -2, 2 ) );
		blasts.Fire( GameObject, WorldPosition, shot, .5f, Stats.Bolt );
		if ( bank.Shot != null ) Sound.Play( bank.Shot, WorldPosition ).Pitch = .25f;
		Shots++;
	}

	void PatrolHoth( float delta )
	{
		var p = patrol;
		if ( !CombatReady )
		{
			Target = null;
			if ( !p.Mission.IsValid() || !p.Mission.Presenting( p.Generation ) ) return;
		}
		if ( !ImperialTargets.Hostile( Target, this ) ) Target = null;
		const float dt = .02f;
		for ( int steps = p.Clock.Steps( delta ); steps > 0; steps-- )
		{
			Decide( dt );
			WorldPosition += Vector3.Up * (p.Hover * S);
			int sign = phase > 14 ? 1 : -1;
			p.Hover -= sign / 7f;
			DomeYaw += sign * 5;
			if ( --phase == 0 ) { phase = 28; p.Hover = 1; }
			if ( p.State != 1 )
			{
				var goal = p.Mission.WorldTransform.PointToWorld( (p.Origin + WaypointOffset( p.Waypoint )) * S );
				var direction = goal - WorldPosition;
				if ( direction.Length < 5*S )
				{
					p.Waypoint = Game.Random.Int( 0, 2 );
					SetPatrolState( 1 );
				}
				else WorldPosition += direction.Normal * (20*S*dt);
			}
			if ( !Target.IsValid() ) continue;
			var point = HothGun.Center( Target );
			if ( Target is Snowspeeder ship ) point += ship.WorldRotation.Forward * (p.Distance * .19f * S);
			if ( Target is HothWing wing ) point += wing.WorldRotation.Forward * (p.Distance * .19f * S);
			AimAt( point - WorldPosition );
			if ( p.Distance > 350 ) { Target = null; continue; }
			float cross = Vector3.Cross( Facing, p.Aim ).z;
			var right = new Vector3( Facing.y, -Facing.x, 0 );
			var next = (Facing - right * (cross * 3 * dt)).Normal;
			WorldRotation = Rotation.FromYaw( next.EulerAngles.yaw - 90 );
		}
		if ( Networking.IsActive )
		{
			PatrolStep = new Vector4( p.State, p.Counter, p.Waypoint, phase );
			Hover = p.Hover;
		}
	}
}
