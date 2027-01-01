using System;
using Sandbox;

namespace Prey;

/// <summary>Shows what a Typhon is doing, on every machine: picks its animations to the moment.</summary>
internal sealed class TyphonAnimator( RigAssets assets, SkinnedModelRenderer renderer )
{
	int slot, clip = -1;
	Move move;
	float idle = Game.Random.Float(), stride, walk, run, sprint, aside, back, right;
	readonly (float Weight, float Time)[] moods = new (float, float)[assets.Rig.Moods.Length];

	/// <summary>Which of the rig's other ways to idle it's in, or -1.</summary>
	public int Mood { get; set; } = -1;

	readonly float[] stances = new float[assets.Rig.Stances.Length];

	/// <summary>How a person holds themselves: 0 for the way they do most of the time, or one of the rig's others.</summary>
	public int Stance { get; set; }

	string upper;
	float upperAge, upperWeight;

	/// <summary>Has the upper body alone show something, over all else.</summary>
	public void PlayUpper( string clip )
	{
		if ( assets.Clip( clip ) is not { } info )
			return;
		upper = info.Name;
		upperAge = 0;
		renderer.Animation.Parameters.TrySet( "upperclip", info.Name );
	}

	/// <summary>Turns the head, or what's pointed at someone, by so many degrees to the left and down.</summary>
	public void Look( float yaw, float pitch, float weight ) => Turn( "look", yaw, pitch, weight );
	public void Point( float yaw, float pitch, float weight ) => Turn( "point", yaw, pitch, weight );

	void Turn( string what, float yaw, float pitch, float weight )
	{
		var parameters = renderer.Animation.Parameters;
		parameters.TrySet( what, weight );
		parameters.TrySet( $"{what}yaw", yaw );
		parameters.TrySet( $"{what}pitch", pitch );
	}

	/// <summary>The move being shown, and for how long it has been, in the animation's own time.</summary>
	public Move Move => move;
	public float Age { get; private set; }
	public float Length { get; private set; }
	public bool Finished => move is null || Age >= Length;

	/// <summary>How far it is through its idle animation and through a cycle of steps, from 0 to 1.</summary>
	public float IdlePhase => idle;
	public float Stride => stride;

	/// <summary>The animation it goes along in, or the one that it stands still in.</summary>
	public string Gait => sprint > 0.5f ? assets.Rig.Sprint : run > 0.5f ? Held?.Run ?? assets.Rig.Run : walk > 0.3f ? Held?.Walk ?? assets.Rig.Walk : Held?.Idle ?? assets.Rig.Idle;

	Stance Held => Stance > 0 && Stance <= assets.Rig.Stances.Length ? assets.Rig.Stances[Stance - 1] : null;

	/// <summary>When the last of the move's animations begins. The moments it hits at count from there.</summary>
	public float LastBegins { get; private set; }

	/// <summary>How it is in the air, while it isn't doing anything: it takes off, falls, and lands.</summary>
	enum Flight { None, Rises, Falls, Lands }
	Flight flight;
	float aloftFor;

	/// <summary>It has just landed, and is getting over that.</summary>
	public bool Lands => flight == Flight.Lands;

	/// <summary>Shows it take off, fall and land, unless it's doing something else meanwhile.</summary>
	/// <param name="limp">It isn't the one who moves its body.</param>
	/// <param name="climbs">How fast it's going up, in units per second.</param>
	public void Fly( bool aloft, bool limp, float climbs, float speed, float delta )
	{
		if ( limp )
		{
			aloftFor = 0;
			if ( flight != Flight.None )
				Fly( null, Flight.None );
			return;
		}
		var rig = assets.Rig;
		float before = aloftFor;
		aloftFor = aloft ? aloftFor + delta : 0;
		if ( rig.Falls is null || move is not null && flight == Flight.None )
			return;

		if ( aloft )
		{
			if ( flight is Flight.Rises or Flight.Falls )
			{
				if ( Finished )
					Fly( rig.Falls, Flight.Falls );
			}
			else if ( climbs > 60 && before > 0 && aloftFor < 0.2f && rig.Jumps is not null )
				Fly( speed > 3.5f * Space.Metre && rig.Leaps is { } leaps ? leaps : rig.Jumps, Flight.Rises );
			// Down a step isn't a fall
			else if ( aloftFor > 0.15f )
				Fly( rig.Falls, Flight.Falls );
		}
		else if ( flight is Flight.Rises or Flight.Falls )
		{
			if ( before > 0.2f )
				Fly( before > 1.25f && rig.Stumbles is { } stumbles ? stumbles : rig.Lands, Flight.Lands );
			else
				Fly( null, Flight.None );
		}
		// It doesn't stop for that when it has somewhere to be
		else if ( flight == Flight.Lands && (Finished || speed > 1.2f * Space.Metre && Age > 0.15f) )
			Fly( null, Flight.None );
	}

	void Fly( Move next, Flight to )
	{
		Play( next );
		flight = next is null ? Flight.None : to;
	}

	public void Play( Move next )
	{
		flight = Flight.None;
		move = next;
		clip = -1;
		Age = Length = LastBegins = 0;
		if ( next is null )
		{
			renderer.Animation.Parameters.TrySet( "blend", 0.25f );
			return;
		}

		foreach ( var part in next.Clips )
		{
			LastBegins = Length;
			Length += assets.Clip( part )?.Length ?? 0;
		}
	}

	/// <param name="speed">How fast it's going, in units per second.</param>
	/// <param name="way">Which way that is to it, in degrees to its left, for one that can go any way.</param>
	public void Update( float delta, float speed, float way = 0 )
	{
		var parameters = renderer.Animation.Parameters;
		var rig = assets.Rig;
		var held = Held;
		ClipInfo walking = assets.Clip( held?.Walk ?? rig.Walk ), running = assets.Clip( held is null ? rig.Run : held.Run ), sprinting = assets.Clip( rig.Sprint );

		idle = Wrap( idle + delta / (assets.Clip( rig.Idle )?.Length ?? 1) );
		parameters.TrySet( "idle", idle );
		for ( int i = 0; i < moods.Length; i++ )
		{
			var (weight, time) = moods[i];
			// It gives way only once whatever follows is there in full
			weight = i < Mood && moods[Mood].Weight < 1 ? weight : Approach( weight, i == Mood ? 1 : 0, delta * (i == Mood ? 4 : 3) );
			time += delta / (assets.Clip( rig.Moods[i] )?.Length ?? 1);
			moods[i] = (weight, weight <= 0 ? 0 : i == rig.Settles ? MathF.Min( time, 1 ) : Wrap( time ));
			parameters.TrySet( $"mood{i}", weight );
			parameters.TrySet( $"moodtime{i}", moods[i].Time );
		}
		for ( int i = 0; i < stances.Length; i++ )
		{
			// As with those: one that others lie over is there until they are
			bool covered = Stance - 1 > i && stances[Stance - 1] < 1;
			stances[i] = covered ? stances[i] : Approach( stances[i], i == Stance - 1 ? 1 : 0, delta * 4.5f );
			parameters.TrySet( $"stance{i + 1}", stances[i] );
		}
		if ( upper is not null )
		{
			float length = assets.Clip( upper )?.Length ?? 0;
			upperAge += delta;
			upperWeight = upperAge < length - 0.2f ? MathF.Min( upperWeight + delta * 12, 1 ) : MathF.Max( upperWeight - delta * 5, 0 );
			parameters.TrySet( "uppertime", Math.Clamp( upperAge / MathF.Max( length, 0.01f ), 0, 1 ) );
			parameters.TrySet( "upper", upperWeight );
			if ( upperWeight <= 0 && upperAge >= length )
				upper = null;
		}
		if ( walking is not null )
		{
			// From one to the next as it gets faster, and feet that keep pace with the ground
			float walkSpeed = walking.Travel / walking.Length, runSpeed = running is null ? walkSpeed * 2 : running.Travel / running.Length;
			float sprintSpeed = sprinting is null ? runSpeed * 2 : sprinting.Travel / sprinting.Length;
			walk = Approach( walk, Math.Clamp( speed / (walkSpeed * 0.5f), 0, 1 ), delta * 5 );
			run = Approach( run, running is null ? 0 : Math.Clamp( (speed - walkSpeed * 1.1f) / MathF.Max( runSpeed * 0.95f - walkSpeed * 1.1f, 1 ), 0, 1 ), delta * 4 );
			sprint = Approach( sprint, sprinting is null ? 0 : Math.Clamp( (speed - runSpeed * 1.15f) / MathF.Max( (sprintSpeed - runSpeed) * 0.6f, 1 ), 0, 1 ), delta * 4 );

			float length = MathX.Lerp( walking.Travel, running?.Travel ?? walking.Travel, run );
			length = MathX.Lerp( length, sprinting?.Travel ?? length, sprint );
			stride = Wrap( stride + (speed > 1 ? speed * delta / MathF.Max( length, 1 ) : 0) );
			parameters.TrySet( "stride", stride );
			parameters.TrySet( "walk", walk );
			parameters.TrySet( "run", run );
			parameters.TrySet( "sprint", sprint );
			if ( rig.AllWays )
			{
				// Between ahead and back it goes by way of the side, where neither of those shows
				float off = MathF.Abs( way );
				aside = Approach( aside, 1 - MathF.Abs( off - 90 ) / 90, delta * 9 );
				back = Approach( back, off > 90 ? 1 : 0, delta * 11 );
				right = Approach( right, way < 0 ? 1 : 0, delta * 11 );
				parameters.TrySet( "aside", aside );
				parameters.TrySet( "back", back );
				parameters.TrySet( "right", right );
			}
		}

		if ( move is null || move.Clips.Length == 0 )
		{
			parameters.TrySet( "slot", 0f );
			return;
		}

		Age += delta * move.Rate;
		float begins = 0;
		int playing = 0;
		while ( playing < move.Clips.Length - 1 && Age >= begins + (assets.Clip( move.Clips[playing] )?.Length ?? 0) )
			begins += assets.Clip( move.Clips[playing++] )?.Length ?? 0;
		if ( assets.Clip( move.Clips[playing] ) is not { } info )
			return;

		if ( playing != clip )
		{
			// The next slot along, so there's always one to blend from
			parameters.TrySet( "blend", clip < 0 ? 0.12f : 0.04f );
			clip = playing;
			slot = slot % RigGraph.Slots + 1;
			parameters.TrySet( $"clip{slot}", info.Name );
		}

		parameters.TrySet( $"time{slot}", Math.Clamp( (Age - begins) / info.Length, 0, 1 ) );
		parameters.TrySet( "slot", (float)slot );
	}

	/// <summary>How the current move takes it along between two moments of it, in the way it faces.</summary>
	public Transform MotionBetween( float from, float to )
	{
		var total = global::Transform.Zero;
		float begins = 0;
		foreach ( var part in move?.Clips ?? Array.Empty<string>() )
		{
			if ( assets.Clip( part ) is not { } info )
				continue;
			float a = Math.Clamp( from - begins, 0, info.Length ), b = Math.Clamp( to - begins, 0, info.Length );
			if ( b > a )
				total = total.ToWorld( info.MotionAt( a ).ToLocal( info.MotionAt( b ) ) );
			begins += info.Length;
		}
		return total;
	}

	static float Wrap( float x ) => x - MathF.Floor( x );
	static float Approach( float from, float to, float step ) => from < to ? MathF.Min( from + step, to ) : MathF.Max( from - step, to );
}
