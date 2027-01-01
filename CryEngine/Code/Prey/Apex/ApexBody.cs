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
/// The game's own Apex, all of which is one shape there: the one that's behind the bridge at the end. It has no bones, so what's to follow
/// its head is told apart from the rest here. All of it is in the same metres as <see cref="ApexShape"/>.
/// </summary>
internal sealed class ApexBody
{
	const string File = "Objects/characters/Aliens/Apex/apex_static_01.cgf";
	public const string Materials = "Objects/characters/Aliens/Apex/Apex_Static_01.mtl";

	/// <summary>Which of its materials is the gold, and which its eyes: those are deep in there, and it has a face of its own here.</summary>
	public const int GoldMaterial = 3;
	const int EyeMaterial = 4;

	/// <summary>How large it is, compared to the game's.</summary>
	const float Scale = 0.74f;

	/// <summary>Where in the game's shape its neck ends, and which way it's looked at from: where its throat is seen, and its tail is to a side.</summary>
	static readonly Vector3 top = new( 31, 63, 1200 );
	const float Side = -114;

	/// <summary>How far it leans over whoever is under it, in degrees, for them to see its throat and not only what's below that.</summary>
	const float Leans = 30;

	/// <summary>Which way its tail goes in there. What hangs down from its neck does the other way.</summary>
	static readonly Vector2 tail = new( 0.894f, -0.448f );

	/// <summary>How far behind the middle of its head its neck ends.</summary>
	const float Behind = 70;

	/// <summary>How far under the end of its neck its shoulders are, from which on it follows its head, and where it begins to do so fully.</summary>
	const float Shoulders = 610, Nape = 100;

	/// <summary>Something of it that has one material: where that is while it rests, how much it follows the head, and how
	/// many metres it moves by itself: only what's far out does, and nothing where its neck begins, or it would come apart there.</summary>
	public sealed record Sheet( int Material, bool Follows, Vector3[] Places, Vector3[] Normals, Vector2[] Uvs, float[] Held, float[] Loose, int[] Indices )
	{
		/// <summary>How far along a golden strand each corner is, if it's of strands that have grown on it.</summary>
		public float[] Golds { get; init; }

		/// <summary>And the triangles of those.</summary>
		public int[] Golden { get; init; } = Array.Empty<int>();

		/// <summary>How far down its body each corner is, from its head to the end of its tail, up to 1.</summary>
		public float[] Alongs { get; init; }
	}

	readonly List<StaticFile.Piece> pieces;

	ApexBody( List<StaticFile.Piece> pieces ) => this.pieces = pieces;

	/// <summary>Null if it isn't there.</summary>
	public static ApexBody Read( Func<string, byte[]> read )
	{
		if ( read( File ) is not { } data )
			return null;
		var pieces = StaticFile.Read( data ).Pieces.Where( x => x.Material != EyeMaterial ).ToList();
		return pieces.Count > 0 ? new( pieces ) : null;
	}

	static float Smooth( float x )
	{
		x = Math.Clamp( x, 0, 1 );
		return x * x * (3 - 2 * x);
	}

	/// <summary>Where the end of its neck is while it rests.</summary>
	static Vector3 End => ApexShape.Rest.At - new Vector3( Behind, 0, 0 );

	/// <summary>The middle of its chest, where its neck begins.</summary>
	public static Vector3 Chest => End + new Vector3( -330, 0, -440 ) * Scale;

	/// <summary>How far down its neck something of the game's shape is, or where it hangs on that. Its tail is beyond all of it, though its tip is as high.</summary>
	static float Down( Vector3 at )
	{
		float along = Vector2.Dot( new Vector2( at.X - top.X, at.Y - top.Y ), tail );
		return top.Z - at.Z + 3 * MathF.Max( along - 270, 0 ) - 0.55f * MathF.Max( -along - 260, 0 );
	}

	/// <summary>Puts it where it belongs. Each looks another way, as much as one shape can.</summary>
	public List<Sheet> Place( Random random )
	{
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		float hand = random.Next( 2 ) == 0 ? 1 : -1, turned = (Side + Between( -9, 9 )) * MathF.PI / 180, curls = Between( -0.5f, 0.15f ), rises = Between( 0.05f, 0.4f );
		var (sin, cos) = MathF.SinCos( -turned );
		var lean = Quaternion.CreateFromAxisAngle( Vector3.UnitY, Leans * MathF.PI / 180 );

		Vector3 Turn( Vector3 x ) => new( x.X * cos - x.Y * sin, (x.X * sin + x.Y * cos) * hand, x.Z );
		(Vector3 At, Vector3 Up) Put( Vector3 at, Vector3 up )
		{
			(at, up) = (Turn( at - top ) * Scale, Turn( up ));
			// Its tail goes around in its own way, and higher or lower
			float far = MathF.Sqrt( at.X * at.X + at.Y * at.Y ), swings = Smooth( (far - 330) / 800 ) * Smooth( (-at.Z - 260) / 300 );
			var (s, c) = MathF.SinCos( curls * swings * hand );
			at = new( at.X * c - at.Y * s, at.X * s + at.Y * c, at.Z + rises * swings * (far - 330) );
			up = new( up.X * c - up.Y * s, up.X * s + up.Y * c, up.Z );
			(at, up) = (Vector3.Transform( at, lean ), Vector3.Transform( up, lean ));
			// Nothing of it is before its face: that lies around the back of its head
			float open = (1 - Smooth( (-at.Z - 210) / 200 )) * (1 - Smooth( (far - 380) / 200 )), before = at.X + 30;
			if ( before > 0 && open > 0 )
				at.X -= before * open * 0.93f;
			return (End + at, up);
		}

		var result = new List<Sheet>();
		float longest = pieces.Max( x => x.Vertices.Max( y => Down( y.Position ) ) );
		foreach ( var piece in pieces )
		{
			var all = piece.Vertices.Select( x => Put( x.Position, x.Normal ) ).ToArray();
			var downs = piece.Vertices.Select( x => Down( x.Position ) ).ToArray();
			var held = downs.Select( x => 1 - Smooth( (x - Nape) / (Shoulders - Nape) ) ).ToArray();
			var pictures = piece.Vertices.Select( x => x.Uv ).ToArray();
			// What never moves is apart from what does
			foreach ( bool follows in new[] { false, true } )
			{
				var used = new Dictionary<int, int>();
				var from = new List<int>();
				var indices = new List<int>();
				for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
				{
					if ( (held[piece.Indices[i]] > 0 || held[piece.Indices[i + 1]] > 0 || held[piece.Indices[i + 2]] > 0) != follows )
						continue;
					for ( int c = 0; c < 3; c++ )
					{
						// The other way around, if it's the other side
						int its = piece.Indices[i + (hand < 0 ? 2 - c : c)];
						if ( !used.TryGetValue( its, out int at ) )
						{
							used[its] = at = from.Count;
							from.Add( its );
						}
						indices.Add( at );
					}
				}
				if ( indices.Count == 0 )
					continue;
				var places = from.Select( x => all[x].At ).ToArray();
				result.Add( new( piece.Material, follows, places, from.Select( x => all[x].Up ).ToArray(), from.Select( x => pictures[x] ).ToArray(),
					from.Select( x => held[x] ).ToArray(), from.Select( x => 13 * Smooth( ((all[x].At - Chest).Length() - 330) / 650 ) * Smooth( (downs[x] - Shoulders) / 200 ) ).ToArray(), indices.ToArray() ) { Alongs = from.Select( x => Math.Clamp( downs[x] / longest, 0, 1 ) ).ToArray() } );
			}
		}
		return result;
	}

	/// <summary>Somewhere on it that something can grow out of, which way that's out, and how far down its body it is. Not on its neck, which moves.</summary>
	public static (Vector3 At, Vector3 Out, float Along) Root( List<Sheet> sheets, Random random )
	{
		const float near = 230;
		var still = sheets.Where( x => !x.Follows && x.Material != GoldMaterial ).ToArray();
		int which = random.Next( still.Sum( x => x.Places.Length ) );
		int sheet = 0;
		while ( which >= still[sheet].Places.Length )
			which -= still[sheet++].Places.Length;
		var at = still[sheet].Places[which];
		// Away from the middle of what's around it
		Vector3 all = default;
		int count = 0;
		foreach ( var one in still )
		{
			foreach ( var place in one.Places )
			{
				if ( Vector3.DistanceSquared( place, at ) > near * near )
					continue;
				all += place;
				count++;
			}
		}
		var off = at - all / count;
		return (at, off.LengthSquared() > 1 ? Vector3.Normalize( off ) : Vector3.UnitZ, still[sheet].Alongs[which]);
	}

	/// <summary>
	/// What has grown on it: strands that go along it, out from its chest and down from its head, and then away from it into the open, where they
	/// have twigs. Some are golden. No two of it have the same.
	/// </summary>
	public static IEnumerable<Sheet> Overgrow( List<Sheet> sheets, Random random, float stout )
	{
		float Between( float least, float most ) => least + random.NextSingle() * (most - least);
		var gold = sheets.Where( x => x.Material == GoldMaterial ).SelectMany( x => x.Places ).Where( ( _, i ) => i % 3 == 0 ).ToArray();
		foreach ( bool follows in new[] { false, true } )
		{
			var under = sheets.Where( x => x.Follows == follows && x.Material != GoldMaterial ).ToArray();
			if ( under.Length == 0 )
				continue;
			var places = under.SelectMany( x => x.Places ).ToArray();
			var held = under.SelectMany( x => x.Held ).ToArray();
			var loose = under.SelectMany( x => x.Loose ).ToArray();
			var downs = under.SelectMany( x => x.Alongs ).ToArray();
			var indices = new List<int>();
			int first = 0;
			foreach ( var sheet in under )
			{
				indices.AddRange( sheet.Indices.Select( x => x + first ) );
				first += sheet.Places.Length;
			}
			var surface = new ApexSurface( places, indices.ToArray(), 0.5f );
			var from = follows ? End + new Vector3( 60, 0, 60 ) : Chest;
			var grown = new ApexShape.Arm { Length = 1, Least = 1.1f * stout, Stout = MathF.Sqrt( stout ) };
			var hold = new List<float>();
			var sway = new List<float>();
			var goes = new List<float>();
			var found = new List<ApexSurface.Spot>();
			var points = new List<Vector3>();
			var line = new Vector3[48];
			var size = new float[48];
			for ( int i = follows ? NeckStrands : BodyStrands; i > 0; i-- )
			{
				var start = surface.Pick( random );
				float swirl = Between( -0.4f, 0.4f );
				found.Clear();
				surface.Walk( start, at => Vector3.Normalize( at - from ), swirl, 40, found );
				// Not many of them go across its gold
				if ( found.Count < 2 || random.Next( 5 ) > 0 && found.Any( x => gold.Any( y => x.At.X > y.X - 30 && Vector3.DistanceSquared( x.At, y ) < 60 * 60 ) ) )
					continue;
				points.Clear();
				const float step = 30;
				float lift = Between( 2, 10 ), phase = Between( 0, 6 );
				foreach ( var spot in found )
				{
					if ( points.Count > 24 )
						break;
					var up = Vector3.Dot( spot.Up, spot.At - from ) < 0 ? -spot.Up : spot.Up;
					var to = spot.At + up * lift * (1 + 0.6f * MathF.Sin( points.Count * 1.1f + phase ));
					if ( points.Count == 0 )
					{
						points.Add( to );
						continue;
					}
					var before = points[^1];
					float far = Vector3.Distance( before, to );
					if ( far < step * 0.7f )
						continue;
					for ( int n = Math.Max( (int)(far / step), 1 ), k = 1; k <= n && points.Count <= 24; k++ )
						points.Add( Vector3.Lerp( before, to, k / (float)n ) );
				}
				if ( points.Count < 2 )
					continue;
				// And on into the open
				int its = indices[found[0].Triangle * 3], end = indices[found[^1].Triangle * 3], along = points.Count;
				var ahead = Vector3.Normalize( Vector3.Normalize( points[^1] - points[^2] ) + Vector3.Normalize( points[^1] - from ) * 0.5f );
				var bend = new Vector3( Between( -0.3f, 0.1f ), Between( -0.3f, 0.3f ), Between( -0.35f, 0.25f ) );
				for ( int k = random.Next( 4, 16 ); k > 0; k-- )
				{
					ahead = Vector3.Normalize( ahead + bend * 0.4f + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.13f );
					points.Add( points[^1] + ahead * step * 0.85f );
				}
				bool golden = i % 11 == 0;
				float thick = golden ? Between( 1.6f, 2.8f ) : random.Next( 4 ) == 0 ? Between( 4, 7.5f ) : Between( 1.6f, 3.6f );
				int rings = Math.Min( points.Count, line.Length );
				void Add( int count, int sides, float shade, Func<int, float> part )
				{
					grown.Add( line.AsSpan( 0, count ), size.AsSpan( 0, count ), sides, shade, golden ? 0 : -1 );
					for ( int j = 0; j < count; j++ )
					{
						float t = part( j );
						for ( int k = 0; k < sides; k++ )
						{
							hold.Add( held[its] + (held[end] - held[its]) * t );
							sway.Add( loose[its] + (loose[end] - loose[its]) * t );
							goes.Add( downs[its] + (downs[end] - downs[its]) * t );
						}
					}
				}
				for ( int j = 0; j < rings; j++ )
				{
					float t = j / (rings - 1f);
					line[j] = points[j];
					size[j] = thick * (0.3f + 0.7f * MathF.Min( t * 4, 1 )) * MathF.Pow( MathF.Max( 1 - t, 0 ), 0.5f ) * (0.85f + 0.3f * MathF.Sin( j * 1.7f + phase )) + 0.2f;
				}
				Add( rings, thick > 4 ? 5 : 3, 1, j => Math.Min( j / (along - 1f), 1 ) );
				for ( int j = random.Next( 4 ); j > 0; j-- )
				{
					int at = random.Next( rings / 2, rings - 1 );
					var off = Vector3.Normalize( Vector3.Normalize( points[at] - points[at - 1] ) * Between( 0.8f, 2 ) + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) );
					var to = points[at];
					for ( int k = 0; k < 6; k++ )
					{
						(line[k], size[k]) = (to, k == 5 ? 0.05f : thick * 0.45f * (1 - k * 0.16f));
						to += off * Between( 9, 18 );
						off = Vector3.Normalize( off + new Vector3( Between( -1, 1 ), Between( -1, 1 ), Between( -1, 1 ) ) * 0.25f );
					}
					float whole = Math.Min( at / (along - 1f), 1 );
					Add( 6, 3, 0.92f, _ => whole );
				}
			}
			yield return new( ApexShape.StrandMaterial, follows, grown.Places.ToArray(), grown.Normals.ToArray(), grown.Pictures.ToArray(), hold.ToArray(), sway.ToArray(), grown.Faces.ToArray() ) { Golds = grown.Golds.ToArray(), Golden = grown.Golden.ToArray(), Alongs = goes.ToArray() };
		}
	}

	/// <summary>How many strands have grown on its neck, and on the rest of it.</summary>
	const int NeckStrands = 340, BodyStrands = 420;

	static Vector3 Ripple( Vector3 at, float loose, float time )
	{
		if ( loose <= 0 )
			return default;
		float beat = time * 0.4f - (at.X + at.Z) * 0.006f;
		return new Vector3( MathF.Sin( beat ), MathF.Sin( beat * 1.3f + 1 ), MathF.Sin( beat * 0.8f + 2 ) ) * loose;
	}

	/// <summary>Where all of a sheet is at some time, with its head somewhere.</summary>
	/// <param name="swim">How it swims, or null if it doesn't.</param>
	public static void Bend( Sheet sheet, float time, in ApexShape.Pose head, Span<Vector3> to, ApexSwim swim )
	{
		Bend( sheet, time, head, to );
		if ( swim is null )
			return;
		for ( int i = 0; i < to.Length; i++ )
			to[i] = swim.Put( to[i], sheet.Alongs[i] );
	}

	static void Bend( Sheet sheet, float time, in ApexShape.Pose head, Span<Vector3> to )
	{
		var goes = head.At - ApexShape.Rest.At;
		if ( !sheet.Follows )
		{
			for ( int i = 0; i < to.Length; i++ )
				to[i] = sheet.Places[i] + Ripple( sheet.Places[i], sheet.Loose[i], time );
			return;
		}
		// Its neck turns with the head, less the further down
		const int steps = 24;
		const float most = 0.6f;
		var turn = head.Turn * Quaternion.Conjugate( ApexShape.Rest.Turn );
		Span<Quaternion> turns = stackalloc Quaternion[steps + 1];
		for ( int i = 0; i <= steps; i++ )
			turns[i] = Quaternion.Slerp( Quaternion.Identity, turn, i * most / steps );
		for ( int i = 0; i < to.Length; i++ )
		{
			float held = sheet.Held[i], s = held * held * steps;
			int at = Math.Min( (int)s, steps - 1 );
			var off = sheet.Places[i] - ApexShape.Rest.At;
			off = Vector3.Lerp( Vector3.Transform( off, turns[at] ), Vector3.Transform( off, turns[at + 1] ), s - at );
			to[i] = ApexShape.Rest.At + off + goes * held + Ripple( sheet.Places[i], sheet.Loose[i], time );
		}
	}

	/// <summary>The same gold for strands of it, which have no holes: its nerves are brighter there than what's between them.</summary>
	public static Pixels Threads( Pixels shape, Pixels light )
	{
		var result = new Pixels( light.Width, light.Height );
		for ( int i = 0; i < light.Width * light.Height; i++ )
		{
			int x = i % light.Width * shape.Width / light.Width, y = i / light.Width * shape.Height / light.Height, most = 0;
			for ( int d = -3; d <= 3; d++ )
				most = Math.Max( most, Math.Max( shape.Data[(y * shape.Width + (x + d + shape.Width) % shape.Width) * 4 + 3], shape.Data[((y + d + shape.Height) % shape.Height * shape.Width + x) * 4 + 3] ) );
			float its = 0.3f + 0.7f * most / 255f;
			for ( int c = 0; c < 3; c++ )
				result.Data[i * 4 + c] = (byte)(light.Data[i * 4 + c] * its);
			result.Data[i * 4 + 3] = 255;
		}
		return result;
	}

	const string Nerves = "Objects/Environment/Architecture/Coral/Coral_neurons_A_diff.dds", Fire = "Objects/Environment/Architecture/Coral/Coral_neurons_gradient_end_A_diff.dds";

	const string EyeShapes = "Objects/Cutscenes/ApexArrival/Textures/Apex_Eyes_diff.dds", EyeLights = "Objects/Cutscenes/ApexArrival/Textures/Apex_Eyes_Overlay_diff.dds";

	/// <summary>
	/// Its eyes, which are many: what they're cut out of, larger than in the game to be seen from afar, and the light that goes over them. Null if
	/// they aren't there.
	/// </summary>
	public static (Pixels Shape, Pixels Light)? Eyes( Func<string, byte[]> read )
	{
		if ( Pixels.From( DdsFile.Read( read, EyeShapes, 256 ) ) is not { } shape || Pixels.From( DdsFile.Read( read, EyeLights, 256 ) ) is not { } light )
			return null;
		int width = shape.Width, height = shape.Height, wide = width / 24;
		var row = new float[width * height];
		var all = new float[width * height];
		for ( int i = 0; i < row.Length; i++ )
		{
			for ( int d = -wide; d <= wide; d++ )
				row[i] += shape.Data[(i / width * width + (i % width + d + width) % width) * 4] / 255f / (wide * 2 + 1);
		}
		for ( int i = 0; i < all.Length; i++ )
		{
			for ( int d = -wide; d <= wide; d++ )
				all[i] += row[(i / width + d + height) % height * width + i % width] / (wide * 2 + 1);
		}
		for ( int i = 0; i < all.Length; i++ )
		{
			shape.Data[i * 4] = shape.Data[i * 4 + 1] = shape.Data[i * 4 + 2] = 255;
			shape.Data[i * 4 + 3] = (byte)(255 * Math.Clamp( (all[i] - 0.06f) * 5 + 0.5f, 0, 1 ));
		}
		for ( int i = 0; i < light.Data.Length; i += 4 )
		{
			float its = 0.72f + 0.28f * light.Data[i] / 255f;
			(light.Data[i], light.Data[i + 1], light.Data[i + 2]) = ((byte)(255 * its), (byte)(212 * its * its), (byte)(128 * its * its * its));
		}
		return (shape, light);
	}

	/// <summary>How much larger the light that goes over its gold is than its nerves are, and how fast it goes, in pictures a second.</summary>
	public static readonly Vector2 FireSize = new( 0.2f, 1 );
	public const float FireGoes = 0.035f;

	/// <summary>
	/// Its gold, which is a web of nerves: where there's any of that is in the last channel of the first, and the light that goes over them is the second.
	/// Null if they aren't there.
	/// </summary>
	public static (Pixels Shape, Pixels Light)? Gold( Func<string, byte[]> read )
	{
		if ( Pixels.From( DdsFile.Read( read, Nerves, 1024 ) ) is not { } shape || Pixels.From( DdsFile.Read( read, Fire, 512 ) ) is not { } light )
			return null;
		for ( int i = 0; i < shape.Data.Length; i += 4 )
		{
			// The game has thin lines on a faint ground, and shines forty times as bright
			float there = MathF.Max( shape.Data[i], MathF.Max( shape.Data[i + 1], shape.Data[i + 2] ) ) / 255f;
			shape.Data[i + 3] = (byte)(255 * Math.Clamp( (there - 0.13f) * 1.7f, 0, 1 ));
			shape.Data[i] = shape.Data[i + 1] = shape.Data[i + 2] = 255;
		}
		for ( int i = 0; i < light.Data.Length; i += 4 )
		{
			float bright = MathF.Max( light.Data[i], light.Data[i + 1] ) / 255f, hot = light.Data[i + 2] / 255f;
			float its = 0.42f + 0.58f * MathF.Pow( bright, 0.8f );
			(light.Data[i], light.Data[i + 1], light.Data[i + 2]) = ((byte)(255 * its), (byte)(255 * its * (0.5f + 0.24f * hot)), (byte)(255 * its * (0.09f + 0.3f * hot * hot)));
		}
		return (shape, light);
	}
}
