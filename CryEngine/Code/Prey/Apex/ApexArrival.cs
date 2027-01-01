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
/// How an Apex comes. As the game shows it in the Arboretum, the sky opens, and out of it comes a far one that swims toward whoever looks: the
/// game has recorded that, and this goes by it. Then its arms reach around them (<see cref="ApexReach"/>), and it pulls itself up close by,
/// to look at them. Its gold lights up, and at last it takes its arms back in while it draws away to where it stays.
/// All of it is in metres around whoever looks, with X away from where it comes from, Y to their right as they look there, and Z up.
/// </summary>
internal sealed class ApexArrival
{
	public const string Archive = "GameSDK/GeomCaches.pak", File = "Objects/Cutscenes/ApexArrival/apex_arrival_apex_tentacles.cax";

	/// <summary>The game's scene, in seconds. It has that much before anything is to be seen, which is left out.</summary>
	const float Skipped = 4.6f;
	public const float Opens = 0, Tone = 8.15f - Skipped, Comes = 8.32f - Skipped, Rushes = 15.5f - Skipped, Lights = 24.4f - Skipped, Brightest = 25.2f - Skipped, Lit = 28f - Skipped;

	/// <summary>And what the game doesn't have: when its arms come and are all around, its body comes up and has, and when it lets go, has its arms back and is where it stays.</summary>
	public const float Reaches = 7.4f, Around = 17.5f, Rises = 11.2f, Risen = 18.6f, LetsGo = 27, TakenIn = 35, Over = 36.5f;

	/// <summary>How far off it is while it's close, in metres. It stays more than twice as far off, and higher up.</summary>
	const float Near = 640;

	/// <summary>Where one looks from in the game's recording, from the middle of the dome.</summary>
	static readonly Vector3 viewer = new( 0, 5, 4 );

	readonly ShapeRecording recording;
	readonly ShapeRecording.Shape swimmer;
	readonly Vector3[] places, normals;

	public int Corners { get; }
	public int[] Indices { get; }

	/// <summary>Where on its cloth of strands each corner is.</summary>
	public Vector2[] Uvs { get; }

	static Vector3 FromGame( Vector3 at ) => new( at.X + viewer.X, viewer.Y - at.Z, at.Y - viewer.Z );

	/// <summary>Its arms, which are apart from the one that swims here.</summary>
	public ApexReach Reach { get; }

	/// <param name="recording">What the game has recorded.</param>
	/// <param name="seed">What its arms are grown from.</param>
	public ApexArrival( ShapeRecording recording, ApexHide.Limbs limbs, int seed )
	{
		this.recording = recording;
		swimmer = recording.Shapes[0];
		Corners = swimmer.Corners;
		(places, normals) = (new Vector3[Corners], new Vector3[Corners]);
		(Indices, Uvs) = (swimmer.Indices, Array.ConvertAll( swimmer.Uvs, x => x * 2 ));
		Reach = new( limbs, seed );
		reachNormals = new Vector3[Reach.Corners];
	}

	readonly Vector3[] reachNormals;

	static float Smooth( float x )
	{
		x = Math.Clamp( x, 0, 1 );
		return x * x * (3 - 2 * x);
	}

	/// <summary>How bright its gold is over usual, some time after it began to come.</summary>
	public static float Flash( float time ) => time < Brightest ? 0.75f * Smooth( (time - Lights) / (Brightest - Lights) ) : 0.75f * MathF.Pow( MathF.Max( 1 - (time - Brightest) / (Lit - Brightest), 0 ), 1.6f );

	/// <summary>How far it has drawn back from close by to where it stays, up to 1.</summary>
	public static float Back( float time ) => Smooth( (time - LetsGo - 1) / (Over - LetsGo - 1.3f) );

	/// <summary>How far its body's own arms have come out, up to 1. It has them close to itself until it draws back.</summary>
	public static float Out( float time ) => 0.12f + 0.28f * Smooth( (time - Rises - 2) / (Risen + 1 - Rises - 2) ) + 0.6f * Back( time );

	/// <summary>How closely it looks at whoever's there, up to 1.</summary>
	public static float Inspects( float time ) => Smooth( (time - Risen + 3) / 4 ) * (1 - Smooth( (time - LetsGo) / 4.5f ));

	/// <summary>
	/// Where the middle of its body is at some times. It comes up out of the deep in a bow, from the side that the one that swam here went to, goes a
	/// little too far and settles close by. Then it turns off to a side, and comes around to where it stays.
	/// </summary>
	static readonly (float Time, Vector3 At)[] way =
	{
		(Rises, new( -960, 820, -1850 )), (13.6f, new( -1040, 660, -820 )), (15.4f, new( -880, 210, -190 )), (17, new( -740, -120, 40 )), (Risen + 0.2f, new( -665, -100, 8 )), (21.4f, new( -Near, 0, -22 )),
		(LetsGo + 0.2f, new( -Near, 0, -22 )), (28.6f, new( -765, 125, 40 )), (30, new( -980, 260, 235 )), (31.6f, new( -1215, 165, 520 )), (Settled, new( -1258, 0, 614 )),
	};

	/// <summary>When it's where it stays. What trails behind it is there a while later.</summary>
	const float Settled = 33.35f;

	/// <summary>Where the middle of its body is. It's never quite still before it's there.</summary>
	public static Vector3 Body( float time )
	{
		if ( time >= Settled )
			return way[^1].At;
		float t = MathF.Max( time, way[0].Time );
		int i = 0;
		while ( t > way[i + 1].Time )
			i++;
		// How fast it goes at each of them is up to those before and after that
		static Vector3 Goes( int at ) => at == 0 ? (way[1].At - way[0].At) / (way[1].Time - way[0].Time) : at == way.Length - 1 ? default : Vector3.Lerp(
			(way[at].At - way[at - 1].At) / (way[at].Time - way[at - 1].Time), (way[at + 1].At - way[at].At) / (way[at + 1].Time - way[at].Time),
			(way[at].Time - way[at - 1].Time) / (way[at + 1].Time - way[at - 1].Time) );
		float takes = way[i + 1].Time - way[i].Time, x = (t - way[i].Time) / takes, y = x * x, z = y * x;
		var at = way[i].At * (2 * z - 3 * y + 1) + Goes( i ) * (takes * (z - 2 * y + x)) + way[i + 1].At * (3 * y - 2 * z) + Goes( i + 1 ) * (takes * (z - y));
		// Each beat takes it on a little
		float drifts = Smooth( (time - Rises) / 2 ) * (1 - Smooth( (time - Settled + 2.5f) / 2.5f )), beat = Beat( time );
		return at + new Vector3( 12 * MathF.Sin( beat * 2 + 1 ), 34 * MathF.Sin( beat ), 17 * MathF.Sin( beat * 2 ) ) * drifts;
	}

	/// <summary>How strongly it swims, up to 1.</summary>
	public static float Swims( float time ) => time >= Over ? 0 : (0.42f + 0.58f * (1 - Smooth( (time - Risen + 1.5f) / 3 ) + Smooth( (time - LetsGo) / 1.6f ))) * (1 - Smooth( (time - Settled + 1.6f) / (Over - Settled + 1.6f) ));

	/// <summary>How far on its waves are. They go faster while it goes somewhere.</summary>
	public static float Beat( float time ) => MathF.Tau * (0.2f * time + 1.3f * Smooth( (time - Rises) / (Risen - Rises + 1) ) + 0.9f * Smooth( (time - LetsGo) / (Settled - LetsGo) ));

	/// <summary>How it's turned: it leans into where it goes, as something does that swims.</summary>
	public static Quaternion Turned( float time )
	{
		const float around = 0.8f, right = MathF.PI / 180;
		if ( time >= Settled + around )
			return Quaternion.Identity;
		var goes = (Body( time + around ) - Body( time - around )) / (around * 2);
		static float Most( float x, float most ) => x / MathF.Sqrt( 1 + x * x ) * most;
		float leans = Most( goes.Y / 210, 30 ), turns = Most( goes.Y / 260, 22 ), bows = Most( goes.X / 260, 13 );
		return Quaternion.Normalize( Quaternion.CreateFromAxisAngle( Vector3.UnitZ, turns * right ) * Quaternion.CreateFromAxisAngle( Vector3.UnitY, bows * right ) * Quaternion.CreateFromAxisAngle( Vector3.UnitX, -leans * right ) );
	}

	/// <summary>How wide the hole in the sky is, in degrees from its middle to where there's nothing more of it.</summary>
	public const float HoleSize = 26;

	/// <summary>How wide the hole in the sky is, up to 1, and how much of it there is to see.</summary>
	public static (float Wide, float There) Hole( float time )
		=> (0.12f + 0.88f * MathF.Pow( Math.Clamp( (time - Opens) / 6.5f, 0, 1 ), 0.6f ) + 0.02f * MathF.Max( time - 6.5f, 0 ), Smooth( (time - Opens) / 1.8f ) * (1 - Smooth( (time - Comes - 7) / 7 )));

	/// <summary>Which way the hole is.</summary>
	public static readonly Vector3 HoleWay = Vector3.Normalize( FromGame( new Vector3( -405, 94, 104 ) ) );

	/// <summary>How far off its body is drawn, as a part of how far the camera sees.</summary>
	public const float Depth = 0.55f;

	/// <summary>
	/// How far off things are drawn, as a part of how far the camera sees: behind whatever is around, but in the right order, and looking no
	/// different. From about where its body begins they're as far off as that is drawn, or its arms would be in front of what they come out of.
	/// </summary>
	/// <param name="body">How far off that is.</param>
	static float Drawn( float far, float body )
	{
		float begins = body * 0.62f;
		return far >= begins ? Depth * far / body : 0.2f + (Depth * 0.62f - 0.2f) * MathF.Sqrt( far / begins );
	}

	/// <summary>Where everything is some time after it began to come. One at a time.</summary>
	/// <param name="body">Where its body is.</param>
	/// <param name="swim">How it swims, or null if it doesn't.</param>
	/// <param name="to">Around whoever looks, 1 being as far as they see.</param>
	/// <param name="light">How much light each catches, up to 1.</param>
	/// <param name="arms">The same for its arms, and <paramref name="lights"/>.</param>
	public void Bend( float time, Vector3 body, ApexSwim swim, Span<Vector3> to, Span<float> light, Span<Vector3> arms, Span<float> lights )
	{
		if ( time < Swum )
		{
			recording.At( swimmer, time - Comes, places );
			// Down under whoever looks, for its body to come up from there
			float down = Dives( time );
			for ( int i = 0; i < places.Length; i++ )
			{
				var place = FromGame( places[i] );
				places[i] = place with { Z = place.Z - down };
			}
			Wave( time );
			Show( places, normals, Indices, body.Length(), to, light );
		}
		Reach.Bend( time, body, swim );
		Show( Reach.Places, reachNormals, Reach.Indices, body.Length(), arms, lights );
	}

	static float Dives( float time ) => 16 * MathF.Pow( MathF.Max( time - Comes - 5, 0 ), 2 );

	/// <summary>The game has it glide. Here waves go down it as well, from what's ahead to what comes last.</summary>
	void Wave( float time )
	{
		// Which way it goes, from where some of it is a little later
		const float later = 0.15f;
		Vector3 now = default, then = default;
		foreach ( var place in places )
			now += place;
		recording.At( swimmer, time - Comes + later, normals );
		foreach ( var place in normals )
			then += FromGame( place );
		var goes = (then - now) / places.Length - new Vector3( 0, 0, Dives( time + later ) );
		if ( goes.LengthSquared() < 1e-6f )
			return;
		goes = Vector3.Normalize( goes );
		now /= places.Length;
		var side = Vector3.Cross( goes, now );
		if ( side.LengthSquared() < 1e-6f )
			return;
		side = Vector3.Normalize( side );
		float first = float.MinValue, last = float.MaxValue;
		foreach ( var place in places )
		{
			float at = Vector3.Dot( place, goes );
			(first, last) = (MathF.Max( first, at ), MathF.Min( last, at ));
		}
		float length = MathF.Max( first - last, 0.001f ), beat = time * MathF.Tau * 0.55f;
		for ( int i = 0; i < places.Length; i++ )
		{
			float s = (first - Vector3.Dot( places[i], goes )) / length;
			places[i] += side * (length * (0.012f + 0.075f * s * MathF.Sqrt( s )) * MathF.Sin( beat - s * 5 ));
		}
	}

	/// <summary>When there's nothing more to see of the one that swam here.</summary>
	public const float Swum = Comes + 12;

	/// <summary>Black from in front, and lit at its edges and from above.</summary>
	static void Show( ReadOnlySpan<Vector3> places, Span<Vector3> normals, ReadOnlySpan<int> indices, float body, Span<Vector3> to, Span<float> light )
	{
		normals.Clear();
		for ( int j = 0; j + 2 < indices.Length; j += 3 )
		{
			int a = indices[j], b = indices[j + 1], c = indices[j + 2];
			var normal = Vector3.Cross( places[b] - places[a], places[c] - places[a] );
			normals[a] += normal;
			normals[b] += normal;
			normals[c] += normal;
		}
		for ( int i = 0; i < places.Length; i++ )
		{
			float far = places[i].Length();
			var normal = normals[i].LengthSquared() > 1e-8f ? Vector3.Normalize( normals[i] ) : Vector3.UnitZ;
			float turned = Vector3.Dot( normal, places[i] ) / MathF.Max( far, 1 ), edge = 1 - MathF.Min( MathF.Abs( turned ), 1 );
			// They're drawn from both sides, and what's seen is the one that's turned here
			float up = turned > 0 ? -normal.Z : normal.Z;
			to[i] = places[i] * (Drawn( far, body ) / MathF.Max( far, 1 ));
			light[i] = Math.Clamp( 0.26f + edge * edge * 0.46f + 0.36f * MathF.Max( up, 0 ), 0, 1 );
		}
	}

	const string Rim = "Objects/Cutscenes/ApexArrival/Textures/nebula_cloud_inner.dds", Clouds = "Objects/Cutscenes/ApexArrival/Textures/nebula_cloud_inner_alt.dds";

	/// <summary>The hole in the sky that it comes out of: the game's glowing rim, and the game's clouds drawn into it all around.</summary>
	public static Pixels Sky( Func<string, byte[]> read )
	{
		var rim = Pixels.From( DdsFile.Read( read, Rim, 512 ) );
		var clouds = Pixels.From( DdsFile.Read( read, Clouds, 1024 ) );
		if ( rim is null || clouds is null )
			return null;
		const int size = 1024;
		var result = new Pixels( size, size );
		Vector3 Take( Pixels from, float u, float v )
		{
			u = (u - MathF.Floor( u )) * from.Width;
			v = Math.Clamp( v, 0, 0.999f ) * from.Height;
			int x = (int)u, y = (int)v, x2 = (x + 1) % from.Width, y2 = Math.Min( y + 1, from.Height - 1 );
			Vector3 One( int a, int b ) => new Vector3( from.Data[(b * from.Width + a) * 4], from.Data[(b * from.Width + a) * 4 + 1], from.Data[(b * from.Width + a) * 4 + 2] ) / 255;
			return Vector3.Lerp( Vector3.Lerp( One( x, y ), One( x2, y ), u - x ), Vector3.Lerp( One( x, y2 ), One( x2, y2 ), u - x ), v - y );
		}
		for ( int i = 0; i < size * size; i++ )
		{
			float x = (i % size + 0.5f) / size * 2 - 1, y = (i / size + 0.5f) / size * 2 - 1, off = MathF.Sqrt( x * x + y * y ), way = MathF.Atan2( y, x ) / MathF.Tau;
			// The rim is somewhat off the middle of its picture, and as wide here as half of all of it
			var ring = Take( rim, 0.5f + x * 0.62f, Math.Clamp( 0.545f + y * 0.62f, 0, 0.99f ) );
			if ( MathF.Abs( x * 0.62f ) > 0.49f || MathF.Abs( y * 0.62f ) > 0.44f )
				ring = default;
			// Clouds go around, and further in the further around: that's a whirl. The seam is where they fade into themselves
			float turn = way + off * 0.55f, blend = Math.Clamp( (way + 0.5f) * 6, 0, 1 ), depth = Math.Clamp( off - 0.42f, 0, 0.6f ) / 0.6f;
			float cloud = Vector3.Lerp( Take( clouds, turn + 1, depth ), Take( clouds, turn, depth ), blend ).X;
			float there = Smooth( (off - 0.44f) / 0.16f ) * MathF.Pow( MathF.Max( 1 - off, 0 ) / 0.5f, 1.3f );
			var color = new Vector3( 0.30f, 0.47f, 0.60f ) * MathF.Pow( cloud, 1.6f ) * there * 1.15f + ring * 1.35f;
			(result.Data[i * 4], result.Data[i * 4 + 1], result.Data[i * 4 + 2], result.Data[i * 4 + 3]) = (ToByte( color.X ), ToByte( color.Y ), ToByte( color.Z ), 255);
		}
		return result;
	}

	static byte ToByte( float x ) => (byte)(Math.Clamp( x, 0, 1 ) * 255 + 0.5f);
}
