using CrazyTaxi.Formats;
using CrazyTaxi.Resource;

namespace CrazyTaxi;

/// <summary>
/// Hides the far side of the city: everything is shown up to <see cref="Distance"/>, and beyond that only what the game
/// itself shows from there. Or, like the game, only what it would show: the world pieces the place lists, each to its own
/// distance, and props, vehicles and water to theirs. Those lists make things near by come and go from place to place.
/// </summary>
public sealed class CrazyTaxiSight : Component, Component.ExecuteInEditor
{
	/// <summary>Something that's shown up to a distance, or by the lists.</summary>
	public struct Item
	{
		[KeyProperty] public ModelRenderer Renderer { get; set; }
		public Vector3 Center { get; set; }
		/// <summary>How far off it's shown; 0 for a world piece, which goes by the lists.</summary>
		public float Limit { get; set; }
	}

	/// <summary>Only what the game would show, with things coming and going as it has them.</summary>
	[Property] public bool LikeTheGame { get; set; }
	/// <summary>
	/// Otherwise everything is shown up to this. The default is the game's usual distance on the PC, 6000 units; the
	/// Arcade's start is 12000 from its bay.
	/// </summary>
	[Property] public float Distance { get; set; } = 6000 * Conv.Scale;
	/// <summary>Makes the game's distances longer or shorter.</summary>
	[Property, Range( 0.25f, 4 )] public float DistanceScale { get; set; } = 1;

	/// <summary>How far off traffic and people are there, in game units: the game's own distance, or as far as the rest is shown.</summary>
	internal static float Reach( CrazyTaxiSight sight, float game ) =>
		sight.IsValid() && !sight.LikeTheGame ? MathF.Max( game, sight.Distance * sight.DistanceScale / Conv.Scale ) : game;

	/// <summary>World pieces, in the game's order.</summary>
	[Property, Hide] public List<Item> Pieces { get; set; } = new();
	/// <summary>Everything else that has a distance.</summary>
	[Property, Hide] public List<Item> Others { get; set; } = new();
	/// <summary>Shadows, all shown up to the same distance.</summary>
	[Property, Hide] public List<CrazyTaxiShadowVolume> Shadows { get; set; } = new();
	[Property, Hide] public float ShadowLimit { get; set; }
	/// <summary>Places along the road; the nearest one's list is used.</summary>
	[Property, Hide] public List<Vector3> Places { get; set; } = new();
	/// <summary>Or districts, four corners each.</summary>
	[Property, Hide] public List<Vector2> Districts { get; set; } = new();
	/// <summary>The places' lists, one after another, and where each starts (one more start than places).</summary>
	[Property, Hide] public List<int> Seen { get; set; } = new();
	/// <summary>The distance of each; negative when it's only seen from below <see cref="Below"/>.</summary>
	[Property, Hide] public List<float> Limits { get; set; } = new();
	[Property, Hide] public List<int> Starts { get; set; } = new();
	[Property, Hide] public float Below { get; set; }
	/// <summary>The Original, whose station and tunnels under the ground are only shown from down there.</summary>
	[Property, Hide] public bool Station { get; set; }
	/// <summary>The Original's pieces that are shown everywhere, then the ones of the station.</summary>
	const int Everywhere = 9, StationEnd = 29;
	Ground _ground;
	int _down;
	/// <summary>Whether the viewer is down in the Original's station or tunnels.</summary>
	public bool Underground => Station && _down != 0;

	Vector3? _editor;
	int _place;
	bool[] _shown;

	/// <summary>The place whose list is in use.</summary>
	public int Place => _place;

	protected override void DrawGizmos()
	{
		if ( Scene.IsEditor ) _editor = Gizmo.Camera.Position;
	}

	protected override void OnDisabled() => ShowAll();

	protected override void OnPreRender()
	{
		Vector3? from = Scene.IsEditor ? _editor : Scene.Camera?.WorldPosition;
		if ( from is null ) { ShowAll(); return; }
		ShowFrom( from.Value );
	}

	/// <summary>Shows what's seen from a position.</summary>
	public void ShowFrom( Vector3 eye )
	{
		_place = PlaceAt( eye );
		if ( Station ) Down( eye );
		if ( _shown?.Length != Pieces.Count ) _shown = new bool[Pieces.Count];
		for ( int i = 0; i < _shown.Length; i++ ) _shown[i] = false;

		if ( _place + 1 < Starts.Count )
			for ( int k = Starts[_place]; k < Starts[_place + 1]; k++ )
			{
				float limit = Limits[k];
				if ( limit < 0 && eye.z >= Below ) continue;
				if ( Station && Seen[k] is var piece && (piece >= Everywhere && piece < StationEnd ? _down == 0 : piece >= StationEnd && _down == 2 && limit < Always) ) continue;
				limit = MathF.Abs( limit ) * DistanceScale;
				if ( eye.DistanceSquared( Pieces[Seen[k]].Center ) < limit * limit ) _shown[Seen[k]] = true;
			}

		float all = LikeTheGame ? 0 : Distance * DistanceScale;
		for ( int i = 0; i < _shown.Length; i++ )
		{
			// Never the station from above the ground, nor the city from the tunnels
			bool hidden = Station && (i >= Everywhere && i < StationEnd ? _down == 0 : i >= StationEnd && _down == 2);
			Show( Pieces[i].Renderer, _shown[i] || !hidden && eye.DistanceSquared( Pieces[i].Center ) < all * all );
		}
		foreach ( var o in Others )
		{
			if ( !o.Renderer.IsValid() ) continue;
			// A world-space model (water) is judged by its middle, anything else by where it is now
			var at = o.Center == default ? o.Renderer.WorldPosition : o.Center;
			float limit = MathF.Max( o.Limit * DistanceScale, all );
			Show( o.Renderer, eye.DistanceSquared( at ) < limit * limit );
		}
		float dark = ShadowLimit * DistanceScale;
		foreach ( var v in Shadows )
			if ( v.IsValid() && v.Model is not null ) v.Seen = eye.DistanceSquared( v.WorldTransform.PointToWorld( v.Model.Bounds.Center ) ) < dark * dark;
	}

	/// <summary>Seen from any distance.</summary>
	const float Always = 1e9f;

	/// <summary>
	/// Whether it's above the ground, in the station (1) or in the tunnels (2), by what the ground under it is made of; over
	/// none, as before (FUN_004E4A90, FUN_004DE9A0).
	/// </summary>
	void Down( Vector3 eye )
	{
		if ( _ground is null && CrazyTaxiMount.Current is { } mount ) _ground = new Ground( mount.Exe, mount.ColFile( 2 ) );
		if ( _ground?.Under( Conv.Game( eye ), 5 ).Surface is { } surface and not -1 ) _down = surface < 0x11 ? 0 : surface == 0x15 ? 2 : 1;
	}

	void ShowAll()
	{
		foreach ( var p in Pieces ) Show( p.Renderer, true );
		foreach ( var o in Others ) Show( o.Renderer, true );
		foreach ( var v in Shadows ) if ( v.IsValid() ) v.Seen = true;
	}

	// Not Enabled, which would be saved with the scene
	static void Show( ModelRenderer renderer, bool on )
	{
		if ( renderer.IsValid() && renderer.SceneObject is { } o && o.IsValid() && o.RenderingEnabled != on ) o.RenderingEnabled = on;
	}

	int PlaceAt( Vector3 eye )
	{
		if ( Districts.Count > 0 )
		{
			// The first it's in, by the game's order: 0, 1, 95, 2, 94 and so on (FUN_0050C020). Off the map, or in one with
			// no list (six the taxi can't reach), it stays with the last
			int count = Districts.Count / 4;
			for ( int k = 0; k < count; k++ )
			{
				int i = k % 2 == 1 ? (k + 1) / 2 : (count - k / 2) % count;
				if ( Starts[i] < Starts[i + 1] && Inside( i, eye ) ) return i;
			}
			return _place;
		}
		int best = 0;
		float nearest = float.MaxValue;
		for ( int i = 0; i < Places.Count; i++ )
		{
			float d = eye.DistanceSquared( Places[i] );
			if ( d < nearest ) { nearest = d; best = i; }
		}
		return best;
	}

	/// <summary>On the inner side of all four edges (FUN_0050BD50); a few districts aren't convex, and this is what the game makes of them.</summary>
	bool Inside( int district, Vector3 p )
	{
		var last = Districts[district * 4 + 3];
		for ( int i = 0; i < 4; i++ )
		{
			var corner = Districts[district * 4 + i];
			if ( (corner.x - p.x) * (last.y - p.y) - (corner.y - p.y) * (last.x - p.x) < 0 ) return false;
			last = corner;
		}
		return true;
	}
}
