using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>A wheel that turns around its own middle, which is a bone that the game's model doesn't have.</summary>
/// <param name="Parent">The bone that it hangs from.</param>
/// <param name="Middle">Where its axle is at rest.</param>
/// <param name="Radius">How far that is from the ground.</param>
readonly record struct RollingWheel( int Parent, Vector3 Middle, float Radius );

/// <summary>A track that slides along by moving its picture.</summary>
/// <param name="Rate">How much of the picture goes by for every unit that it drives.</param>
readonly record struct RollingTrack( bool IsLeft, float Rate );

/// <summary>
/// The parts of a vehicle that go round. The game turns the pictures of these, by what their names begin with. Here only those of the
/// tracks can move like that, and each wheel gets an axle.
/// </summary>
sealed class RollingParts
{
	const string TrackLook = "tread_", WheelLook = "wheel_", Mark = "_track";
	/// <summary>Up to how far something is from as long as it's high to still be a wheel.</summary>
	const float RoundShare = 0.12f;
	/// <summary>Most wheels are only a picture on a square, with a little room around it.</summary>
	const float DiscShare = 0.94f;
	const float ShortestEdge = 3, SameAxle = 2.5f;

	public GameBone[] Bones { get; private init; }
	public ModelPiece[] Pieces { get; private init; }
	/// <summary>The first of the new bones.</summary>
	public int FirstWheel { get; private init; }
	public RollingWheel[] Wheels { get; private init; }
	public RollingTrack[] Tracks { get; private init; }

	/// <summary>Whether a surface is called something, no matter which folder it's in.</summary>
	static bool Is( string look, string kind ) => look[(look.LastIndexOf( '/' ) + 1)..].StartsWith( kind, StringComparison.OrdinalIgnoreCase );

	/// <summary>Whether a surface may be part of something that goes round.</summary>
	static bool Rolls( string look ) => Is( look, TrackLook ) || Is( look, WheelLook )
		// The T-34's wheels are named like everything else, and stand still in the game
		|| look.Contains( "t34wheel", StringComparison.OrdinalIgnoreCase );

	/// <summary>What a track's own material is called, so that it can be told from the others.</summary>
	public static string NameOf( string look, int track ) => $"{look}{Mark}{track}";

	/// <summary>Which track a material belongs to, or below zero.</summary>
	public static int TrackOf( string material )
	{
		int at = material?.LastIndexOf( Mark, StringComparison.OrdinalIgnoreCase ) ?? -1;
		if ( at < 0 ) return -1;
		var digits = new string( material[(at + Mark.Length)..].TakeWhile( char.IsDigit ).ToArray() );
		return int.TryParse( digits, out int track ) ? track : -1;
	}

	public static RollingParts Of( GameBone[] bones, ModelPiece[] pieces )
	{
		var wheels = new List<RollingWheel>();
		var tracks = new List<RollingTrack>();
		var made = new List<ModelPiece>();
		var belts = new List<(ModelPiece Piece, List<int> Corners, bool IsLeft)>();
		foreach ( var piece in pieces )
		{
			if ( !Rolls( piece.Look ) || piece.Skins is null )
			{
				made.Add( piece );
				continue;
			}
			var skins = piece.Skins.ToArray();
			var (left, right, still) = (new List<int>(), new List<int>(), new List<int>());
			foreach ( var corners in PartsOf( piece ) )
			{
				var box = BBox.FromPoints( corners.Select( x => piece.Vertices[x].Position ) );
				if ( MathF.Abs( box.Size.x - box.Size.z ) < RoundShare * MathF.Max( box.Size.x, box.Size.z ) )
				{
					still.AddRange( corners );
					int parent = corners.GroupBy( x => (int)skins[x].Bone0 ).MaxBy( x => x.Count() ).Key;
					int wheel = wheels.FindIndex( x => x.Middle.WithY( 0 ).Distance( box.Center.WithY( 0 ) ) < SameAxle && x.Middle.y > 0 == box.Center.y > 0 );
					if ( wheel < 0 )
					{
						wheel = wheels.Count;
						// Those that don't touch the ground go as fast as the track around them
						wheels.Add( new( parent, box.Center, MathF.Max( 1, MathF.Min( box.Center.z, box.Size.z / 2 * (corners.Count > 12 ? 1 : DiscShare) ) ) ) );
					}
					foreach ( int corner in corners.Distinct() ) skins[corner] = new VertexSkin { Bone0 = (byte)(bones.Length + wheel), Weight0 = 255 };
				}
				else if ( Is( piece.Look, TrackLook ) ) (box.Center.y > 0 ? left : right).AddRange( corners );
				else still.AddRange( corners );
			}
			if ( still.Count > 0 ) made.Add( piece.Part( [.. still], skins ) );
			if ( left.Count > 0 ) belts.Add( (piece, left, true) );
			if ( right.Count > 0 ) belts.Add( (piece, right, false) );
		}
		foreach ( var side in belts.GroupBy( x => x.IsLeft ) )
		{
			var middle = BBox.FromPoints( side.SelectMany( x => x.Corners.Select( y => x.Piece.Vertices[y].Position ) ) ).Center;
			foreach ( var (piece, corners, isLeft) in side )
			{
				made.Add( piece.Part( [.. corners], piece.Skins, tracks.Count ) );
				tracks.Add( new( isLeft, RateOf( piece, corners, middle ) ) );
			}
		}
		// All directions are the vehicle's own for these
		var spots = BoneSpot.Of( bones );
		var axles = wheels.Select( ( x, i ) =>
		{
			var back = spots[x.Parent].Rotation.ToRotation().Inverse;
			var offset = back * (x.Middle - spots[x.Parent].Position.ToVector());
			return new GameBone( $"axle_{i}", x.Parent, new( back.x, back.y, back.z, back.w ), new( offset.x, offset.y, offset.z ), 0 );
		} );
		return new() { Bones = [.. bones, .. axles], Pieces = [.. made], FirstWheel = bones.Length, Wheels = [.. wheels], Tracks = [.. tracks] };
	}

	/// <summary>The corners of everything that hangs together, triangle by triangle.</summary>
	static IEnumerable<List<int>> PartsOf( ModelPiece piece )
	{
		var above = Enumerable.Range( 0, piece.Vertices.Length ).ToArray();
		int top( int x )
		{
			while ( above[x] != x ) x = above[x] = above[above[x]];
			return x;
		}
		// Corners are there more than once where the picture has a seam
		var places = new Dictionary<(int, int, int), int>();
		for ( int i = 0; i < above.Length; i++ )
		{
			var at = piece.Vertices[i].Position;
			var spot = ((int)MathF.Round( at.x * 8 ), (int)MathF.Round( at.y * 8 ), (int)MathF.Round( at.z * 8 ));
			if ( !places.TryAdd( spot, i ) ) above[top( i )] = top( places[spot] );
		}
		for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
		{
			above[top( piece.Indices[i] )] = top( piece.Indices[i + 1] );
			above[top( piece.Indices[i + 1] )] = top( piece.Indices[i + 2] );
		}
		var parts = new Dictionary<int, List<int>>();
		for ( int i = 0; i + 2 < piece.Indices.Length; i += 3 )
		{
			int part = top( piece.Indices[i] );
			if ( !parts.TryGetValue( part, out var corners ) ) parts[part] = corners = [];
			corners.AddRange( [piece.Indices[i], piece.Indices[i + 1], piece.Indices[i + 2]] );
		}
		return parts.Values;
	}

	/// <summary>How much of the picture there is per unit, along the way that a track goes when it drives forward.</summary>
	static float RateOf( ModelPiece piece, List<int> corners, Vector3 middle )
	{
		var rates = new List<(float Rate, float Length)>();
		for ( int i = 0; i + 2 < corners.Count; i += 3 )
			for ( int j = 0; j < 3; j++ )
			{
				var (a, b) = (piece.Vertices[corners[i + j]], piece.Vertices[corners[i + (j + 1) % 3]]);
				var way = b.Position - a.Position;
				if ( MathF.Abs( way.y ) > 0.5f || way.Length < ShortestEdge ) continue;
				var from = (a.Position + b.Position) / 2 - middle;
				// Back along the ground, and forward on top
				float goes = way.x * from.z - way.z * from.x;
				if ( goes != 0 ) rates.Add( ((b.TexCoord.x - a.TexCoord.x) / way.Length * MathF.Sign( goes ), way.Length) );
			}
		if ( rates.Count == 0 ) return 0;
		// The one in the middle, as a few edges can be at odds with the rest
		float half = rates.Sum( x => x.Length ) / 2;
		foreach ( var (rate, length) in rates.OrderBy( x => x.Rate ) )
			if ( (half -= length) <= 0 ) return rate;
		return 0;
	}
}
