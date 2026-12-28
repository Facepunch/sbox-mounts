using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Prey.Formats;
using Prey.Textures;

namespace Prey.Apex;

using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;

/// <summary>
/// How the Apex is put together: its head is the game's own, and all the rest is grown from a number, so that no two are the same. All of
/// it is in metres, with X the way that it faces, Y to its left and Z up, and its neck in the middle.
/// </summary>
internal static class ApexShape
{
	public struct Corner
	{
		public Vector3 Position, Normal, Along;
		public Vector2 Uv;

		/// <summary>How much light it catches, from 0 to 1.</summary>
		public float Shade;

		/// <summary>How much of its eyes' light falls on it, and how much it trails behind when the head turns, both from 0 to 1.</summary>
		public float Warmth, Loose;

		/// <summary>How far along a golden strand it is, in metres from the middle of all of it, or less than none if it isn't one.</summary>
		public float Gold;
	}

	public sealed record Part( int Material, Corner[] Corners, int[] Indices );

	public const string HeadFile = "Objects/Cutscenes/ApexArrival/apex_head.cgf";

	/// <summary>What each of its parts is made of.</summary>
	public const string HeadMaterials = "Objects/Cutscenes/ApexArrival/Apex.mtl";

	/// <summary>What the strands on the head are made of, which is what the body is.</summary>
	public const int StrandMaterial = -1;

	/// <summary>Which of the head's materials its eyes have.</summary>
	public const int EyeMaterial = 3;

	/// <summary>And that of the folds around them.</summary>
	const int HoodMaterial = 0;

	/// <summary>How much larger it is than in the game, where it's seen from close by.</summary>
	const float HeadScale = 3.8f;

	/// <summary>Where the head turns in the game's model, which has the whole of it in one piece, and where its eyes are.</summary>
	static readonly Vector3 neck = new( 168, -4, 48 ), eyes = new( 105, -11, 58 );

	/// <summary>How far its brow is bent forward, so that it has some of its head above its eyes even from below.</summary>
	static readonly Quaternion bow = Quaternion.CreateFromAxisAngle( Vector3.UnitY, 15 * MathF.PI / 180 );

	// The model faces the other way
	static Vector3 FromGame( Vector3 at ) => Vector3.Transform( new Vector3( neck.X - at.X, neck.Y - at.Y, at.Z - neck.Z ), bow ) * HeadScale;

	/// <summary>Where its eyes are, once it's in place.</summary>
	public static readonly Vector3[] Eyes = { FromGame( new Vector3( 101, -20, 55 ) ), FromGame( new Vector3( 104, 0, 61 ) ) };

	/// <summary>
	/// What light it catches: next to none from in front, and most of it from behind and above, so that its strands are black with bright
	/// edges, and stand out from the black of space.
	/// </summary>
	static float ShadeOf( Vector3 normal )
	{
		float edge = MathF.Pow( 1 - MathF.Min( MathF.Abs( normal.X ), 1 ), 1.6f );
		return Math.Clamp( 0.05f + edge * (0.26f + 0.69f * MathF.Pow( normal.Z * 0.5f + 0.5f, 1.3f )) + 0.12f * MathF.Max( normal.Z, 0 ), 0, 1 );
	}

	/// <summary>
	/// Whether something in the game's model is a part of its head: what's around its eyes and in its mouth, the hood of folds that goes out from
	/// them all around. The rest of that model is its body.
	/// </summary>
	/// <param name="far">How far from its eyes it goes.</param>
	static bool Belongs( int material, float far ) => far < (material == HoodMaterial ? 160 : 45) && material != 2;

	/// <summary>
	/// Where the corners of the head are while it's turning: its folds are soft, and come around later than its face does, the ends of them last.
	/// </summary>
	/// <param name="behind">How the head was turned a while ago, from how it is now.</param>
	public static void Trail( Corner[] corners, Quaternion behind, float time, Span<Vector3> to )
	{
		const int steps = 24;
		Span<Quaternion> turns = stackalloc Quaternion[steps + 1];
		for ( int i = 0; i <= steps; i++ )
			turns[i] = Quaternion.Slerp( Quaternion.Identity, behind, i / (float)steps );
		for ( int i = 0; i < corners.Length; i++ )
		{
			ref readonly var its = ref corners[i];
			if ( its.Loose <= 0 )
			{
				to[i] = its.Position;
				continue;
			}
			var at = Vector3.Transform( its.Position, turns[Math.Min( (int)(its.Loose * steps + 0.5f), steps )] );
			// They open and close a little, as if it breathed
			float open = 1 + 0.07f * its.Loose * MathF.Sin( time * 0.7f - its.Position.X * 0.006f );
			to[i] = new Vector3( at.X, at.Y * open, at.Z * open );
		}
	}

	/// <summary>How far to a side the middle of a fold is, for there to be one like it on the other.</summary>
	const float Lopsided = 25;

	static Corner Turned( in StaticFile.Vertex its, bool mirrored )
	{
		var at = its.Position - eyes;
		var normal = new Vector3( -its.Normal.X, -its.Normal.Y, its.Normal.Z );
		var along = new Vector3( -its.Tangent.X, -its.Tangent.Y, its.Tangent.Z );
		if ( mirrored )
			(at.Y, normal.Y, along.Y) = (-at.Y, -normal.Y, -along.Y);
		// What hangs down would hide its neck
		if ( at.Z < -25 )
			at.Z = -25 + (at.Z + 25) * 0.74f;
		// And what goes out to its sides would make a cap of it
		if ( MathF.Abs( at.Y ) > 30 )
			at.Y = MathF.CopySign( 30 + (MathF.Abs( at.Y ) - 30) * 0.55f, at.Y );
		(normal, along) = (Vector3.Normalize( Vector3.Transform( normal, bow ) ), Vector3.Transform( along, bow ));
		float far = at.Length();
		// Its eyes light up what's near them and turned to them
		float lit = MathF.Exp( -far / 17 ) + 0.35f * MathF.Exp( -far / 48 );
		return new Corner
		{
			Position = FromGame( eyes + at ), Normal = normal, Along = along, Uv = its.Uv, Shade = Math.Clamp( 0.24f + ShadeOf( normal ) * 0.62f + 0.12f * lit, 0, 1 ), Gold = -1,
			Warmth = Math.Clamp( lit, 0, 1 ), Loose = MathF.Pow( Math.Clamp( (far - 30) / 120, 0, 1 ), 1.5f )
		};
	}

	/// <summary>The head: whatever hangs together in the game's model and belongs to it. Null if it isn't there.</summary>
	public static List<Part> ReadHead( Func<string, byte[]> read )
	{
		if ( read( HeadFile ) is not { } data )
			return null;
		var result = new List<Part>();
		var hoods = new List<Part>();
		foreach ( var piece in StaticFile.Read( data ).Pieces )
		{
			var all = piece.Vertices;
			// Corners in the same place are one
			var places = new Dictionary<(int, int, int), int>();
			var same = new int[all.Length];
			for ( int i = 0; i < all.Length; i++ )
			{
				var p = all[i].Position;
				var key = ((int)MathF.Round( p.X * 10 ), (int)MathF.Round( p.Y * 10 ), (int)MathF.Round( p.Z * 10 ));
				if ( !places.TryGetValue( key, out same[i] ) )
					places[key] = same[i] = i;
			}
			int Root( int i )
			{
				while ( same[i] != i )
					i = same[i] = same[same[i]];
				return i;
			}
			for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
			{
				int a = Root( piece.Indices[i] );
				same[Root( piece.Indices[i + 1] )] = a;
				same[Root( piece.Indices[i + 2] )] = a;
			}
			var reaches = new Dictionary<int, (float Far, float Left, float Right)>();
			for ( int i = 0; i < all.Length; i++ )
			{
				int its = Root( i );
				var off = all[i].Position - eyes;
				var (far, left, right) = reaches.GetValueOrDefault( its, (0, float.MaxValue, float.MinValue) );
				reaches[its] = (MathF.Max( far, off.Length() ), MathF.Min( left, off.Y ), MathF.Max( right, off.Y ));
			}

			var corners = new List<Corner>();
			var indices = new List<int>();
			// The game shows it from one side, where most of its folds are. Those are on the other as well here
			foreach ( bool mirrored in new[] { false, true } )
			{
				var used = new Dictionary<int, int>();
				for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
				{
					var (far, left, right) = reaches[Root( piece.Indices[i] )];
					if ( !Belongs( piece.Material, far ) || mirrored && (piece.Material != HoodMaterial || (left + right) / 2 < Lopsided) )
						continue;
					for ( int c = 0; c < 3; c++ )
					{
						int from = piece.Indices[i + (mirrored ? 2 - c : c)];
						if ( !used.TryGetValue( from, out int at ) )
						{
							used[from] = at = corners.Count;
							corners.Add( Turned( all[from], mirrored ) );
						}
						indices.Add( at );
					}
				}
			}
			if ( indices.Count == 0 )
				continue;
			result.Add( new Part( piece.Material, corners.ToArray(), indices.ToArray() ) );
			if ( piece.Material == HoodMaterial )
				hoods.Add( result[^1] );
		}
		foreach ( var hood in hoods )
			result.Add( Hair( hood ) );
		return result;
	}

	/// <summary>
	/// Strands like those of its body, all over the folds of its head: they go from its face to the ends of the folds and on beyond them, and
	/// some of them are golden. What's under them is only there to keep one from seeing through it.
	/// </summary>
	static Part Hair( Part under )
	{
		const int strands = 440, most = 60;
		var random = new Random( 11 );
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		var surface = new ApexSurface( under.Corners.Select( x => x.Position ).ToArray(), under.Indices, 0.5f );
		var middle = FromGame( eyes ) + new Vector3( 60, 0, 0 );
		var points = new List<Vector3>();
		var found = new List<ApexSurface.Spot>();

		var grown = new Arm { Length = 1, Least = 1.0f };
		Span<Vector3> line = stackalloc Vector3[48];
		Span<float> size = stackalloc float[48];
		for ( int i = 0; i < strands; i++ )
		{
			// Over the folds from a place on them, toward its face and away from it
			var start = surface.Pick( random );
			float swirl = Between( -0.5f, 0.5f );
			found.Clear();
			surface.Walk( start, at => (at - middle).LengthSquared() < 45 * 45 ? default : Vector3.Normalize( middle - at ), swirl, most, found );
			found.Reverse();
			surface.Walk( start, at => Vector3.Normalize( at - middle ), swirl, most, found );
			if ( found.Count < 3 )
				continue;

			// Even steps along it, now higher above the fold and now lower
			points.Clear();
			const float step = 28;
			float phase = Between( 0, 6 ), lift = Between( 2, 9 ), gone = 0;
			for ( int j = 0; j < found.Count; j++ )
			{
				if ( points.Count > 0 && Vector3.Distance( points[^1], found[j].At ) < step && j < found.Count - 1 )
					continue;
				var up = Vector3.Dot( found[j].Up, found[j].At - middle ) < 0 ? -found[j].Up : found[j].Up;
				if ( points.Count > 0 )
				{
					// Long triangles are gone over in more than one step
					var before = points[^1];
					var whole = found[j].At - before;
					for ( float done = step; done < whole.Length() - step * 0.5f && points.Count < 34; done += step )
					{
						gone += step;
						points.Add( before + whole * (done / whole.Length()) + up * lift * 0.3f * MathF.Sin( gone * 0.045f + phase ) );
					}
				}
				gone += step;
				points.Add( found[j].At + up * (lift * (0.8f + MathF.Sin( gone * 0.045f + phase ))) );
				if ( points.Count >= 34 )
					break;
			}
			if ( points.Count < 3 )
				continue;
			// And on from where the fold ends
			var ahead = Vector3.Normalize( points[^1] - points[^2] );
			var bend = new Vector3( Between( -0.25f, 0.05f ), Between( -0.2f, 0.2f ), Between( -0.3f, 0.12f ) );
			for ( int j = random.Next( 3, 12 ); j > 0; j-- )
			{
				ahead = Vector3.Normalize( ahead + bend * 0.45f + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.14f );
				points.Add( points[^1] + ahead * step * 0.8f );
			}

			bool gold = i % 13 == 0;
			float thick = gold ? Between( 1.6f, 2.6f ) : random.Next( 4 ) == 0 ? Between( 4.2f, 7.5f ) : Between( 1.7f, 3.6f );
			int rings = Math.Min( points.Count, 48 );
			for ( int j = 0; j < rings; j++ )
			{
				float t = j / (rings - 1f);
				line[j] = points[j];
				size[j] = thick * (0.35f + 0.65f * MathF.Min( t * 5, 1 )) * MathF.Pow( MathF.Max( 1 - t, 0 ), 0.5f ) * (0.85f + 0.3f * MathF.Sin( j * 1.7f + phase )) + 0.2f;
			}
			grown.Add( line[..rings], size[..rings], thick > 4 ? 5 : 3, 1, gold ? 0 : -1 );
			// Twigs that stand off it
			for ( int j = random.Next( 4 ); j > 0; j-- )
			{
				int at = random.Next( 2, rings - 1 );
				var off = Vector3.Normalize( Vector3.Normalize( points[at] - points[at - 1] ) * Between( 0.8f, 2f ) + Vector3.Normalize( points[at] - middle ) * 0.7f + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.7f );
				var to = points[at];
				for ( int k = 0; k < 6; k++ )
				{
					(line[k], size[k]) = (to, k == 5 ? 0.05f : thick * 0.45f * (1 - k * 0.16f));
					to += off * Between( 9, 17 );
					off = Vector3.Normalize( off + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.25f );
				}
				grown.Add( line[..6], size[..6], 3, 0.92f, gold ? 0 : -1 );
			}
		}

		var made = new Corner[grown.Corners];
		for ( int i = 0; i < made.Length; i++ )
		{
			var at = grown.Places[i];
			var normal = grown.Normals[i];
			float far = (at - FromGame( eyes )).Length() / HeadScale;
			float lit = MathF.Exp( -far / 17 ) + 0.35f * MathF.Exp( -far / 48 );
			made[i] = new Corner
			{
				Position = at, Normal = normal, Along = Vector3.UnitX, Uv = new Vector2( grown.Alongs[i], 0 ), Shade = Math.Clamp( ShadeOf( Vector3.Transform( normal, Rest.Turn ) ) + 0.1f * lit, 0, 1 ),
				Loose = MathF.Pow( Math.Clamp( (far - 30) / 120, 0, 1.15f ), 1.5f ), Gold = grown.Golds[i] < 0 ? -1 : far * HeadScale
			};
		}
		return new Part( StrandMaterial, made, grown.Faces.ToArray() );
	}

	/// <summary>Where the head is, and how it's turned.</summary>
	public readonly record struct Pose( Vector3 At, Quaternion Turn );

	/// <summary>Where the body is, and where its head is over that when nothing's to be seen.</summary>
	static readonly Vector3 body = new( -190, 0, -95 );
	public static readonly Pose Rest = new( new Vector3( 100, 0, 330 ), Quaternion.CreateFromAxisAngle( Vector3.UnitY, 26 * MathF.PI / 180 ) );

	/// <summary>The furthest that it moves its head from there, in metres.</summary>
	public const float MostCraned = 260;

	/// <summary>How far from the middle of its neck any of the head is.</summary>
	public const float HeadSize = 800;

	/// <summary>Where the neck comes into the head.</summary>
	static readonly Vector3 NeckEnd = new( 40, 0, 0 );

	/// <summary>
	/// One of its arms: a net of strands around a line that nothing is drawn of, which part and meet again, with twigs that fork as they go
	/// out from them. Only the line bends, and takes the rest along.
	/// </summary>
	public sealed class Arm
	{
		const int Steps = 40;

		/// <summary>How far along its spine its middle is.</summary>
		const float Bends = 0.36f;

		internal Vector3 Start;
		internal float Way, Turn, Curl, Forward, Length, Phase, Speed, Sway;

		/// <summary>How thick the thinnest of it is, and how much thicker than usual the rest: from afar, less would break up into dots.</summary>
		internal float Least = 1.1f, Stout = 1;

		/// <summary>Whether it goes to the head instead of out, wherever that is.</summary>
		internal bool Holds;

		/// <summary>Whether it goes from the head down through the body and on, behind which it ends.</summary>
		internal bool Spine;
		internal Vector3 Tail;

		/// <summary>Where on the game's cloth of strands each corner is, if it's made of that and not of strands of its own.</summary>
		internal List<Vector2> Uvs;
		public bool Hide => Uvs is not null;

		/// <summary>Whether it has to be bent whenever its head moves.</summary>
		public bool Follows => Holds || Spine;

		/// <summary>Where everything is while the line is straight: along it from 0 to 1, and to its two sides.</summary>
		internal readonly List<Vector3> Places = new();
		internal readonly List<Vector3> Normals = new();
		internal readonly List<float> Alongs = new();
		internal readonly List<float> Shades = new();
		internal readonly List<float> Golds = new();
		internal readonly List<int> Faces = new();

		/// <summary>Threads from one of its arms to another, which go along with both. It's nothing else then.</summary>
		internal List<Link> Links;
		internal readonly record struct Link( Arm First, float At, Arm Second, float To, Vector3 Sag, int From, int Rings, int Sides );
		Vector3[] places;

		public int Corners => Places.Count;
		public IReadOnlyList<int> Indices => Faces;

		/// <summary>How far it reaches, however it moves.</summary>
		public float Reach { get; private set; }

		readonly Vector3[] path = new Vector3[Steps + 1], ahead = new Vector3[Steps + 1], across = new Vector3[Steps + 1], up = new Vector3[Steps + 1];

		void Line( float time, in Pose head, float open )
		{
			float beat = time * Speed + Phase;
			if ( Spine )
			{
				// Down from behind the head, on through the middle, and then it trails off with a wave in it
				var top = head.At + Vector3.Transform( NeckEnd, head.Turn );
				var into = Vector3.Transform( Vector3.Normalize( new Vector3( -1, 0, -0.5f ) ), head.Turn );
				for ( int i = 0; i <= Steps; i++ )
				{
					float t = i / (float)Steps;
					Vector3 at;
					if ( t < Bends )
					{
						float u = t / Bends, v = 1 - u, far = Vector3.Distance( top, Start );
						at = top * (v * v * (1 + 2 * u)) + into * far * (u * v * v) + Start * (u * u * (3 - 2 * u)) - Vector3.Normalize( Tail + new Vector3( 0, 0, -300 ) ) * far * (u * u * v);
					}
					else
					{
						float u = (t - Bends) / (1 - Bends);
						at = Start + (Tail + new Vector3( 0, 0, -300 * (1 - u) )) * u * (0.4f + 0.6f * open);
						at += new Vector3( 0.4f * MathF.Sin( beat - u * 3 + 1 ), MathF.Sin( beat - u * 4 ), 0.3f * MathF.Sin( beat * 1.3f - u * 5 ) ) * u * Sway * 260;
					}
					path[i] = at;
				}
			}
			else if ( Holds )
			{
				// It leaves the body one way and comes into the head from behind, however that's turned, and bends in between
				var end = head.At + Vector3.Transform( NeckEnd, head.Turn );
				float far = Vector3.Distance( Start, end );
				var from = Vector3.Normalize( new Vector3( 0.15f, 0, 1 ) ) * far * 1.25f;
				var to = Vector3.Transform( Vector3.Normalize( new Vector3( 1, 0, 0.35f ) ), head.Turn ) * far * 1.1f;
				for ( int i = 0; i <= Steps; i++ )
				{
					float t = i / (float)Steps, u = 1 - t;
					path[i] = Start * (u * u * (1 + 2 * t)) + from * (t * u * u) + end * (t * t * (3 - 2 * t)) - to * (t * t * u)
						+ new Vector3( MathF.Sin( beat * 0.7f + 1 ), MathF.Sin( beat ), 0 ) * MathF.Sin( t * MathF.PI ) * Sway * 60;
				}
			}
			else
			{
				var at = Start;
				for ( int i = 0; i <= Steps; i++ )
				{
					path[i] = at;
					float t = i / (float)Steps;
					// A wave goes out along it, larger toward its end
					float way = Way + Turn * t + Curl * t * t * t + (1 - open) * MathF.CopySign( 5 * t, Curl ) + Sway * t * (MathF.Sin( beat - t * 3.4f ) + 0.45f * MathF.Sin( beat * 1.7f - t * 6 ));
					float lean = Forward * MathF.Cos( t * 2.6f ) + 0.25f * Sway * MathF.Sin( beat * 0.8f - t * 4 );
					at += new Vector3( MathF.Sin( lean ), MathF.Cos( lean ) * MathF.Cos( way ), MathF.Cos( lean ) * MathF.Sin( way ) ) * (Length / Steps * (0.3f + 0.7f * open));
				}
			}
			var side1 = Vector3.UnitX;
			for ( int i = 0; i <= Steps; i++ )
			{
				ahead[i] = Vector3.Normalize( path[Math.Min( i + 1, Steps )] - path[Math.Max( i - 1, 0 )] );
				across[i] = side1 = Vector3.Normalize( side1 - ahead[i] * Vector3.Dot( side1, ahead[i] ) );
				up[i] = Vector3.Cross( ahead[i], side1 );
			}
		}

		/// <summary>Where each corner is at some time, in seconds. One at a time.</summary>
		/// <param name="open">How far it has come out: at 0 it's rolled up.</param>
		public void Bend( float time, in Pose head, Span<Vector3> corners, float open = 1 )
		{
			if ( Links is not null )
			{
				Hang( time, head, corners, open );
				return;
			}
			Line( time, head, open );
			float narrow = Holds || Spine ? 1 : 0.45f + 0.55f * open;
			places ??= Places.ToArray();
			for ( int i = 0; i < places.Length; i++ )
			{
				ref readonly var its = ref places[i];
				float s = its.X * Steps;
				int at = Math.Clamp( (int)s, 0, Steps - 1 );
				float part = Math.Clamp( s - at, 0, 1 ), beyond = (s - at - part) * Length / Steps;
				corners[i] = path[at] + (path[at + 1] - path[at]) * part + ahead[at] * beyond
					+ (across[at] + (across[at + 1] - across[at]) * part) * its.Y * narrow + (up[at] + (up[at + 1] - up[at]) * part) * its.Z * narrow;
			}
		}

		/// <summary>Only its line, for what hangs on it: that's bent apart from it.</summary>
		internal Arm Copy() => new() { Start = Start, Way = Way, Turn = Turn, Curl = Curl, Forward = Forward, Length = Length, Phase = Phase, Speed = Speed, Sway = Sway, Holds = Holds, Spine = Spine, Tail = Tail };

		Vector3 On( float t )
		{
			float s = Math.Clamp( t, 0, 1 ) * Steps;
			int at = Math.Min( (int)s, Steps - 1 );
			return Vector3.Lerp( path[at], path[at + 1], s - at );
		}

		void Hang( float time, in Pose head, Span<Vector3> corners, float open )
		{
			foreach ( var link in Links )
			{
				link.First.Line( time, head, open );
				link.Second.Line( time, head, open );
				Vector3 a = link.First.On( link.At ), b = link.Second.On( link.To ), sag = link.Sag * (0.8f + 0.2f * MathF.Sin( time * 0.5f + link.At * 40 )) * open;
				var side = Vector3.Normalize( Vector3.Cross( b - a + new Vector3( 0.01f, 0, 0 ), Vector3.UnitX ) );
				var other = Vector3.Normalize( Vector3.Cross( b - a + new Vector3( 0.01f, 0, 0 ), side ) );
				for ( int i = 0; i < link.Rings; i++ )
				{
					float t = i / (link.Rings - 1f);
					var at = Vector3.Lerp( a, b, t ) + sag * MathF.Sin( t * MathF.PI );
					for ( int s = 0; s < link.Sides; s++ )
					{
						int c = link.From + i * link.Sides + s;
						corners[c] = at + side * Places[c].Y + other * Places[c].Z;
					}
				}
			}
		}

		/// <summary>Hangs a thread between two arms.</summary>
		internal void Tie( Arm first, float at, Arm second, float to, Vector3 sag, float thick, bool gold )
		{
			const int rings = 9, sides = 3;
			Span<Vector3> line = stackalloc Vector3[rings];
			Span<float> size = stackalloc float[rings];
			for ( int i = 0; i < rings; i++ )
			{
				float t = i / (rings - 1f);
				(line[i], size[i]) = (new Vector3( i * 12, 0, 0 ), thick * (0.75f + 0.8f * MathF.Pow( MathF.Abs( t * 2 - 1 ), 3 )));
			}
			(Links ??= new()).Add( new( first, at, second, to, sag, Places.Count, rings, sides ) );
			Add( line, size, sides, 0.85f, gold ? 60 + at * first.Length : -1 );
		}


			/// <summary>How much light falls on the neck along it: none where it comes out of the body, nor inside of the head.</summary>
		static float Seen( float t )
		{
			float begins = Math.Clamp( (t + 0.12f) / 0.45f, 0, 1 ), ends = Math.Clamp( (0.97f - t) / 0.22f, 0, 1 );
			return begins * begins * (3 - 2 * begins) * (0.15f + 0.85f * ends);
		}

		/// <summary>What's the same however it's bent.</summary>
		public void Dress( Span<Corner> corners )
		{
			if ( Links is not null )
			{
				for ( int i = 0; i < corners.Length; i++ )
					corners[i] = new Corner { Normal = Normals[i], Along = Vector3.UnitX, Uv = new Vector2( Alongs[i], 0 ), Shade = ShadeOf( Normals[i] ) * Shades[i], Gold = Golds[i] };
				return;
			}
			Line( 0, Rest, 1 );
			for ( int i = 0; i < corners.Length; i++ )
			{
				int at = Math.Clamp( (int)(Places[i].X * Steps + 0.5f), 0, Steps );
				var normal = Vector3.Normalize( ahead[at] * Normals[i].X + across[at] * Normals[i].Y + up[at] * Normals[i].Z );
				if ( Hide )
				{
					// Its picture has the small shadows, so it can do with more
					corners[i] = new Corner { Normal = normal, Along = ahead[at], Uv = Uvs[i], Gold = -1, Shade = Math.Clamp( (0.27f + ShadeOf( normal ) * 1.15f) * Shades[i], 0, 1 ) };
					continue;
				}
				corners[i] = new Corner { Normal = normal, Along = ahead[at], Uv = new Vector2( Alongs[i], 0 ), Gold = Golds[i] < 0 ? -1 : MathF.Max( Places[i].X, 0 ) * Length, Shade = Holds ? (ShadeOf( normal ) * 0.95f + 0.13f) * Seen( Places[i].X ) : ShadeOf( normal ) * Shades[i] * MathF.Min( 0.38f + MathF.Max( Places[i].X, 0 ) * Length / 300, 1 ) };
			}
		}

		/// <summary>Puts one of the game's own shapes on it.</summary>
		/// <param name="wide">How much wider it is than in the game.</param>
		/// <param name="around">How far it's turned around itself.</param>
		internal void Clothe( ApexHide.Limb limb, float wide, float around, float shade, bool mirrored = false )
		{
			Uvs ??= new();
			int first = Places.Count;
			var (sin, cos) = MathF.SinCos( around );
			Vector3 Turned( Vector3 x )
			{
				float y = mirrored ? -x.Y : x.Y;
				return new( x.X, y * cos - x.Z * sin, y * sin + x.Z * cos );
			}
			for ( int i = 0; i < limb.Places.Length; i++ )
			{
				Places.Add( Turned( limb.Places[i] ) * new Vector3( 1, Length * wide, Length * wide ) );
				Normals.Add( Turned( limb.Normals[i] ) );
				Uvs.Add( limb.Uvs[i] + new Vector2( 0, Phase ) );
				Alongs.Add( 0 );
				Shades.Add( shade );
				Golds.Add( -1 );
			}
			foreach ( int index in limb.Indices )
				Faces.Add( first + index );
		}

		/// <summary>Adds a strand through some points, along the line and to its sides in metres, that's as thick as it's told at each.</summary>
		internal void Add( ReadOnlySpan<Vector3> line, ReadOnlySpan<float> thick, int sides, float shade, float gold = -1 )
		{
			int first = Places.Count, rings = line.Length;
			var side = MathF.Abs( Vector3.Normalize( line[1] - line[0] ).Y ) < 0.8f ? Vector3.UnitY : Vector3.UnitZ;
			float gone = Phase * 40;
			for ( int i = 0; i < rings; i++ )
			{
				var to = line[Math.Min( i + 1, rings - 1 )] - line[Math.Max( i - 1, 0 )];
				to = to.LengthSquared() > 1e-6f ? Vector3.Normalize( to ) : Vector3.UnitX;
				side = Vector3.Normalize( side - to * Vector3.Dot( side, to ) );
				var other = Vector3.Cross( to, side );
				if ( i > 0 )
					gone += Vector3.Distance( line[i], line[i - 1] );
				float wide = MathF.Max( thick[i] * Stout, i == rings - 1 && !Holds ? Least * 0.5f : Least );
				for ( int s = 0; s < sides; s++ )
				{
					float around = s * MathF.Tau / sides;
					var normal = side * MathF.Cos( around ) + other * MathF.Sin( around );
					var place = line[i] + normal * wide;
					Places.Add( new Vector3( place.X / Length, place.Y, place.Z ) );
					Normals.Add( normal );
					Alongs.Add( gone / 90 );
					Shades.Add( shade );
					Golds.Add( gold < 0 ? -1 : gold + (gone - Phase * 40) );
				}
			}
			for ( int i = 0; i + 1 < rings; i++ )
			{
				for ( int s = 0; s < sides; s++ )
				{
					int a = first + i * sides + s, b = first + i * sides + (s + 1) % sides, c = a + sides, d = b + sides;
					Faces.AddRange( new[] { a, b, c, b, d, c } );
				}
			}
		}

		internal void Measure()
		{
			if ( Links is not null )
			{
				Reach = Links.Max( x => MathF.Max( x.First.Start.Length() + x.First.Length, x.Second.Start.Length() + x.Second.Length ) + x.Sag.Length() );
				return;
			}
			float wide = 0;
			foreach ( var place in Places )
				wide = MathF.Max( wide, MathF.Sqrt( place.Y * place.Y + place.Z * place.Z ) + MathF.Max( place.X - 1, 0 ) * Length );
			Reach = Start.Length() + Length + wide + (Holds || Spine ? MostCraned * 2 : 0) + Tail.Length();
		}
	}

	/// <summary>Grows an arm's strands and twigs.</summary>
	/// <param name="count">How many strands there are to it.</param>
	/// <param name="wide">How far they are from its middle where it begins, in metres.</param>
	/// <param name="twigs">How many twigs go out from it, and how often these fork.</param>
	/// <param name="golden">How many more there are of gold.</param>
	static void Weave( Arm arm, Random random, int count, float wide, float thick, int rings, int twigs, int forks, int golden = 0 )
	{
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		bool held = arm.Holds;
		float turns = Between( 0.3f, 1.1f ) * (random.Next( 2 ) == 0 ? 1 : -1), meets = arm.Length / (wide * Between( 3.6f, 5.2f ) + 25), begins = Between( 0, MathF.Tau );
		float Envelope( float t ) => held ? wide * (0.72f + 0.75f * MathF.Pow( 1 - t, 2.5f )) : wide * (0.16f + 0.84f * MathF.Pow( MathF.Max( 1 - t, 0 ), 0.8f ) + 0.5f * MathF.Exp( -t * 9 ));

		var ends = new float[count];
		var shifts = new float[count * 3];
		for ( int i = 0; i < count; i++ )
			ends[i] = held ? 1 : i == 0 ? 1 : Between( 0.66f, 1 );
		for ( int i = 0; i < shifts.Length; i++ )
			shifts[i] = Between( 0, MathF.Tau );

		// Each is now nearer the one before it and now the one after it, and meets them there
		float Swing( int k, float t ) => MathF.Sin( t * meets * MathF.Tau * 0.5f + begins + 0.7f * MathF.Sin( t * 9 + shifts[k / 2 * 3] ) ) * (k % 2 == 0 ? 1 : -1);
		Vector3 On( int k, float t )
		{
			float around = begins + MathF.Tau * k / count + turns * t * MathF.Tau * 0.5f + Swing( k, t ) * MathF.PI / Math.Max( count, 2 ) * 1.02f;
			float off = Envelope( t ) * (0.74f + (held ? 0.12f : 0.27f) * MathF.Sin( t * 15 + shifts[k * 3 + 1] ) + (held ? 0 : 0.17f) * MathF.Sin( t * 37 + shifts[k * 3 + 2] ));
			if ( !held )
				off *= 1 + 1.2f * MathF.Pow( Math.Clamp( (t - ends[k] + 0.16f) / 0.16f, 0, 1 ), 2 );
			return new Vector3( t * arm.Length, MathF.Cos( around ) * off, MathF.Sin( around ) * off );
		}
		float Thick( int k, float t )
		{
			float swing = MathF.Abs( Swing( k, t ) ), left = held ? 1 : MathF.Pow( MathF.Max( 1 - t / ends[k], 0 ), 0.55f );
			return thick * left * (0.5f + 0.85f * MathF.Pow( swing, 6 ) + 0.16f * MathF.Sin( t * 41 + shifts[k * 3 + 2] )) * (0.4f + 0.6f * (held ? 1 : 1 - t));
		}

		Span<Vector3> line = stackalloc Vector3[64];
		Span<float> size = stackalloc float[64];
		for ( int k = 0; k < count; k++ )
		{
			for ( int i = 0; i < rings; i++ )
			{
				float t = ends[k] * i / (rings - 1);
				line[i] = On( k, t );
				size[i] = i == rings - 1 && !held ? 0.05f : MathF.Max( Thick( k, t ), 0.35f );
			}
			arm.Add( line[..rings], size[..rings], thick > 5 ? 5 : thick > 2.4f ? 4 : 3, 1 );
		}

		// Golden ones go along inside of it, and come out between the others here and there
		for ( int k = 0; k < golden; k++ )
		{
			float from = Between( 0, 0.12f ), to = held ? 1 : Between( 0.45f, 0.95f ), start = Between( 0, MathF.Tau ), goes = Between( 1.5f, 4 ), slow = Between( 7, 13 );
			for ( int i = 0; i < rings; i++ )
			{
				float u = i / (rings - 1f), t = from + (to - from) * u, around = start + goes * t * MathF.Tau * 0.5f + 0.6f * MathF.Sin( t * slow + start );
				float off = Envelope( t ) * (0.72f + 0.42f * MathF.Sin( t * slow * 1.7f + start * 3 ));
				line[i] = new Vector3( t * arm.Length, MathF.Cos( around ) * off, MathF.Sin( around ) * off );
				// With knots on it
				size[i] = MathF.Max( thick * 0.5f, 1.7f ) * (0.75f + 0.75f * MathF.Pow( MathF.Abs( MathF.Sin( t * arm.Length * 0.021f + start ) ), 8 )) * (held ? 1 : MathF.Pow( MathF.Max( 1 - u, 0.01f ), 0.4f ));
			}
			arm.Add( line[..rings], size[..rings], 4, 1, from * arm.Length );
		}

		// Threads from one to the next, where they're apart
		int threads = count > 2 ? (int)(meets * count * 0.6f) : 0;
		for ( int i = 0; i < threads; i++ )
		{
			int from = random.Next( count ), to = (from + (count > 4 && random.Next( 4 ) == 0 ? 2 : 1)) % count;
			float t = Between( 0, 0.85f ) * MathF.Min( ends[from], ends[to] ), then = MathF.Min( t + Between( -40, 60 ) / arm.Length, ends[to] );
			var a = On( from, t );
			var b = On( to, MathF.Max( then, 0 ) );
			var sag = new Vector3( Between( -9, 9 ), a.Y + b.Y, a.Z + b.Z ) * Between( -0.12f, 0.1f );
			const int along = 6;
			for ( int j = 0; j < along; j++ )
			{
				float u = j / (along - 1f), middle = MathF.Sin( u * MathF.PI );
				line[j] = Vector3.Lerp( a, b, u ) + sag * middle;
				size[j] = thick * Between( 0.14f, 0.34f ) * (1.5f - middle) * (1.1f - t);
				size[j] = MathF.Max( size[j], 0.4f );
			}
			arm.Add( line[..along], size[..along], 3, 0.8f );
		}

		for ( int i = 0; i < twigs; i++ )
		{
			int k = random.Next( count );
			float t = (0.04f + 0.96f * MathF.Pow( (i + random.NextSingle()) / twigs, 0.85f )) * ends[k] * 0.97f;
			var at = On( k, t );
			var off = Vector3.Normalize( new Vector3( 0, at.Y, at.Z ) );
			var about = new Vector3( 0, -off.Z, off.Y ) * Between( -0.9f, 0.9f );
			Fork( at, Vector3.Normalize( off + about + Vector3.UnitX * Between( 1.1f, 3.2f ) ), 34 + Envelope( t ) * Between( 1.4f, 3.6f ), MathF.Max( Thick( k, t ) * 0.65f, thick * 0.2f ), forks );
		}

		void Fork( Vector3 at, Vector3 way, float length, float begin, int more )
		{
			int along = more > 1 ? 6 : more > 0 ? 5 : 4;
			Span<Vector3> points = stackalloc Vector3[7];
			Span<float> sizes = stackalloc float[7];
			Span<Vector3> ways = stackalloc Vector3[7];
			// It bends one way as it goes, and shakes
			var bend = new Vector3( Between( -0.1f, 0.5f ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.16f;
			for ( int j = 0; j < along; j++ )
			{
				float u = j / (along - 1f);
				(points[j], ways[j], sizes[j]) = (at, way, j == along - 1 ? 0.05f : MathF.Max( begin * (1 - 0.75f * u), 0.65f ));
				at += way * length / (along - 1);
				way = Vector3.Normalize( way + bend + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.13f );
			}
			arm.Add( points[..along], sizes[..along], 3, 0.92f );
			if ( more <= 0 )
				return;
			int splits = more > 1 ? random.Next( 2, 4 ) : 2;
			for ( int j = 0; j < splits; j++ )
			{
				int from = Math.Clamp( 1 + j * (along - 2) / splits + random.Next( 2 ), 1, along - 2 );
				var aside = new Vector3( Between( -0.6f, 0.9f ), Between( -1, 1 ), Between( -1, 1 ) );
				aside = Vector3.Normalize( aside - ways[from] * Vector3.Dot( aside, ways[from] ) + new Vector3( 1e-4f, 0, 0 ) );
				Fork( points[from], Vector3.Normalize( ways[from] + aside * Between( 0.3f, 0.75f ) ), length * Between( 0.38f, 0.7f ), sizes[from] * 0.75f, more - 1 );
			}
		}
	}

	const int LargeArms = 26, MiddleArms = 26, ThinArms = 60, Webs = 150;

	/// <summary>How many of the game's own there are: whole ones, and single strands of those.</summary>
	const int HugeArms = 13, SingleArms = 26;

	static byte ToByte( float x ) => (byte)(Math.Clamp( x, 0, 1 ) * 255 + 0.5f);

	static Pixels Paint( int width, int height, Func<float, float, Vector3> color )
	{
		var result = new Pixels( width, height );
		for ( int i = 0; i < width * height; i++ )
		{
			var its = color( (i % width + 0.5f) / width, (i / width + 0.5f) / height );
			(result.Data[i * 4], result.Data[i * 4 + 1], result.Data[i * 4 + 2], result.Data[i * 4 + 3]) = (ToByte( its.X ), ToByte( its.Y ), ToByte( its.Z ), 255);
		}
		return result;
	}

	/// <summary>
	/// What its strands look like: black as coral, with a cold light on what catches it, and those of gold, which shine by themselves. Along a
	/// strand goes from left to right, over and over. The upper half is the black ones', from what's in the dark at the top to what catches the light in
	/// the middle, and back again, and the lower half is the same for the golden. If they ended there, their dark ends would run into their bright
	/// ones when they're seen from afar.
	/// </summary>
	public static Pixels Skin() => Paint( 256, 512, ( u, v ) =>
	{
		bool gold = v >= 0.5f;
		v = ThereAndBack( v * 2 % 1 );
		float a = u * MathF.Tau;
		float knots = 0.5f + 0.2f * MathF.Sin( a * 3 + 1 ) + 0.17f * MathF.Sin( a * 7 + 2 ) + 0.13f * MathF.Sin( a * 13 + v * 5 );
		return gold ? Golden( v * (0.8f + 0.4f * knots) ) : Lit( v, 0.55f + 0.6f * knots );
	} );

	static Vector3 Golden( float v )
	{
		var dull = new Vector3( 0.20f, 0.085f, 0.012f );
		var bright = new Vector3( 1.0f, 0.60f, 0.12f );
		var white = new Vector3( 1.0f, 0.95f, 0.72f );
		return v < 0.6f ? Vector3.Lerp( dull, bright, MathF.Pow( v / 0.6f, 1.2f ) ) : Vector3.Lerp( bright, white, MathF.Min( (v - 0.6f) / 0.4f, 1 ) );
	}

	/// <summary>
	/// That picture's sizes, largest first. There are only as many as keep what's golden apart from the rest, or all of it would look like copper from
	/// afar. The smallest has no knots, which would only be noise there.
	/// </summary>
	public static List<Pixels> SkinSizes( Pixels skin )
	{
		var sizes = new List<Pixels> { skin };
		while ( sizes[^1].Height > 64 )
			sizes.Add( sizes[^1].Halved() );
		var least = sizes[^1];
		for ( int y = 0; y < least.Height; y++ )
		{
			for ( int c = 0; c < 3; c++ )
			{
				int sum = 0;
				for ( int x = 0; x < least.Width; x++ )
					sum += least.Data[(y * least.Width + x) * 4 + c];
				for ( int x = 0; x < least.Width; x++ )
					least.Data[(y * least.Width + x) * 4 + c] = (byte)(sum / least.Width);
			}
		}
		return sizes;
	}

	/// <summary>Where the light that a strand has is in that picture, from its top.</summary>
	public static float OnSkin( float shade, bool gold = false ) => (gold ? 0.5f : 0) + Math.Clamp( shade, 0.004f, 1 ) * 0.25f;

	/// <summary>How brightly a golden strand shines at some place along it: light runs out along all of them, over and over.</summary>
	/// <param name="flash">How much brighter than usual all of it is, up to 1.</param>
	public static float Glimmer( float along, float time, float flash )
	{
		float beat = 0.5f + 0.5f * MathF.Sin( along * 0.016f - time * 1.5f );
		return Math.Clamp( 0.34f + 0.10f * MathF.Sin( along * 0.05f + time * 0.4f ) + 0.32f * beat * beat * beat * beat + flash, 0.02f, 1 );
	}

	/// <summary>The same light on its head, whose strands are cut out of what it's drawn on, from top to middle. From left to middle its eyes' light is added.</summary>
	public static Pixels Light() => Paint( 128, 256, ( u, v ) =>
	{
		(u, v) = (ThereAndBack( u ), ThereAndBack( v ));
		return Lit( v, 1.1f ) + new Vector3( 0.95f, 0.50f, 0.16f ) * (MathF.Pow( u, 1.2f ) * (0.35f + 0.65f * v));
	} );

	static float ThereAndBack( float x ) => 1 - MathF.Abs( 1 - x * 2 );

	static Vector3 Lit( float v, float more )
	{
		var dark = new Vector3( 0.026f, 0.026f, 0.036f );
		var light = new Vector3( 0.70f, 0.77f, 0.92f );
		return dark + (light - dark) * MathF.Pow( v, 1.25f ) * more;
	}

	/// <summary>
	/// The strands that a part of the head is cut out of: how much there is of them is in the last channel, half being where they end, and
	/// how much light they catch in the others. The game has all of it cut out like this. Null if it isn't there.
	/// </summary>
	public static Pixels Strands( DdsFile file, float test )
	{
		if ( file is not { Format: DdsFile.Packing.Bc3 } )
			return null;
		var there = Pixels.Alpha( file.Mips[0] );
		int width = file.Mips[0].Width, height = file.Mips[0].Height;
		// It's grainy, for the game to smooth from one frame to the next
		float[] Smooth( float[] from, int far )
		{
			var half = new float[from.Length];
			var all = new float[from.Length];
			for ( int i = 0; i < from.Length; i++ )
			{
				for ( int d = -far; d <= far; d++ )
					half[i] += from[i / width * width + (i % width + d + width) % width] / (far * 2 + 1);
			}
			for ( int i = 0; i < from.Length; i++ )
			{
				for ( int d = -far; d <= far; d++ )
					all[i] += half[(i / width + d + height) % height * width + i % width] / (far * 2 + 1);
			}
			return all;
		}
		var even = Smooth( there, 1 );
		var high = Smooth( there, 3 );
		var result = new Pixels( width, height );
		for ( int i = 0; i < even.Length; i++ )
		{
			int x = i % width, y = i / width;
			// They're round, and lit from one side
			float slope = high[y * width + (x + 2) % width] - high[y * width + (x + width - 2) % width] + high[(y + 2) % height * width + x] - high[(y + height - 2) % height * width + x];
			byte light = ToByte( 0.62f + slope * 1.1f );
			(result.Data[i * 4], result.Data[i * 4 + 1], result.Data[i * 4 + 2], result.Data[i * 4 + 3]) = (light, light, light, ToByte( (even[i] - test) * 3 + 0.5f ));
		}
		return result;
	}

	/// <summary>Every size of a picture that's cut out, largest first: as much of it is there from afar as from close by.</summary>
	public static List<Pixels> Sizes( Pixels pixels )
	{
		static float There( Pixels of, float more )
		{
			int count = 0;
			for ( int i = 3; i < of.Data.Length; i += 4 )
				count += of.Data[i] * more >= 127.5f ? 1 : 0;
			return count * 4f / of.Data.Length;
		}
		var result = new List<Pixels> { pixels };
		while ( result[^1].Width > 1 || result[^1].Height > 1 )
			result.Add( result[^1].Halved() );
		float wanted = There( pixels, 1 );
		foreach ( var size in result.Skip( 1 ) )
		{
			float least = 0.25f, most = 8;
			for ( int i = 0; i < 10; i++ )
			{
				float middle = (least + most) / 2;
				if ( There( size, middle ) < wanted )
					least = middle;
				else
					most = middle;
			}
			for ( int i = 3; i < size.Data.Length; i += 4 )
				size.Data[i] = (byte)MathF.Min( size.Data[i] * most, 255 );
		}
		return result;
	}

	/// <summary>A haze behind it, too faint to see but for what's black in front of it.</summary>
	public static Pixels Haze()
	{
		var random = new Random( 3 );
		return Paint( 256, 256, ( u, v ) =>
		{
			float x = u * 2 - 1, y = v * 2 - 1, off = MathF.Sqrt( x * x + y * y ), way = MathF.Atan2( y, x );
			float clouds = 1 + 0.16f * MathF.Sin( way * 3 + off * 7 ) + 0.12f * MathF.Sin( way * 5 - off * 11 + 2 ) + 0.09f * MathF.Sin( x * 13 + 1 ) * MathF.Sin( y * 11 );
			float there = MathF.Pow( MathF.Max( 1 - off * (1.02f + 0.06f * MathF.Sin( way * 4 + 1 )), 0 ), 1.2f ) * clouds;
			// The grain keeps it from showing steps
			return new Vector3( 0.105f, 0.15f, 0.19f ) * there + new Vector3( (random.NextSingle() - 0.5f) / 170 * MathF.Min( there * 9, 1 ) );
		} );
	}

	public static Pixels Eye() => Paint( 16, 16, ( u, v ) => new Vector3( 1, 0.83f, 0.5f ) );

	/// <summary>What an eye's light looks like from afar.</summary>
	public static Pixels Glow() => Paint( 128, 128, ( u, v ) =>
	{
		float x = u * 2 - 1, y = v * 2 - 1, off = MathF.Sqrt( x * x + y * y ), wide = MathF.Sqrt( x * x * 0.35f + y * y * 5 );
		float fades = Math.Clamp( (1 - off) * 2.5f, 0, 1 );
		return new Vector3( 1, 0.62f, 0.22f ) * (0.42f * MathF.Exp( -off * 6 ) + 0.3f * MathF.Exp( -wide * 6 )) * fades;
	} );

	/// <summary>The light of all of its gold at once.</summary>
	public static Pixels Burst() => Paint( 256, 256, ( u, v ) =>
	{
		float x = u * 2 - 1, y = v * 2 - 1, off = MathF.Sqrt( x * x + y * y ), way = MathF.Atan2( y, x );
		float rays = 0.75f + 0.25f * MathF.Sin( way * 9 + 1 ) * MathF.Sin( way * 5 + 2 );
		return new Vector3( 1, 0.60f, 0.16f ) * (0.75f * MathF.Exp( -off * 4.5f * (1.4f - 0.4f * rays) )) * Math.Clamp( (1 - off) * 2, 0, 1 );
	} );

	/// <summary>Grows a body.</summary>
	/// <param name="limbs">The game's own arms and trunk, which it's made of. Without them it's of strands only.</param>
	/// <param name="stout">How much thicker than usual all of it is, for one that's seen small.</param>
	public static List<Arm> Grow( int seed, ApexHide.Limbs limbs, float stout = 1 )
	{
		var random = new Random( seed );
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		var core = body + new Vector3( 0, Between( -25, 25 ), 0 );
		var arms = new List<Arm>();
		// Most of them go around the same way
		int whirl = random.Next( 2 ) == 0 ? 1 : -1;

		Arm Make( float way, float length, float off )
		{
			float calm = Between( 0.7f, 1.3f );
			var arm = new Arm
			{
				Start = core + new Vector3( Between( -70, 30 ), MathF.Cos( way ) * off, MathF.Sin( way ) * off ),
				Way = way, Turn = Between( -0.4f, 1.0f ) * whirl, Curl = Between( 0.5f, 2.9f ) * (random.Next( 5 ) == 0 ? -whirl : whirl), Forward = Between( -0.55f, 0.42f ),
				Length = length, Phase = Between( 0, MathF.Tau ), Speed = 0.32f / calm, Sway = 0.34f * calm, Least = 1.1f * stout, Stout = MathF.Sqrt( stout )
			};
			arms.Add( arm );
			return arm;
		}
		// The same way as another, to go along with it
		Arm Beside( Arm other )
		{
			var arm = other.Copy();
			(arm.Least, arm.Stout) = (1.1f * stout, MathF.Sqrt( stout ));
			arms.Add( arm );
			return arm;
		}
		// Those that go up are shorter than those to its sides, and so are those that go down even more, or the ground would cut them off
		float Longest( float way ) => MathF.Sin( way ) < 0 ? 0.42f + 0.58f * MathF.Pow( MathF.Abs( MathF.Cos( way ) ), 2 ) : 0.62f + 0.38f * MathF.Abs( MathF.Cos( way ) );

		float begins = Between( 0, MathF.Tau );
		int large = limbs is null ? LargeArms : HugeArms, middle = limbs is null ? MiddleArms : SingleArms;
		for ( int i = 0; i < large; i++ )
		{
			float way = begins + MathF.Tau * (i + Between( -0.35f, 0.35f )) / large, wide = Between( 34, 62 );
			var arm = Make( way, Between( 620, 1080 ) * Longest( way ), Between( 20, 95 ) );
			if ( limbs is null )
			{
				Weave( arm, random, random.Next( 9, 14 ), wide, wide * Between( 0.045f, 0.075f ), 54, 11, 1, i % 3 == 0 ? 2 : 1 );
				continue;
			}
			arm.Clothe( limbs.Arm, Between( 0.72f, 0.95f ) * stout, Between( 0, MathF.Tau ), 1, i % 2 == 0 );
			// Gold winds around it, with a few twigs
			Weave( Beside( arm ), random, 2, arm.Length * 0.07f, 1.9f, 54, 9, 1, 2 );
		}
		for ( int i = 0; i < middle; i++ )
		{
			float way = Between( 0, MathF.Tau ), wide = Between( 14, 27 );
			var arm = Make( way, Between( 420, 900 ) * Longest( way ), Between( 10, 100 ) );
			if ( limbs is null )
			{
				Weave( arm, random, random.Next( 5, 8 ), wide, wide * Between( 0.07f, 0.12f ), 46, 7, 1, i % 4 == 0 ? 1 : 0 );
				continue;
			}
			arm.Clothe( limbs.Strands[random.Next( limbs.Strands.Length )], Between( 0.7f, 1.05f ) * stout, Between( 0, MathF.Tau ), 0.9f, i % 2 == 0 );
			if ( i % 3 == 0 )
				Weave( Beside( arm ), random, 1, arm.Length * 0.035f, 1.4f, 46, 6, 1, 1 );
		}
		for ( int i = 0; i < (limbs is null ? ThinArms : ThinArms / 2); i++ )
		{
			float way = Between( 0, MathF.Tau );
			Weave( Make( way, Between( 350, 1000 ) * Longest( way ), Between( 10, 100 ) ), random, random.Next( 1, 4 ), Between( 5, 14 ), Between( 1.3f, 2.4f ), 40, 4, 1 );
		}
		var hung = arms.Where( x => !x.Holds ).ToArray();
		// Its neck: a braid, with more strands around it, and spines
		Arm Neck()
		{
			var neck = new Arm { Holds = true, Start = core + new Vector3( 30, 0, -80 ), Phase = Between( 0, 6 ), Speed = 0.35f, Sway = 0.25f, Least = 1.1f * stout, Stout = MathF.Sqrt( stout ) };
			neck.Length = Vector3.Distance( neck.Start, Rest.At ) * 1.1f;
			arms.Add( neck );
			return neck;
		}
		if ( limbs is null )
		{
			Weave( Neck(), random, 7, 34, 10, 40, 0, 1 );
			Weave( Neck(), random, 20, 74, 5.5f, 40, 22, 1, 4 );
		}
		else
		{
			// And its trunk, which is what swam here
			var spine = new Arm { Spine = true, Start = core, Tail = new Vector3( Between( -420, -260 ), Between( 130, 330 ) * whirl, -330 ), Phase = Between( 0, 6 ), Speed = 0.35f, Sway = 0.3f, Length = 1150 };
			spine.Clothe( limbs.Trunk, 0.62f, Between( 0, MathF.Tau ), 0.95f );
			arms.Add( spine );
			Weave( Neck(), random, 6, 84, 3.2f, 40, 16, 1, 4 );
		}

		// Webs between those that are next to each other, most of them near the middle
		var web = new Arm { Phase = Between( 0, 6 ), Least = 0.9f * stout, Stout = MathF.Sqrt( stout ), Length = 1 };
		float Apart( Arm a, Arm b ) => MathF.Abs( MathF.IEEERemainder( a.Way - b.Way, MathF.Tau ) );
		var copies = hung.ToDictionary( x => x, x => x.Copy() );
		var thick = limbs is null ? hung.Take( large + middle ).ToArray() : hung.Where( x => x.Hide ).ToArray();
		for ( int i = 0; i < Webs; i++ )
		{
			var first = thick[random.Next( thick.Length )];
			var second = hung.Where( x => x != first ).OrderBy( x => Apart( first, x ) + MathF.Abs( x.Forward - first.Forward ) * 0.5f ).ElementAt( random.Next( 6 ) );
			float at = 0.06f + 0.5f * MathF.Pow( random.NextSingle(), 1.3f ), to = Math.Clamp( at * first.Length / second.Length + Between( -0.08f, 0.12f ), 0.04f, 0.8f );
			web.Tie( copies[first], at, copies[second], to, new Vector3( Between( -40, 40 ), Between( -30, 30 ), Between( -55, 15 ) ) * (0.4f + at), Between( 1, 2.2f ), at < 0.26f && i % 3 == 0 );
		}
		arms.Add( web );

		foreach ( var arm in arms )
			arm.Measure();
		return arms;
	}
}
