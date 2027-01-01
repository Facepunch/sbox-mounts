using System;
using System.Collections.Generic;
using System.Numerics;

namespace Prey.Apex;

using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// The arms that an Apex has around whoever looks while it comes. They're made of the game's own strands, and grow out of the middle of its
/// body, wherever that is just then: past both sides of them, around behind their back and over their head. They slide along the way they go,
/// both when they come out and when it takes them back in. All of it is in metres around whoever looks, as in <see cref="ApexArrival"/>.
/// </summary>
internal sealed class ApexReach
{
	/// <summary>How many there are, how many strands are wound together in each, and how many pieces each strand is long.</summary>
	const int Arms = 6, Wound = 3, Pieces = 4;

	/// <summary>How long the piece at the tip is, and how much longer each is than the one before, which makes it as much thicker.</summary>
	const float Piece = 235, Longer = 1.42f;

	/// <summary>How much of a piece there is until the next begins. They end in points, inside of each other.</summary>
	const float Shares = 0.72f;

	/// <summary>How many places there are along the way an arm goes.</summary>
	const int Steps = 200, Dense = 20;

	/// <summary>Where in its body they begin.</summary>
	static readonly Vector3 root = new( -200, 0, -60 );

	sealed class Reaching
	{
		public Vector3[] Way;
		public Vector2 Root;
		public float Phase, Late;
		public int First, Count;
	}

	/// <summary>Where a corner is on a straight arm: how far from its tip, and how far to its sides.</summary>
	readonly record struct Spot( float Back, float Aside, float Up );

	readonly Reaching[] arms = new Reaching[Arms];
	readonly Spot[] spots;
	readonly float most;
	readonly Vector3[] points = new Vector3[10], rough = new Vector3[9 * Dense + 1], path = new Vector3[Steps + 1], across = new Vector3[Steps + 1], up = new Vector3[Steps + 1];
	readonly float[] gone = new float[9 * Dense + 1];

	public int Corners => spots.Length;
	public int[] Indices { get; }
	public Vector2[] Uvs { get; }

	/// <summary>Where all of them are after they were bent.</summary>
	public Vector3[] Places { get; }

	public ApexReach( ApexHide.Limbs limbs, int seed )
	{
		var random = new Random( seed );
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		var its = new List<Spot>();
		var indices = new List<int>();
		var uvs = new List<Vector2>();
		int whirl = random.Next( 2 ) == 0 ? 1 : -1;
		for ( int i = 0; i < Arms; i++ )
		{
			// By turns to their left and right: a low pair, one that closes behind them, and one over their head
			int side = i % 2 == 0 ? whirl : -whirl, kind = i / 2;
			float wide = Between( 0.92f, 1.12f );
			Vector3 At( float x, float y, float z ) => new( x + Between( -6, 6 ), y * side * wide, z + Between( -5, 5 ) );
			var way = kind switch
			{
				0 => new[] { At( -330, 225, 45 ), At( -150, 175, 62 ), At( -35, 118, 40 ), At( 48, 82, 34 ), At( 88, 14, 44 ), At( 70, -52, 62 ), At( 22, -78, 70 ) },
				1 => new[] { At( -340, 285, 150 ), At( -165, 215, 150 ), At( -45, 132, 108 ), At( 38, 84, 84 ), At( 82, 22, 88 ), At( 72, -38, 104 ), At( 26, -62, 112 ) },
				_ => new[] { At( -330, 250, 300 ), At( -170, 175, 262 ), At( -62, 96, 192 ), At( 12, 38, 146 ), At( 62, -14, 112 ), At( 78, -58, 66 ), At( 52, -88, 26 ) },
			};
			var arm = arms[i] = new Reaching { Way = way, Root = new Vector2( side * Between( 20, 60 ), Between( -40, 40 ) ), Phase = Between( 0, MathF.Tau ), Late = Between( 0, 1.3f ), First = its.Count };
			for ( int j = 0; j < Wound; j++ )
			{
				float back = j * 58 + Between( 0, 20 ), length = Piece * (j == 0 ? 1 : 0.94f);
				for ( int k = 0; k < Pieces; k++ )
				{
					// The first of them is the thick one, and the others go around it
					var limb = limbs.Strands[j == 0 ? 0 : 1 + random.Next( limbs.Strands.Length - 1 )];
					int first = its.Count;
					var (sin, cos) = MathF.SinCos( Between( 0, MathF.Tau ) );
					float shift = Between( 0, 1 );
					for ( int c = 0; c < limb.Places.Length; c++ )
					{
						var place = limb.Places[c];
						float from = back + (1 - place.X) * length;
						// It comes out of the piece before it, and isn't cut off
						float begins = k == Pieces - 1 ? 1 : 0.5f + 0.5f * Math.Clamp( place.X / 0.2f, 0, 1 );
						float a = place.Y * cos - place.Z * sin, b = place.Y * sin + place.Z * cos;
						float turn = from / 165 + j * MathF.PI, off = j == 0 ? 0 : (0.018f + 0.022f * (1 - place.X * 0.6f)) * length;
						its.Add( new( from, a * length * begins + MathF.Cos( turn ) * off, b * length * begins + MathF.Sin( turn ) * off ) );
						uvs.Add( new( limb.Uvs[c].X * 2, limb.Uvs[c].Y + shift ) );
					}
					foreach ( int index in limb.Indices )
						indices.Add( first + index );
					back += length * Shares;
					length *= Longer;
				}
			}
			arm.Count = its.Count - arm.First;
		}
		(spots, Indices, Uvs, Places) = (its.ToArray(), indices.ToArray(), uvs.ToArray(), new Vector3[its.Count]);
		// All of the strands of an arm have to go as far back
		float reaches = 0;
		for ( int j = 0; j < Pieces; j++ )
			reaches += Piece * 0.94f * MathF.Pow( Longer, j ) * (j == Pieces - 1 ? 1 : Shares);
		most = reaches;
	}

	static float Smooth( float x )
	{
		x = Math.Clamp( x, 0, 1 );
		return x * x * (3 - 2 * x);
	}

	/// <summary>How much of the way each has gone, up to 1.</summary>
	static float Goes( float time, float late )
	{
		float comes = Smooth( (time - ApexArrival.Reaches - late) / (ApexArrival.Around - ApexArrival.Reaches - 1.3f) );
		float leaves = Math.Clamp( (time - ApexArrival.LetsGo - late * 0.6f) / (ApexArrival.TakenIn - ApexArrival.LetsGo - 0.8f), 0, 1 );
		return comes * (1 - MathF.Pow( leaves, 1.5f ));
	}

	/// <summary>Puts all of them where they are at some time. One at a time.</summary>
	/// <param name="body">Where the middle of its body is.</param>
	/// <param name="swim">How it swims, or null if it doesn't.</param>
	public void Bend( float time, Vector3 body, ApexSwim swim )
	{
		foreach ( var arm in arms )
			Bend( arm, time, body, swim );
	}

	void Bend( Reaching arm, float time, Vector3 body, ApexSwim swim )
	{
		var its = Places.AsSpan( arm.First, arm.Count );
		float goes = Goes( time, arm.Late );
		var from = root + new Vector3( 0, arm.Root.X, arm.Root.Y );
		from = body + Vector3.Transform( swim?.Chest( from ) ?? from, ApexArrival.Turned( time ) );
		if ( goes <= 0.001f )
		{
			its.Fill( from );
			return;
		}

		// They're never quite still, and close in on whoever they're around while it looks at them
		float closes = Smooth( (time - ApexArrival.Around) / 4 ) * (1 - Smooth( (time - ApexArrival.LetsGo) / 3 ));
		(points[0], points[1]) = (from, from);
		// Out of its body to the side they go past
		points[2] = Vector3.Lerp( from, arm.Way[0], 0.42f ) + new Vector3( 0, arm.Way[0].Y * 0.3f, 26 );
		for ( int i = 0; i < arm.Way.Length; i++ )
		{
			float beat = time * 0.75f + arm.Phase - i * 0.8f;
			var drift = new Vector3( MathF.Sin( beat * 0.8f + 1 ), MathF.Sin( beat ), MathF.Sin( beat * 1.2f + 2 ) ) * (i < 2 ? 15 : 7);
			var close = i > 1 ? new Vector3( 1 - 0.13f * closes, 1 - 0.13f * closes, 1 - 0.06f * closes ) : Vector3.One;
			points[i + 3] = arm.Way[i] * close + drift;
		}
		int last = points.Length - 1, all = 0;
		rough[0] = points[1];
		gone[0] = 0;
		for ( int i = 1; i < last; i++ )
		{
			Vector3 a = points[i - 1], b = points[i], c = points[i + 1], d = i + 2 <= last ? points[i + 2] : c * 2 - b;
			for ( int n = 1; n <= Dense; n++ )
			{
				float t = n / (float)Dense;
				rough[++all] = ((b * 2) + (c - a) * t + (a * 2 - b * 5 + c * 4 - d) * (t * t) + (b * 3 - a - c * 3 + d) * (t * t * t)) * 0.5f;
				gone[all] = gone[all - 1] + Vector3.Distance( rough[all], rough[all - 1] );
			}
		}
		float length = gone[all], step = length / Steps;
		for ( int i = 0, at = 0; i <= Steps; i++ )
		{
			float far = i * step;
			while ( at < all - 1 && gone[at + 1] < far )
				at++;
			path[i] = Vector3.Lerp( rough[at], rough[at + 1], Math.Clamp( (far - gone[at]) / MathF.Max( gone[at + 1] - gone[at], 0.001f ), 0, 1 ) );
		}
		var aside = Vector3.UnitZ;
		for ( int i = 0; i <= Steps; i++ )
		{
			var ahead = Vector3.Normalize( path[Math.Min( i + 1, Steps )] - path[Math.Max( i - 1, 0 )] );
			aside -= ahead * Vector3.Dot( aside, ahead );
			across[i] = aside = aside.LengthSquared() > 1e-6f ? Vector3.Normalize( aside ) : Vector3.Normalize( Vector3.Cross( ahead, Vector3.UnitY ) );
			up[i] = Vector3.Cross( ahead, aside );
		}

		// It's stretched where it would be too short
		float tip = goes * length, stretch = MathF.Max( tip / most, 1 );
		for ( int i = 0; i < its.Length; i++ )
		{
			ref readonly var spot = ref spots[arm.First + i];
			float far = tip - spot.Back * stretch;
			// What isn't out yet is all in one place inside of it, and it's thickest where it comes out
			float there = Smooth( far / 110 ) * (1.9f - 0.9f * Smooth( far / 620 )), s = Math.Clamp( far / step, 0, Steps );
			int at = Math.Min( (int)s, Steps - 1 );
			float part = s - at;
			its[i] = path[at] + (path[at + 1] - path[at]) * part
				+ (across[at] + (across[at + 1] - across[at]) * part) * (spot.Aside * there) + (up[at] + (up[at + 1] - up[at]) * part) * (spot.Up * there);
		}
	}
}
