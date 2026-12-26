using Sandbox;
using System;
using System.Collections.Generic;

namespace ShadowsOfTheEmpire;

// 461C46, 461E98 and 462132. Bit 0 is the positive-X muzzle.
internal struct GladiatorVolley
{
	internal float Timer;
	internal int Index;
	internal float Interval( bool longTable ) => Index switch
	{
		0 => longTable ? .4f : .2f, 1 or 5 => .2f, 2 => .3f, 3 => longTable ? .75f : .1f,
		4 => .4f, 6 => .75f, 7 => .34f, _ => longTable ? .5f : .1f
	};
	internal int Fire( int mode, float dt, bool end, float facing )
	{
		if ( mode != 2 && (!end || facing <= .5f) ) return 0;
		Timer -= dt;
		if ( Timer <= 0 )
		{
			Index = (Index + 1) % 9;
			if ( !end ) return 0;
			Timer = Interval( mode == 1 );
		}
		else if ( mode != 1 ) return 0;
		return mode == 2 ? 3 : Index % 2 == 1 ? 1 : 2;
	}
	internal static int Select( float range, float first, float second ) =>
		first < .5f ? 0 : range >= 30 ? second > .6f ? 2 : 1 :
		range >= 20 ? second > .3f ? 0 : 3 : second > .6f ? 1 : 3;
}

public sealed partial class PalaceGladiator
{
	GladiatorVolley volley;
	int mode;
	float range, facing, beamTime, beamYaw, beamPitch, sweepRate;
	bool sweep;
	SoundHandle movement, beam;
	string moving;
	readonly Dictionary<string, SoundEvent> cues = new();
	SoundHandle Cue( string name, Vector3 at, float level = 1 )
	{
		if ( !cues.TryGetValue( name, out var cue ) )
		{
			var file = SoundFile.Load( $"mount://sote/sounds/{name}.vsnd" );
			if ( file == null || !file.IsValid ) return null;
			cues.Add( name, cue = new SoundEvent { Sounds = [file], Distance = 100 * Unit,
				MinDistance = 10 * Unit, DistanceAttenuation = true } );
		}
		var handle = Sound.Play( cue, at );
		if ( handle != null ) handle.Volume = level;
		return handle;
	}
	void StopLoops()
	{
		movement?.Stop();
		beam?.Stop();
		movement = beam = null;
		moving = null;
	}
	void Engine()
	{
		if ( Phase == 0 && Motion is 2 or 3 ) { movement?.Stop(); movement = null; return; }
		string cue = Phase == 0 ? "atat_2" : "falclp2";
		if ( cue != moving || movement?.IsPlaying != true )
		{
			movement?.Stop();
			movement = Cue( cue, WorldPosition );
			moving = cue;
		}
		if ( movement != null )
		{
			movement.Position = WorldPosition;
			movement.Volume = Phase != 0 && ai.State != 0 ? 24000f / 32700 : 1;
		}
	}
	void Attack( int state )
	{
		if ( ai.Cooldown > 0 ) { Move(); return; }
		aim = LocalRotation.Left;
		beamTime = 0;
		beam?.Stop();
		beam = null;
		float first = Roll();
		mode = GladiatorVolley.Select( range, first, first < .5f ? 0 : Roll() );
		if ( Phase == 2 ) mode = 0;
		if ( mode == 0 )
		{
			ai.Counter = (int)(60 + 60 * Roll());
			if ( Phase == 2 ) ai.Counter = (int)(120 + 180 * Roll());
			sweep = Roll() <= .5f;
			if ( !sweep ) ai.Counter = 10;
			volley.Timer = sweep ? 2 : 1;
		}
		else ai.Counter = (int)(60 + 30 * Roll()) / 2;
		if ( ai.State != 5 ) Play( 2 );
		ai.State = state;
	}
	void Weapons()
	{
		if ( mode == 0 ) { Beam(); return; }
		int barrels = volley.Fire( mode, Dt, EndOfClip, facing );
		if ( barrels == 0 || Encounter.GallWeapons is not {} bank ) return;
		float pitch = 0;
		if ( mode == 2 )
		{
			Roll();
			float roll = 10 * Roll();
			pitch = WorldPosition.z - victim.WorldPosition.z + 20 * Unit <= 0 ? 10 + roll :
				range > 30 ? roll : -10 - roll;
		}
		for ( int side = 1; side <= 2; ++side )
		{
			if ( (barrels & side) == 0 ) continue;
			var start = WorldTransform.PointToWorld( new Vector3( side == 1 ? 4 : -7, 4, 12 ) * Unit );
			if ( mode == 2 )
			{
				var direction = Rotation.From( -pitch, WorldRotation.Left.EulerAngles.yaw + (2 * Roll() - 1) * 20, 0 ).Forward;
				Encounter.LaunchMissile( bank, GameObject, start, direction, 0, victim, true );
			}
			else
			{
				var direction = (victim.WorldPosition - start).Normal;
				Cue( mode == 1 ? "falcfly" : "repeater", start, 28000f / 32700 );
				Encounter.GladiatorBolt( bank, mode, GameObject, start, direction, range );
			}
		}
	}
	void Beam()
	{
		var origin = WorldTransform.PointToWorld( new Vector3( 0, 1, 20 ) * Unit );
		float yaw = WorldRotation.Left.EulerAngles.yaw;
		float elevation = -(victim.WorldPosition + Vector3.Up * (Phase == 2 ? 4 * Unit : 0) - origin).EulerAngles.pitch;
		if ( beamTime <= 0 )
		{
			if ( facing <= .5f ) return;
			if ( volley.Timer > 0 )
			{
				volley.Timer -= Dt;
				if ( volley.Timer < .3f && volley.Timer + Dt >= .3f ) Cue( "chime4", origin );
				if ( volley.Timer > 0 ) return;
			}
			volley.Index = (volley.Index + 1) % 9;
			volley.Timer = volley.Interval( false );
			if ( !EndOfClip ) return;
			int sign = Roll() > .5f ? 1 : -1;
			beamYaw = yaw + (sweep ? 30 * sign : 0);
			sweepRate = sweep ? -40 * sign : 0;
			beamPitch = 2 * Roll() - 1 + (Phase != 0 ? elevation : 0);
			beamTime = sweep ? 3 : .5f;
			return;
		}
		beamYaw += sweepRate * Dt;
		float offset = DeltaYaw( beamYaw, yaw );
		if ( Math.Abs( offset ) >= 30 )
		{
			beamYaw = yaw + Math.Clamp( offset, -30, 30 );
			sweepRate = offset > 0 ? -Math.Abs( sweepRate ) : Math.Abs( sweepRate );
		}
		float pitch = Math.Clamp( beamPitch + (Phase == 0 ? elevation : 0), Phase == 2 ? -90 : -60, 60 );
		beamTime -= Dt;
		ai.Counter = beamTime > 0 ? 10000 : 0;
		Encounter.Fire( GameObject, origin, Rotation.From( -pitch, beamYaw, 0 ).Forward, 0, 5, 150, .01f, EchoEncounter.ShotKind.Train );
		if ( beam?.IsPlaying != true ) beam = Cue( "beamlp1", origin );
		if ( beam != null ) beam.Position = origin;
		if ( beamTime <= 0 ) { beam?.Stop(); beam = null; }
	}
}

public sealed partial class EchoEncounter
{
	internal void GladiatorBolt( WeaponBank bank, int mode, GameObject owner, Vector3 origin, Vector3 direction, float distance )
	{
		BindEffects( bank );
		Emit( mode == 1 ? 22 : 37, owner, origin, direction * (1.25f * distance * PcMeshes.Scale), direction );
	}
}
