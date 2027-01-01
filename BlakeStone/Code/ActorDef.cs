using System;
using System.Collections.Generic;

namespace BlakeStone;

internal readonly record struct LaserOrigin( float Side, float Up, float Second, bool Blue );

internal readonly record struct Attacker( string Name, int Page, int Step, int Frames )
{
	internal const double Duration = 300d / 70;
	internal int Frame( double now ) => Page + (int)(now / (20d / 70)) % Frames * Step;
}

internal sealed record ActorDef( string Title, int[] Health, float Width, float HeightScale, float Speed,
	float Range, float ChaseFactor, float InformantChance, float MinWeapon, bool Friendly, bool Prop,
	bool Crate, bool Smart, bool ShootMode, bool SourceTick, bool NoPain, bool Remove, bool FireOnExit,
	bool BetterShot, bool CloseMelee, bool MeleeOnHit, bool Explodes, bool WakeOnSight, int Points,
	float DeadDuration, string Initial, string Child, string Spot, string AttackSound, string[] DeathSounds,
	Dictionary<string, ActorSequence> States );

internal readonly record struct ActorFrame( int Page, float Tics, bool Fires = false, bool Melee = false,
	string Projectile = null, bool Thinks = false, int Muzzle = 0 );

internal sealed class ActorSequence
{
	internal readonly bool Rotate, Loop;
	internal readonly ActorFrame[] Frames;
	internal readonly float Duration;

	internal ActorSequence( bool rotate, bool loop, ActorFrame[] frames )
	{
		Rotate = rotate;
		Loop = loop;
		Frames = frames;
		foreach ( var frame in frames ) Duration += frame.Tics;
	}

	// FireBurstSub. Exit-triggered bursts examine only the previous frame
	// until completion, when all outstanding firing frames are flushed.
	internal int Burst( double seconds, bool onExit, ref int fired, out bool finished )
	{
		double total = 0, remaining = seconds;
		int index = -1;
		for ( int i = 0; i < Frames.Length; i++ )
		{
			double duration = Frames[i].Tics / 70d;
			if ( index < 0 && (remaining < duration || i == Frames.Length - 1) ) index = i;
			total += duration;
			remaining -= duration;
		}
		finished = seconds >= total;
		int mask = 0;
		if ( finished )
		{
			if ( onExit )
				for ( int j = fired + 1; j < Frames.Length; j++ )
					if ( Frames[j].Fires && !Frames[j].Thinks ) mask |= 1 << j;
			fired = -1;
			return mask;
		}
		if ( Frames[index].Thinks ) mask |= 1 << index;
		if ( onExit ) index--;
		if ( index >= 0 && fired != index && Frames[index].Fires && !Frames[index].Thinks )
		{
			fired = index;
			mask |= 1 << index;
		}
		return mask;
	}

	internal int Index( double tics )
	{
		if ( Loop && Duration > 0 ) tics %= Duration;
		for ( int i = 0; i < Frames.Length - 1; i++ )
		{
			tics -= Frames[i].Tics;
			if ( tics < 0 ) return i;
		}
		return Frames.Length - 1;
	}

	internal static int Bucket( double yaw, double toEye ) => (int)Math.Floor( ((toEye - yaw + 22.5) % 360 + 360) % 360 / 45 );
}
