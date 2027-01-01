using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Prey.Apex;

using Vector3 = System.Numerics.Vector3;

/// <summary>
/// How an Apex swims while it comes. Waves go down it from its neck to the end of its tail, and grow on the way. What's further down it goes where
/// what's before that went a while ago, and its arms trail behind whatever they grow out of. This is all of that at one time, and there's none once it stays where it is.
/// </summary>
internal sealed class ApexSwim
{
	/// <summary>The line through the middle of a body, from its head to the end of its tail, and which way each place on it swings.</summary>
	public sealed class Spine
	{
		internal const int Steps = 32;
		internal readonly Vector3[] At = new Vector3[Steps + 1], Side = new Vector3[Steps + 1], Ahead = new Vector3[Steps + 1];
		internal float Length;

		/// <summary>How far along it its chest is, up to 1.</summary>
		public float Chest { get; private set; }

		/// <summary>Null if there's nothing of the game's.</summary>
		internal static Spine Of( IEnumerable<ApexBody.Sheet> sheets, Vector3 chest )
		{
			var result = new Spine();
			var counts = new float[Steps + 1];
			foreach ( var sheet in sheets )
			{
				for ( int i = 0; i < sheet.Places.Length; i++ )
				{
					int at = (int)(sheet.Alongs[i] * Steps + 0.5f);
					result.At[at] += sheet.Places[i];
					counts[at]++;
				}
			}
			if ( counts.All( x => x == 0 ) )
				return null;
			// Where there's nothing it's between what's before and after that
			var known = Enumerable.Range( 0, Steps + 1 ).Where( x => counts[x] > 0 ).ToArray();
			foreach ( int i in known )
				result.At[i] /= counts[i];
			for ( int i = 0; i <= Steps; i++ )
			{
				if ( counts[i] > 0 )
					continue;
				int before = known.LastOrDefault( x => x < i, known[0] ), after = known.FirstOrDefault( x => x > i, known[^1] );
				result.At[i] = before < i && after > i ? Vector3.Lerp( result.At[before], result.At[after], (i - before) / (float)(after - before) ) : result.At[before < i ? before : after];
			}
			for ( int n = 0; n < 6; n++ )
			{
				var old = result.At.ToArray();
				for ( int i = 1; i < Steps; i++ )
					result.At[i] = (old[i - 1] + old[i] * 2 + old[i + 1]) / 4;
			}
			var side = Vector3.UnitY;
			for ( int i = 0; i <= Steps; i++ )
			{
				var ahead = result.At[Math.Min( i + 1, Steps )] - result.At[Math.Max( i - 1, 0 )];
				result.Ahead[i] = ahead = ahead.LengthSquared() > 1e-4f ? Vector3.Normalize( ahead ) : -Vector3.UnitZ;
				side -= ahead * Vector3.Dot( side, ahead );
				result.Side[i] = side = side.LengthSquared() > 1e-4f ? Vector3.Normalize( side ) : Vector3.Normalize( Vector3.Cross( ahead, Vector3.UnitX ) );
				if ( i > 0 )
					result.Length += Vector3.Distance( result.At[i], result.At[i - 1] );
			}
			result.Chest = Enumerable.Range( 0, Steps + 1 ).MinBy( x => Vector3.DistanceSquared( result.At[x], chest ) ) / (float)Steps;
			return result;
		}

		internal static (int At, float Part) On( float along )
		{
			float s = Math.Clamp( along, 0, 1 ) * Steps;
			int at = Math.Min( (int)s, Steps - 1 );
			return (at, s - at);
		}
	}

	/// <summary>Turned and moved.</summary>
	readonly record struct Frame( Vector3 X, Vector3 Y, Vector3 Z, Vector3 At )
	{
		public Vector3 Put( Vector3 x ) => X * x.X + Y * x.Y + Z * x.Z + At;
		public Frame After( in Frame first )
		{
			var (a, b, c) = (X, Y, Z);
			Vector3 Turned( Vector3 v ) => a * v.X + b * v.Y + c * v.Z;
			return new( Turned( first.X ), Turned( first.Y ), Turned( first.Z ), Turned( first.At ) + At );
		}
		public static Frame Turn( Quaternion by, Vector3 at ) => new( Vector3.Transform( Vector3.UnitX, by ), Vector3.Transform( Vector3.UnitY, by ), Vector3.Transform( Vector3.UnitZ, by ), at );
	}

	/// <summary>How many seconds later than its head the end of its tail comes along, and how many more the end of an arm does.</summary>
	const float TailLate = 1.3f, ArmLate = 1.05f;

	/// <summary>How far a wave takes its neck and the end of its tail to a side, in metres, and how much of a turn there is of it from one to the other.</summary>
	const float NeckSwings = 10, TailSwings = 165, Waves = 5.4f;

	/// <summary>How much further on in the wave the end of an arm is than what it grows out of.</summary>
	const float ArmWaves = 1.7f;

	/// <summary>The furthest behind that anything is left, in metres.</summary>
	const float MostBehind = 520;

	readonly Spine spine;
	readonly float strength, beat;
	readonly Frame[] along = new Frame[Spine.Steps + 1], late = new Frame[Lates + 1];
	const int Lates = 24;
	const float MostLate = TailLate + ArmLate;

	/// <summary>How it is at some time after it began to come. Null if it isn't swimming then, or nothing's known of what it's like.</summary>
	public static ApexSwim At( Spine spine, float time ) => spine is null || time >= ApexArrival.Over ? null : new( spine, time );

	ApexSwim( Spine spine, float time )
	{
		this.spine = spine;
		(strength, beat) = (ApexArrival.Swims( time ), ApexArrival.Beat( time ));
		// Where all of it was some time ago, from where it is
		var body = ApexArrival.Body( time );
		var back = Quaternion.Conjugate( ApexArrival.Turned( time ) );
		for ( int i = 0; i <= Lates; i++ )
		{
			float then = time - i * MostLate / Lates;
			var off = Vector3.Transform( ApexArrival.Body( then ) - body, back );
			off *= MostBehind / (MostBehind + off.Length());
			// But not into the face of whoever it draws back from
			if ( off.X > 0 )
				off.X *= 0.4f;
			late[i] = Frame.Turn( Quaternion.Normalize( back * ApexArrival.Turned( then ) ), off );
		}
		for ( int i = 0; i <= Spine.Steps; i++ )
		{
			float s = i / (float)Spine.Steps;
			along[i] = Late( TailLate * s * s ).After( Wave( s, 0 ) );
		}
	}

	Frame Late( float seconds )
	{
		float s = Math.Clamp( seconds / MostLate, 0, 1 ) * Lates;
		int at = Math.Min( (int)s, Lates - 1 );
		return Between( late[at], late[at + 1], s - at );
	}

	static Frame Between( in Frame a, in Frame b, float part )
		=> new( a.X + (b.X - a.X) * part, a.Y + (b.Y - a.Y) * part, a.Z + (b.Z - a.Z) * part, a.At + (b.At - a.At) * part );

	/// <summary>What the wave alone does to it: it's taken to a side, and turned as the line through its middle is there.</summary>
	/// <param name="more">How much further on in the wave it is.</param>
	Frame Wave( float s, float more )
	{
		var (at, part) = Spine.On( s );
		Vector3 middle = Vector3.Lerp( spine.At[at], spine.At[at + 1], part ), side = Vector3.Normalize( Vector3.Lerp( spine.Side[at], spine.Side[at + 1], part ) ), ahead = Vector3.Normalize( Vector3.Lerp( spine.Ahead[at], spine.Ahead[at + 1], part ) );
		var (sin, cos) = MathF.SinCos( beat - Waves * s - more );
		float swings = strength * (NeckSwings + TailSwings * MathF.Pow( s, 1.3f )), grows = strength * TailSwings * 1.3f * MathF.Pow( s, 0.3f );
		float slope = (grows * sin - swings * Waves * cos) / spine.Length * Math.Clamp( s * 8, 0, 1 );
		var turn = Quaternion.CreateFromAxisAngle( Vector3.Normalize( Vector3.Cross( ahead, side ) ), MathF.Atan( slope ) );
		return Frame.Turn( turn, middle + side * (swings * sin) - Vector3.Transform( middle, turn ) );
	}

	/// <summary>Where something of its body is now.</summary>
	/// <param name="s">How far along it that is, up to 1.</param>
	public Vector3 Put( Vector3 at, float s )
	{
		var (i, part) = Spine.On( s );
		Vector3 a = along[i].Put( at ), b = along[i + 1].Put( at );
		return a + (b - a) * part;
	}

	/// <summary>The same for something that's in its chest.</summary>
	public Vector3 Chest( Vector3 at ) => Put( at, spine.Chest );

	/// <summary>Where the line of an arm is now.</summary>
	/// <param name="ahead">Which way it goes everywhere on it, and which way is to its side. Those are turned along.</param>
	/// <param name="s">How far along its body the arm grows out of it.</param>
	/// <param name="holds">Whether it goes to the head from there, instead of out.</param>
	public void Put( Span<Vector3> line, Span<Vector3> ahead, Span<Vector3> sides, float s, bool holds )
	{
		for ( int i = 0; i < line.Length; i++ )
		{
			float t = i / (line.Length - 1f);
			var (at, part) = Spine.On( s * (1 - t) );
			var its = holds ? Between( along[at], along[at + 1], part ) : Late( TailLate * s * s + ArmLate * t ).After( Wave( s, ArmWaves * t ) );
			var to = its.Put( line[i] );
			(ahead[i], sides[i], line[i]) = (Vector3.Normalize( its.Put( line[i] + ahead[i] ) - to ), Vector3.Normalize( its.Put( line[i] + sides[i] ) - to ), to);
		}
	}
}
