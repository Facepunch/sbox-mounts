using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class Swoop
{
	internal RaceMission Race;
	[Sync( SyncFlags.FromHost )] public int RaceState { get; private set; }
	internal bool Occupied => pilot.IsValid() && seat.IsValid() && seat.GetOccupant() == pilot;
	PilotInput sample;
	double remaining;
	Transform retry;
	int lastRank = -1;

	internal void LeaveRace()
	{
		Race = null;
		Stop();
		RaceState = 0;
		lastRank = -1;
		if ( visual.IsValid() ) visual.Enabled = true;
	}

	internal int CourseRank()
	{
		var local = Race.WorldTransform.PointToLocal( WorldPosition ) / S;
		return RaceWorld.Rank( Race.World.Region( local, Race.Region ) );
	}

	internal void BeginRaceFrame( PilotClock phase )
	{
		var old = pilot;
		ReadDriver( out sample );
		if ( old != pilot || !pilot.IsValid() ) clock = phase;
		remaining = Math.Clamp( Time.Delta, 0, .25f ) * 60.0;
		// Keep partial mouse deltas on frames with no complete PC tick.
		if ( clock.Fraction + remaining < 1 - 1e-7 )
			clock.Next( ref remaining, ref sample, out _ );
	}

	internal void RaceTick()
	{
		if ( !clock.Next( ref remaining, ref sample, out var input ) ) return;
		SavePose();
		RaceMove( input );
		if ( remaining > 0 && remaining < 1 - 1e-7 )
			clock.Next( ref remaining, ref sample, out _ );
	}

	float elapsed, obstruction, slope, recoil, airborne, recovery;

	internal static bool Hazard( int region, Vector3 p ) => region switch
	{
		63 => p.z < 7.5f && (p.WithZ( 0 ) - new Vector3( 1301.57f,-209.2f,0 )).Length < 10.5f,
		65 => p.z < 7.5f && (p.WithZ( 0 ) - new Vector3( 1409.2f,-298.43f,0 )).Length < 10.5f,
		94 => p.z < 9.5f && p.y > -115 && p.y < -85,
		_ => false
	};

	static void Gravity( ref Vector3 p, ref float v )
	{
		v -= 9.6f * Tick;
		p.z += v * Tick;
		if ( p.z < 1 ) { p.z = 1; v = 0; }
	}

	void RaceMove( PilotInput input )
	{
		if ( !Race.Finished && Race.Rivals == null ) return;
		bool lead = Race.Leads( this );
		var world = Race.World;
		var course = Race.WorldTransform;
		var p = course.PointToLocal( WorldPosition ) / S;
		int region = world.Region( p, Race.Region );
		if ( RaceState != 0 )
		{
			if ( lead ) Race.Rivals?.AdvanceWrecks( world, Tick );
			elapsed += Tick;
			if ( RaceState == 4 && elapsed > 2.5f )
			{
				RaceState = 6;
				elapsed = 0;
			}
			else if ( RaceState == 6 && elapsed >= 1.1f )
			{
				var pose = lastRank < 0 ? Race.Checkpoint : retry;
				if ( !ClearSpawn( pose ) ) return;
				RaceState = 0;
				WorldTransform = pose;
				var phase = clock;
				ResetDrive();
				clock = phase;
				visual.Enabled = true;
				obstruction = slope = airborne = recoil = 0;
				recovery = 1.5f;
				if ( lead && Race.Result.Message < 20 ) Race.Result.Message = 5;
				region = world.Region( course.PointToLocal( WorldPosition ) / S, region );
			}
			if ( lead ) Race.Advance( region, RaceState, 0, Tick );
			return;
		}

		if ( lead && !pilot.IsValid() && Race.Result.Finishing )
		{
			Race.Advance( Race.Region, 0, 0, Tick );
			return;
		}
		if ( !Race.Finished ) world.Collect( p, region );
		var yaw = Rotation.FromYaw( motion.Attitude.Heading - course.Rotation.Yaw() );
		float before = Speed;
		float gate = Race.Finished ? -100 : Race.Result.Clock;
		if ( gate >= 0 ) input = default;
		motion.AdvanceDrive( input, Tick, airborne, gate );
		if ( before < .01f && Speed > .01f && accelerate != null )
			Sound.Play( accelerate, WorldPosition ).Pitch = (.8f + Game.Random.Float()*.2f)*.25f;
		recoil = Math.Abs( recoil ) < .01f ? 0 : Math.Clamp( recoil,-1,1 ) * .8f;
		var center = p + yaw.Forward*(Speed*Tick);
		var front = center + yaw.Forward*1.5f;
		var rear = center - yaw.Forward*1.5f;
		Gravity( ref front, ref frontVelocity );
		Gravity( ref rear, ref backVelocity );
		bool crash = false;
		if ( lead ) Race.Rivals?.Step( world, Tick, Speed, Kick, ref recoil, out crash, ref front, ref rear );
		else if ( Race.Rivals != null ) crash = Race.Rivals.Touch( p, yaw.Forward, Tick, Kick, ref recoil, ref front, ref rear );
		crash |= Hazard( region, p );
		front += yaw.Right*(Kick*20*Tick);
		rear += yaw.Right*(Kick*20*Tick);
		var a = front;
		var b = rear;
		world.Contact( ref front, region, motion.FrontLift*2 );
		world.Contact( ref rear, region, motion.RearLift*2 );
		if ( Speed >= 0 ) world.Contact( ref front, region, motion.FrontLift*2 );
		else world.Contact( ref rear, region, motion.RearLift*2 );
		NativeCourseSupport( course, ref front, motion.FrontLift, frontVelocity );
		NativeCourseSupport( course, ref rear, motion.RearLift, backVelocity );
		var df = front-a;
		var dr = rear-b;
		if ( df.z > 0 ) frontVelocity = 0;
		if ( dr.z > 0 ) backVelocity = 0;
		airborne = df.Length > .0001f || dr.Length > .0001f ? 0 : airborne + Tick;
		if ( world.Trace( front-Vector3.Up*motion.FrontLift, rear-Vector3.Up*motion.RearLift, region ) )
		{
			obstruction += Tick;
			crash |= obstruction >= 30;
			front = a;
			rear = b;
			motion.Drive.Coefficient -= motion.Attitude.Pitch * Tick * .01f;
		}
		else
		{
			obstruction = 0;
			bool head = df.Length > .0001f && Math.Abs( df.Normal.z ) < .5735f;
			bool tail = dr.Length > .0001f && Math.Abs( dr.Normal.z ) < .5735f;
			if ( head ) motion.Drive.ForwardBlock = 2;
			if ( tail ) motion.Drive.ReverseBlock = 2;
			if ( (head && -df.Normal.Dot( yaw.Forward ) > .9f) || (tail && dr.Normal.Dot( yaw.Forward ) > .9f) )
			{
				Contacts++;
				if ( region is < 56 or > 66 )
				{
					if ( motion.Drive.Coefficient > .015f )
					{
						Race.Cue( 1, .5f + 3.5f * Game.Random.Float(), WorldPosition );
						Race.Cue( 3, (.25f + .75f * Game.Random.Float()) * .25f, WorldPosition );
					}
					crash |= motion.Drive.Coefficient > .15 * 1.6;
				}
				motion.Drive.Coefficient = 0;
			}
		}
		slope = MathF.Atan2( front.z-rear.z, 3 ) * (180/MathF.PI);
		WorldPosition = course.PointToWorld( (front+rear)*(.5f*S) );
		motion.Steer( input, Tick, slope, recoil, gate );
		WorldRotation = Rotation.FromYaw( motion.Attitude.Heading );
		recovery -= Tick;
		if ( crash ) RaceCrash();
		int rank = RaceWorld.Rank( region );
		if ( rank != lastRank && RaceState == 0 ) { retry = WorldTransform; lastRank = rank; }
		if ( !lead ) return;
		Race.Advance( region, RaceState, motion.Drive.Coefficient, Tick );
		if ( recovery > 0 || RaceState != 0 ) Race.Result.WrongWay = 0;
	}

	void RaceCrash()
	{
		RaceState = 4;
		elapsed = .5f;
		visual.Enabled = false;
		Race.Cue( 29, (.7f+Game.Random.Float()*.3f)*.25f, WorldPosition );
		StartFlashes();
	}
}
