using Sandbox;
using System;

namespace ShadowsOfTheEmpire;

public sealed partial class HothScout
{
	// 40A960 and 4CAAE0. Reacquisition preserves the current volley index.
	internal static float Delay( int i ) => i switch
	{
		0 or 5 => .5f, 1 => .1f, 2 or 4 => 1, 3 => .25f, 6 => .2f,
		7 => .52f, 8 => .3f, _ => throw new ArgumentOutOfRangeException( nameof(i) )
	};

	void Change( int state )
	{
		State = state;
		counter = 0;
		if ( state <= 2 )
		{
			counter = (int)((1 + .5f * Game.Random.Float()) * (state == 1 ? 16 : 32));
			target = null;
		}
		if ( state == 4 ) reload = Delay( sequence );
	}

	GameObject Obstacle( Vector3 origin, Vector3 direction, float range )
	{
		var trace = Scene.Trace.Ray( origin, origin + direction * (range*S) )
			.IgnoreGameObjectHierarchy( GameObject ).Run();
		return trace.GameObject;
	}

	static bool Imperial( GameObject obj ) => obj.IsValid() &&
		(obj.GetComponentInParent<HothScout>().IsValid() || obj.GetComponentInParent<HothWalker>().IsValid() ||
		obj.GetComponentInParent<ProbeDroid>().IsValid());

	bool Decide()
	{
		if ( State <= 2 )
		{
			if ( --counter <= 0 )
			{
				Change( State == 2 && Game.Random.Float() > .75f ? 1 : 2 );
				return false;
			}
		}
		else counter++;
		if ( (counter & 3) == 0 && CombatReady )
			target = ImperialTargets.Nearest( this, WorldPosition + Vector3.Up * (35*S), Ahead,
				.5f, 800*S*800*S, false, receivers: mission.Candidates() );
		if ( State <= 2 )
		{
			if ( target.IsValid() ) Change( 3 );
			return false;
		}
		if ( State == 3 )
		{
			Change( target.IsValid() ? 4 : 2 );
			return false;
		}
		if ( !target.IsValid() || dot < .5f || distance > 800 )
		{
			Change( 3 );
			return false;
		}
		if ( (reload -= Tick) > 0 ) return false;
		sequence = (sequence+1)%9;
		reload = Delay( sequence );
		return distance <= 750 && !Imperial( Obstacle( head.WorldPosition, Aim, 750 ) );
	}

	void TrackEnemy()
	{
		var goal = Ahead;
		if ( target.IsValid() )
		{
			var point = ImperialTargets.Center( target );
			if ( target is Snowspeeder ship ) point += ship.WorldRotation.Forward * (.19f * distance * S);
			if ( target is HothWing wing ) point += wing.WorldRotation.Forward * (.19f * distance * S);
			var delta = point - head.WorldPosition;
			distance = delta.Length / S;
			goal = delta.Normal;
			dot = Ahead.Dot( goal );
			if ( dot < .5f ) target = null;
		}
		if ( !target.IsValid() )
		{
			goal = Ahead;
			distance = 800;
			dot = 1;
		}
		var right = new Vector3( Aim.y, -Aim.x, 0 ).Normal;
		var correction = Vector3.Cross( right, Aim ) * Math.Clamp( goal.z - Aim.z, -2.5f, 2.5f )
			- right * Vector3.Cross( Aim, goal ).z;
		Aim = (Aim + correction * (4*Tick)).Normal;
		head.WorldRotation = Rotation.LookAt( Aim ) * Rotation.FromYaw( 90 );
	}

	void Shoot()
	{
		var basis = Rotation.LookAt( Aim ) * Rotation.FromYaw( -90 );
		Vector3 Muzzle( float side ) => head.WorldPosition + basis * new Vector3( side, 19.375f, -1.075f ) * S;
		var shot = Rotation.FromYaw( Game.Random.Float( -2, 2 ) ) * Rotation.LookAt( Aim )
			* Rotation.FromPitch( Game.Random.Float( -2, 2 ) );
		assets.Shields[SlotId-1].FirePair( combat, blasts, GameObject, Muzzle( .78f ), Muzzle( -.78f ), shot );
		NpcFx.SoundAt( this, 83, head.WorldPosition, .125f, 20000 );
	}

	internal static float Turn( bool inner, float range, float facing, float cross )
	{
		if ( range <= (inner ? 120 : 350) && facing > -.5f ) return cross < 0 ? 2 : -2;
		if ( range >= (inner ? 270 : 450) && facing < .7071f ) return cross < 0 ? -2 : 2;
		return 0;
	}

	void Steer()
	{
		if ( State == 1 ) return;
		var local = mission.WorldTransform.PointToLocal( WorldPosition ) / S;
		var anchor = escort.IsValid() ? mission.WorldTransform.PointToLocal( escort.WorldPosition ) / S
			: mission.Battle.Current.Center;
		var delta = anchor - local;
		var forward = mission.WorldRotation.Inverse * Ahead;
		bool inner = (SlotId & 1) == 0;
		float range = delta.Length;
		float yaw = Turn( inner, range, forward.Dot( delta.Normal ), Vector3.Cross( forward, delta ).z );
		if ( State == 2 && (counter & 3) == 0 && (inner ? range is >= 120 and <= 220 : range is >= 350 and <= 400) )
		{
			float roll = Game.Random.Float();
			if ( roll > .5f ) yaw += roll > .75f ? 3 : -3;
		}
		if ( local.z is < 0 or > 10 )
			WorldPosition = mission.WorldTransform.PointToWorld( local.WithZ( 3 ) * S );
		for ( int x = -15; x <= 15; x += 15 )
		{
			var hit = Obstacle( WorldPosition + WorldRotation * new Vector3( x, 0, 15 ) * S, Ahead, 75 );
			if ( !hit.IsValid() ) continue;
			if ( Imperial( hit ) || hit.GetComponentInParent<Snowspeeder>().IsValid() ||
				hit.GetComponentInParent<HothGun>().IsValid() ) yaw += 4;
			break;
		}
		if ( yaw != 0 ) WorldRotation *= Rotation.FromYaw( yaw );
		var sample = local + mission.WorldRotation.Inverse * Ahead * 75;
		if ( mission.Level.Ground.Height( sample.x, sample.y, out _, out _ ) > 0 )
			WorldRotation *= Rotation.FromYaw( 2 );
	}
}
