using System;
using Sandbox;

namespace ShadowsOfTheEmpire;

// One mutable receiver per serialized PRBT. A slot is recycled in place
// (43AFF0), then consumed permanently by 43B144. No generic HP delegate
// may bypass the station mask or apply a gun hit to the inner target.
internal sealed class SkyWorldTarget( Vector3 point, float heading )
{
	internal Vector3 Position = point;
	internal float Health = 100000, Heading = heading, Elevation, Wait;
	internal int Attempts;
	internal bool Inner, Destroyed;

	internal bool Shot( float damage, int mask )
	{
		if ( Destroyed || (mask & 0x40) == 0 ) return false;
		if ( Math.Abs( Position.x ) > 2000 ) Health -= damage;
		return true;
	}

	internal bool Prox( Vector3 p, float radius )
	{
		if ( Destroyed || (Position - p).LengthSquared >= radius * radius ) return false;
		Health -= 30;
		return true;
	}

	internal int Update( int difficulty, float dt )
	{
		if ( Destroyed ) return 0;
		if ( !Inner )
		{
			double regen = 5 + 2.5 * (difficulty - 1);
			Health = (float)Math.Min( Health + dt * regen, 20 + 10 * difficulty );
			if ( Health > 0 ) return 0;
			Health = 5;
			Position = new( Position.x * .02f, Position.y * .02f, Position.z - 92 );
			Inner = true;
			return 1;
		}
		if ( Health > 0 ) return 0;
		Destroyed = true;
		return 2;
	}

	// Keep the retail polynomials and endpoint branches from 428D50
	// and 428C00. Small angle differences can change the firing gate.
	static float Bearing( float y, float x )
	{
		float a = Math.Abs( y ), b = Math.Abs( x ), angle;
		if ( b < .0001f ) angle = 90;
		else if ( a < .0001f ) angle = 0;
		else
		{
			double t = a > b ? b / a : a / b;
			double z = t * t;
			angle = t < .0001f ? 0 : (float)((t + t * z * (-.33333334f + z * (.2f + z * (-.14285715f + z * .063235f)))) * (180 / Math.PI));
			if ( a > b ) angle = 90 - angle;
		}
		if ( x <= -.0001f ) angle = 180 - angle;
		return y <= -.0001f ? -angle : angle;
	}

	static float Pitch( float value )
	{
		float a = Math.Abs( value );
		if ( a > .999999f ) return value < 0 ? -90 : 90;
		bool complement = a >= .70710677f;
		double t = complement ? (float)Math.Sqrt( 1 - (double)a * a ) : a;
		double z = t * t;
		float radians = t < .001f ? (float)t : (float)(t + t * z * (.16666667f + z * (.075f + z * (.04464286f + z * .047446f))));
		float angle = (float)(radians * (180 / Math.PI));
		if ( complement ) angle = 90 - angle;
		return value < 0 ? -angle : angle;
	}

	// 43B4BB..43B8A9. Pitch affects the firing matrix. Only heading
	// goes into the visible root. Firing attempts advance even on a miss.
	internal void Track( int slot, Vector3 player, int difficulty, float dt,
		Func<float> roll, Action<int,Vector3,Vector3,float> fire )
	{
		var muzzle = Position + Vector3.Up * 100;
		var delta = player - muzzle;
		if ( delta.LengthSquared >= 6250000 )
		{
			Heading += 30 * dt;
			Elevation *= .9f;
			return;
		}
		var v = delta.Normal;
		float yaw = Bearing( -v.x, v.y );
		float pitch = Pitch( v.z );
		if ( Heading - yaw < -180 ) Heading += 360;
		if ( Heading - yaw > 180 ) Heading -= 360;
		Heading += Math.Clamp( yaw - Heading, -60 * dt, 60 * dt );
		Elevation += Math.Clamp( pitch - Elevation, -50 * dt, 50 * dt );
		Wait -= dt;
		if ( Wait > 0 || roll == null ) return;
		if ( Math.Abs( Heading - yaw ) < 10 && Elevation > -70 )
		{
			roll(); // 43B7DF sound pitch
			float h = Heading * (MathF.PI / 180), e = Elevation * (MathF.PI / 180);
			var direction = new Vector3( -MathF.Sin( h ) * MathF.Cos( e ), MathF.Cos( h ) * MathF.Cos( e ), MathF.Sin( e ) );
			fire?.Invoke( slot, muzzle * PcMeshes.Scale, direction, 30 + 35 * (difficulty - 1) );
		}
		Wait = .5f + roll();
		if ( ++Attempts == 9 ) Attempts = 0;
	}

	// 410E40 -> 46D180. A shot-facing vertical rectangle followed by
	// one cap, not a cylinder raycast. Both radii are 50. Endpoints of
	// the vertical range are inclusive, the lateral extent is strict.
	internal float Hit( Vector3 start, Vector3 direction, float length )
	{
		if ( Destroyed ) return -1;
		var xy = new Vector3( direction.x, direction.y, 0 );
		float speed = xy.Length;
		if ( speed > .0001f )
		{
			var n = xy / speed;
			var side = Position - n * 50;
			float t = (side - start).Dot( n ) / speed;
			if ( t > 0 && t <= length )
			{
				var d = start + direction * t - side;
				if ( d.z >= 0 && d.z <= 100 && d.x * d.x + d.y * d.y < 2500 ) return t;
			}
		}
		if ( Math.Abs( direction.z ) <= .0001f ) return -1;
		float cap = (Position.z + (direction.z > 0 ? 0 : 100) - start.z) / direction.z;
		if ( cap <= 0 || cap > length ) return -1;
		var distance = start + direction * cap - Position;
		return distance.x * distance.x + distance.y * distance.y < 2500 ? cap : -1;
	}
}

internal sealed class SkyWorldState
{
	internal bool ChaseFinished, LevelComplete, Escaped, Interior;
	internal float Finish = -1, Transition = -1, Sequence = -1, EscapeTime = -1;
	internal int Turrets = 4, Cores = 4, Visibility = 4095;
	internal int Cue = 1;
	float messageTime;

	// 415F98, 416321. Test before subtracting. Later objective messages
	// inherit the remaining delay even if the previous cue was skipped.
	internal string NextVoice( float dt )
	{
		if ( messageTime >= 0 ) { messageTime -= dt; return null; }
		string sound = Cue switch
		{
			1 => "ilb46", 2 => "ilu13", 3 => "ilu16", 10 => "ilu17",
			20 => "ilu19", 30 => "ilu20", _ => null
		};
		if ( sound == null ) return null;
		if ( Cue == 1 ) messageTime = 10;
		if ( Cue == 2 ) messageTime = 6;
		Cue++;
		return sound;
	}

	internal void Chase( bool finish, float dt )
	{
		if ( Transition >= 0 ) { LevelComplete |= (Transition -= dt) <= 0; return; }
		if ( finish && Finish < 0 ) Finish = 5;
		if ( Finish >= 0 && (Finish -= dt) <= 0 ) { ChaseFinished = true; Transition = 2; }
	}

	internal void Credit( int result )
	{
		if ( result == 1 && --Turrets == 0 ) Cue = Math.Max( Cue, 10 );
		if ( result != 2 || --Cores != 0 ) return;
		Cue = Math.Max( Cue, 20 );
		EscapeTime = 30;
	}

	internal void Battle( Vector3 player, float dt )
	{
		if ( Transition >= 0 ) LevelComplete |= (Transition -= dt) <= 0;
		if ( Sequence >= 0 )
		{
			Sequence += dt;
			if ( Sequence > 14 ) Cue = Math.Max( Cue, 30 );
			if ( Sequence > 21 && Transition < 0 && !LevelComplete ) Transition = 2;
		}
		else if ( EscapeTime > 0 )
		{
			EscapeTime -= dt;
			float edge = Math.Max( Math.Abs( player.x ), Math.Abs( player.y ) );
			Escaped = edge > 2000;
			if ( EscapeTime < 1 || edge > 4000 ) Sequence = .01f;
		}
		int mask = 0;
		var test = player;
		if ( player.x * player.x + player.y * player.y > 23040000 ||
			!SkyWorld.Station( ref test, 1.2f, out mask ) ) Interior = false;
		else
		{
			test = player;
			if ( SkyWorld.Station( ref test, .6f, out mask ) ) Interior = true;
		}
		Visibility = 4095;
		if ( Cores == 0 )
		{
			for ( int i = 0; i < 12; ++i )
				if ( Sequence > 11 - .1 * i ) Visibility &= ~(1 << i);
			return;
		}
		if ( Interior ) Visibility &= ~12;
		for ( int i = 0; i < 4; ++i )
			if ( (mask & 15) != 0 && (mask & (1 << i)) == 0 )
				Visibility &= ~((Interior ? 3 : 1) << (4 + i * 2));
	}
}
